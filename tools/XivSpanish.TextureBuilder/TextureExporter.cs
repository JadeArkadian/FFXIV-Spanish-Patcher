using System.Collections.Concurrent;
using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;

namespace XivSpanish.TextureBuilder;

/// <summary>What one export run did.</summary>
public sealed record ExportSummary(int Exported, int Unchanged, int Removed, int Failed);

/// <summary>
/// Brings the distribution directory in line with the .psd sources: exports what is new or changed,
/// leaves the rest alone, removes textures whose source is gone and rewrites <c>manifest.json</c>.
/// </summary>
public static class TextureExporter
{
    /// <param name="sources">Root of the .psd tree; a file's relative path is its game path.</param>
    /// <param name="outDir">Distribution directory: <c>manifest.json</c> and <c>tex/</c>.</param>
    /// <param name="readGameFile">Returns the vanilla file at a game path, or null if the game has none. Called by one thread at a time, like the other two.</param>
    /// <param name="log">Receives one line per skipped source.</param>
    /// <param name="progress">Receives one line per source that has to be encoded, with its position among all sources.</param>
    public static ExportSummary Run(
        string sources, string outDir, Func<string, byte[]?> readGameFile, Action<string> log, Action<string>? progress = null)
    {
        var manifestPath = Path.Combine(outDir, "manifest.json");
        var previous = File.Exists(manifestPath) ? TextureManifest.Parse(File.ReadAllText(manifestPath)) : TextureManifest.Empty;
        if (previous.Schema > TextureManifest.CurrentSchema)
        {
            throw new InvalidDataException($"{manifestPath} has schema {previous.Schema}; this tool writes schema {TextureManifest.CurrentSchema}.");
        }

        var known = previous.Textures.ToDictionary(t => t.Path, StringComparer.Ordinal);
        using var dictionaries = TextureDictionaries.Load(outDir, previous, log);
        var current = new ConcurrentDictionary<string, TextureManifestEntry>(StringComparer.Ordinal);
        int exported = 0, unchanged = 0, failed = 0;
        var callbacks = new Lock();
        byte[]? GameFile(string path)
        {
            lock (callbacks)
            {
                return readGameFile(path);
            }
        }

        var psds = Directory.EnumerateFiles(sources, "*.psd", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        var oneByOne = Partitioner.Create(psds.Index(), EnumerablePartitionerOptions.NoBuffering);
        Parallel.ForEach(oneByOne, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, item =>
        {
            var (n, psd) = item;
            var gameFile = Path.ChangeExtension(Path.GetRelativePath(sources, psd), ".tex").Replace('\\', '/');
            // The low-resolution twin of an _hr1 texture is the same picture at half size, unless
            // someone drew it by hand: a .psd of its own next to this one wins.
            var twin = GamePath.LowResTwin(gameFile) is { } t && GameFile(t) is not null
                && !File.Exists(Path.Combine(sources, Path.ChangeExtension(t, ".psd"))) ? t : null;
            string[] targets = twin is null ? [gameFile] : [gameFile, twin];
            try
            {
                var source = File.ReadAllBytes(psd);
                var sourceHash = Hash(source);
                var vanilla = targets.Select(path => GameFile(path) ?? throw new InvalidDataException($"{path}: no such texture in the game.")).ToArray();

                PsdImage? image = null;
                var announced = false;
                for (var i = 0; i < targets.Length; i++)
                {
                    var vanillaHash = Hash(vanilla[i]);
                    var file = Path.Combine(outDir, "tex", targets[i] + ".zst");
                    var dictionary = dictionaries.NameFor(targets[i]);
                    var upToDate = known.TryGetValue(targets[i], out var entry) && entry.SourceSha256 == sourceHash
                        && entry.VanillaSha256 == vanillaHash && File.Exists(file);
                    if (upToDate && entry!.Dictionary == dictionary)
                    {
                        current[targets[i]] = entry;
                        Interlocked.Increment(ref unchanged);
                        continue;
                    }

                    if (!announced)
                    {
                        lock (callbacks)
                        {
                            progress?.Invoke($"[{n + 1}/{psds.Count}] {gameFile}");
                        }

                        announced = true;
                    }

                    // Same picture, other dictionary: repack what is published instead of encoding it again.
                    byte[]? tex = null;
                    if (upToDate)
                    {
                        try
                        {
                            tex = TextureCodec.Decompress(File.ReadAllBytes(file), dictionaries.Content(entry!.Dictionary));
                        }
                        catch (Exception error) when (error is ZstdSharp.ZstdException or InvalidDataException)
                        {
                            // An interrupted run left a file the manifest no longer describes, or its
                            // dictionary was renamed or removed: encode it again.
                        }
                    }

                    if (tex is null)
                    {
                        image ??= PsdComposite.Read(source);
                        var (width, height, _) = TexFile.ReadShape(vanilla[i]);
                        tex = TexFile.Build(i == 0 ? image : image.Halve().PadTo(width, height), vanilla[i], targets[i]);
                    }

                    var packed = dictionaries.Compress(tex, dictionary);
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllBytes(file, packed);
                    current[targets[i]] = new TextureManifestEntry(targets[i], Hash(packed), packed.Length, vanillaHash, sourceHash, dictionary);
                    Interlocked.Increment(ref exported);
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException)
            {
                Interlocked.Increment(ref failed);
                lock (callbacks)
                {
                    log($"SKIP {error.Message}");
                }

                // A source that fails keeps whatever was published for it before, unless its
                // dictionary is gone: no reader could open that file again.
                foreach (var path in targets)
                {
                    if (!current.ContainsKey(path) && known.TryGetValue(path, out var entry) && dictionaries.Has(entry.Dictionary))
                    {
                        current[path] = entry;
                    }
                }
            }
        });

        var removed = 0;
        var texRoot = Path.Combine(outDir, "tex");
        if (Directory.Exists(texRoot))
        {
            foreach (var file in Directory.EnumerateFiles(texRoot, "*.tex.zst", SearchOption.AllDirectories).ToList())
            {
                var path = Path.GetRelativePath(texRoot, file).Replace('\\', '/')[..^".zst".Length];
                if (!current.ContainsKey(path))
                {
                    File.Delete(file);
                    removed++;
                }
            }
        }

        var json = new TextureManifest(
            TextureManifest.CurrentSchema,
            [.. current.Values],
            dictionaries.Used(current.Values)).ToJson();
        if (!File.Exists(manifestPath) || File.ReadAllText(manifestPath) != json)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(manifestPath, json);
        }

        return new ExportSummary(exported, unchanged, removed, failed);
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
}
