using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using FFXIVSpanishPatcher.Pipeline;

namespace XivSpanish.TextureBuilder;

/// <summary>One line of <c>dictionaries.json</c>: which game paths share a compression dictionary.</summary>
/// <param name="Name">File name under <c>dict/</c>. A dictionary is never rebuilt: a new style takes a new name.</param>
/// <param name="Prefixes">Game path prefixes of the textures that use it.</param>
/// <param name="Samples">How many high-resolution textures, and as many low-resolution ones, go into it.</param>
public sealed record TextureDictionaryConfig(string Name, string[] Prefixes, int Samples = 30);

/// <summary>
/// The shared dictionaries of a distribution directory. A dictionary is the distinct 4x4 blocks of
/// a handful of already published textures; the rest of its group is compressed against it. Textures
/// outside every group, and groups with nothing published yet, are compressed on their own.
/// Compressing is safe from several threads.
/// </summary>
public sealed class TextureDictionaries : IDisposable
{
    private readonly List<TextureDictionaryConfig> configs = [];
    private readonly Dictionary<string, (byte[] Content, TextureDictionaryEntry Entry)> ready = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentBag<ZstdSharp.Compressor>> idle = new(StringComparer.Ordinal);

    public static TextureDictionaries Load(string outDir, TextureManifest previous, Action<string> log)
    {
        var set = new TextureDictionaries();
        var configPath = Path.Combine(outDir, "dictionaries.json");
        if (!File.Exists(configPath))
        {
            return set;
        }

        set.configs.AddRange(JsonSerializer.Deserialize<List<TextureDictionaryConfig>>(File.ReadAllText(configPath), JsonSerializerOptions.Web) ?? []);
        foreach (var config in set.configs)
        {
            var file = Path.Combine(outDir, "dict", config.Name + ".zst");
            if (!File.Exists(file))
            {
                var content = Build(outDir, previous, config, set);
                if (content.Length == 0)
                {
                    log($"NOTE dictionary {config.Name}: nothing published to build it from yet; run the export again.");
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // The dictionary itself is long and self-similar: the wide window pays here too.
                using var compressor = new ZstdSharp.Compressor(19);
                compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_windowLog, TextureCodec.WindowLog);
                compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_enableLongDistanceMatching, 1);
                File.WriteAllBytes(file, compressor.Wrap(content).ToArray());
            }

            var published = File.ReadAllBytes(file);
            set.ready[config.Name] = (
                TextureCodec.Decompress(published, null),
                new TextureDictionaryEntry(config.Name, Convert.ToHexStringLower(SHA256.HashData(published)), published.Length));
        }

        return set;
    }

    /// <summary>The dictionary a game path is compressed with, or null for none.</summary>
    public string? NameFor(string gamePath) =>
        configs.FirstOrDefault(c => ready.ContainsKey(c.Name) && c.Prefixes.Any(p => gamePath.StartsWith(p, StringComparison.Ordinal)))?.Name;

    public byte[]? Content(string? name) =>
        name is null ? null : ready.TryGetValue(name, out var found) ? found.Content
            : throw new InvalidDataException($"dictionary {name} is referenced by the manifest but dict/{name}.zst is missing.");

    public byte[] Compress(byte[] tex, string? name)
    {
        // One compressor works on one texture at a time, and loading its dictionary is slow: they are reused.
        var compressors = idle.GetOrAdd(name ?? string.Empty, _ => []);
        var compressor = compressors.TryTake(out var used) ? used : TextureCodec.CreateCompressor(Content(name));
        try
        {
            return compressor.Wrap(tex).ToArray();
        }
        finally
        {
            compressors.Add(compressor);
        }
    }

    /// <summary>
    /// Manifest entries of the dictionaries these textures reference. A texture kept from an earlier
    /// export may name a dictionary that is gone; readers treat such a texture as unavailable.
    /// </summary>
    public IReadOnlyList<TextureDictionaryEntry> Used(IEnumerable<TextureManifestEntry> textures) =>
        [.. textures.Select(t => t.Dictionary).OfType<string>().Distinct().Where(ready.ContainsKey).Select(name => ready[name].Entry)];

    /// <summary>True when a texture that names this dictionary can still be read.</summary>
    public bool Has(string? name) => name is null || ready.ContainsKey(name);

    public void Dispose()
    {
        foreach (var compressor in idle.Values.SelectMany(compressors => compressors))
        {
            compressor.Dispose();
        }
    }

    /// <summary>
    /// The blocks of evenly spaced published textures of the group, high resolution first, up to the
    /// size the window allows. Each block goes in once: readers keep the dictionary in memory, and
    /// repeating the empty background made it nine times larger without making any texture smaller.
    /// </summary>
    private static byte[] Build(string outDir, TextureManifest previous, TextureDictionaryConfig config, TextureDictionaries set)
    {
        var group = previous.Textures
            .Where(t => config.Prefixes.Any(p => t.Path.StartsWith(p, StringComparison.Ordinal)) && File.Exists(FileOf(outDir, t)))
            .OrderBy(t => t.Path, StringComparer.Ordinal)
            .ToList();
        using var content = new MemoryStream();
        var seen = new HashSet<UInt128>();
        foreach (var half in new[] { group.Where(t => GamePath.LowResTwin(t.Path) is not null), group.Where(t => GamePath.LowResTwin(t.Path) is null) })
        {
            var list = half.ToList();
            var take = Math.Min(config.Samples, list.Count);
            for (var i = 0; i < take; i++)
            {
                var texture = list[(int)((long)i * list.Count / take)];
                byte[] tex;
                try
                {
                    tex = TextureCodec.Decompress(File.ReadAllBytes(FileOf(outDir, texture)), set.Content(texture.Dictionary));
                }
                catch (Exception e) when (e is ZstdSharp.ZstdException or InvalidDataException)
                {
                    // A file an interrupted run left unreadable, or one that names a dictionary
                    // that was renamed away, is no sample; the export encodes it again.
                    continue;
                }

                if (content.Length + tex.Length > TextureCodec.MaxDictionaryBytes)
                {
                    break;
                }

                // The header is as long as five blocks, so blocks stay aligned.
                var blocks = MemoryMarshal.Cast<byte, UInt128>(tex).ToArray().Where(seen.Add).ToArray();
                content.Write(MemoryMarshal.AsBytes(blocks.AsSpan()));
            }
        }

        return content.ToArray();
    }

    private static string FileOf(string outDir, TextureManifestEntry texture) => Path.Combine(outDir, "tex", texture.Path + ".zst");
}
