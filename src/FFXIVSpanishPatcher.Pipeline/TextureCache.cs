using System.Security.Cryptography;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>What the cache needs to match a published manifest.</summary>
/// <param name="ToDownload">Textures missing from the cache or published with other content.</param>
/// <param name="ToDelete">Game paths cached but no longer published.</param>
/// <param name="Dictionaries">Dictionaries the textures to download need and the cache lacks.</param>
public sealed record TextureDelta(
    IReadOnlyList<TextureManifestEntry> ToDownload,
    IReadOnlyList<string> ToDelete,
    IReadOnlyList<TextureDictionaryEntry> Dictionaries)
{
    public long DownloadBytes => ToDownload.Sum(t => t.Size) + Dictionaries.Sum(d => d.Size);
}

/// <summary>
/// Local store of downloaded textures (<c>.tex.zst</c>, verified) plus the manifest entries they
/// were verified against. Nothing enters the cache without matching its published hash, and a file
/// damaged later is deleted when it is read. Paths and dictionary names come from a downloaded
/// manifest: one that could leave the cache directory is ignored everywhere, never joined to a path.
/// </summary>
public sealed class TextureCache(string directory)
{
    private Dictionary<string, TextureManifestEntry>? index;
    private Dictionary<string, TextureDictionaryEntry> dictionaries = new(StringComparer.Ordinal);

    private string ManifestPath => Path.Combine(directory, "manifest.json");

    /// <summary>Where a texture's compressed file lives in the cache.</summary>
    public string FilePath(string gamePath) => Path.Combine(directory, "tex", gamePath + ".zst");

    /// <summary>Where a dictionary's published file lives in the cache.</summary>
    public string DictionaryPath(string name) => Path.Combine(directory, "dict", name + ".zst");

    /// <summary>Entries whose files are in the cache, together with the dictionary they need.</summary>
    public IReadOnlyList<TextureManifestEntry> Entries() =>
        [.. Index().Values.Where(t => File.Exists(FilePath(t.Path)) && (t.Dictionary is null || HasDictionary(t.Dictionary)))];

    /// <summary>
    /// The dictionary a cached texture was compressed with, decompressed and ready to use; null
    /// when the texture needs none.
    /// </summary>
    public byte[]? ReadDictionary(TextureManifestEntry texture)
    {
        if (texture.Dictionary is null)
        {
            return null;
        }

        Index();
        return dictionaries.TryGetValue(texture.Dictionary, out var entry)
            ? Unpack(DictionaryPath(texture.Dictionary), null, entry.Sha256, entry.Size)
            : throw new InvalidDataException("Missing dictionary metadata: " + texture.Dictionary);
    }

    /// <summary>A cached texture, decompressed with <see cref="ReadDictionary"/>'s result.</summary>
    public byte[] Read(TextureManifestEntry texture, byte[]? dictionary) =>
        Unpack(FilePath(texture.Path), dictionary, texture.Sha256, texture.Size);

    /// <summary>
    /// A file a power cut left empty, damaged, or modified on disk is deleted: the next update
    /// downloads it again.
    /// </summary>
    private static byte[] Unpack(string path, byte[]? dictionary, string? expectedSha256 = null, long expectedSize = -1)
    {
        try
        {
            var compressed = File.ReadAllBytes(path);
            if (expectedSize >= 0 && compressed.LongLength != expectedSize)
            {
                throw new InvalidDataException("Size mismatch: " + path);
            }

            if (expectedSha256 is not null && Convert.ToHexStringLower(SHA256.HashData(compressed)) != expectedSha256)
            {
                throw new InvalidDataException("Hash mismatch: " + path);
            }

            // An empty file decompresses to nothing, without an error.
            var bytes = TextureCodec.Decompress(compressed, dictionary);
            return bytes.Length > 0 ? bytes : throw new InvalidDataException("Empty: " + path);
        }
        catch (Exception exception) when (exception is ZstdSharp.ZstdException or InvalidDataException)
        {
            File.Delete(path);
            throw;
        }
    }

    private bool HasDictionary(string name) => dictionaries.ContainsKey(name) && File.Exists(DictionaryPath(name));

    /// <summary>
    /// The published entries a cache can ever hold. The rest are refused on arrival, so a
    /// comparison of "published" against "cached" must leave them out or it never matches.
    /// </summary>
    public static IReadOnlyList<TextureManifestEntry> Storable(TextureManifest published) =>
        [.. published.Textures.Where(t => IsSafe(t) && (t.Dictionary is null || published.DictionaryOf(t) is not null))];

    /// <summary>Compares the cache with what is published now.</summary>
    /// <param name="wanted">The published textures to have; the others stay as they are. Without it, all of them.</param>
    public TextureDelta Diff(TextureManifest published, IEnumerable<TextureManifestEntry>? wanted = null)
    {
        var cached = Entries().ToDictionary(t => t.Path, StringComparer.Ordinal);
        var publishedPaths = published.Textures.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        TextureManifestEntry[] toDownload =
            [.. (wanted ?? published.Textures).Where(t => IsSafe(t) && (!cached.TryGetValue(t.Path, out var have) || have.Sha256 != t.Sha256))];
        return new TextureDelta(
            toDownload,
            [.. cached.Keys.Where(path => !publishedPaths.Contains(path)).Order(StringComparer.Ordinal)],
            [.. toDownload.Select(published.DictionaryOf).OfType<TextureDictionaryEntry>().Distinct()
                .Where(d => !HasDictionary(d.Name) || dictionaries[d.Name].Sha256 != d.Sha256)]);
    }

    /// <summary>Adds a downloaded dictionary; false, leaving the cache untouched, when the bytes are not the published ones.</summary>
    public bool StoreDictionary(TextureDictionaryEntry entry, byte[] published)
    {
        if (!GamePath.IsSafeName(entry.Name)
            || published.LongLength != entry.Size || Convert.ToHexStringLower(SHA256.HashData(published)) != entry.Sha256)
        {
            return false;
        }

        Index();
        WriteWhole(DictionaryPath(entry.Name), published);
        dictionaries[entry.Name] = entry;
        return true;
    }

    /// <summary>
    /// Adds a downloaded texture. Returns false, leaving the cache untouched, when the bytes are not
    /// the published ones. The index on disk is written by <see cref="Flush"/>: a batch of stores
    /// costs one write, and a texture stored but not yet flushed is simply fetched again after a crash.
    /// </summary>
    public bool Store(TextureManifestEntry entry, byte[] compressed)
    {
        if (!IsSafe(entry)
            || compressed.LongLength != entry.Size || Convert.ToHexStringLower(SHA256.HashData(compressed)) != entry.Sha256)
        {
            return false;
        }

        WriteWhole(FilePath(entry.Path), compressed);
        Index()[entry.Path] = entry;
        return true;
    }

    // Only textures: the manifest must not be able to replace any other game file, nor collide
    // with a translated EXD page.
    private static bool IsSafe(TextureManifestEntry texture) =>
        GamePath.IsSafe(texture.Path) && texture.Path.EndsWith(".tex", StringComparison.Ordinal)
        && (texture.Dictionary is null || GamePath.IsSafeName(texture.Dictionary));

    private static void WriteWhole(string target, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + ".part";
        File.WriteAllBytes(temporary, bytes);
        WhenFree(() => File.Move(temporary, target, overwrite: true));
    }

    /// <summary>
    /// Windows does not replace or delete a file while a game client reads it. A read lasts milliseconds:
    /// one more try, instead of ending the whole download.
    /// </summary>
    private static void WhenFree(Action change)
    {
        try
        {
            change();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Thread.Sleep(100);
            change();
        }
    }

    /// <summary>Drops textures that are no longer published.</summary>
    public void Remove(IEnumerable<string> gamePaths)
    {
        foreach (var path in gamePaths)
        {
            WhenFree(() => File.Delete(FilePath(path)));
            Index().Remove(path);
        }

        Flush();
    }

    /// <summary>
    /// Drops the dictionaries no published texture uses, and the cached textures that needed them:
    /// nothing could read those again. What is published decides, not what is cached: a dictionary
    /// fetched in a run that then stored no texture is kept for the next one.
    /// </summary>
    public void KeepDictionaries(TextureManifest published)
    {
        Index();
        var needed = published.Textures.Select(t => t.Dictionary).ToHashSet(StringComparer.Ordinal);
        var unused = dictionaries.Keys.Where(name => !needed.Contains(name)).ToHashSet(StringComparer.Ordinal);
        if (unused.Count == 0)
        {
            return;
        }

        foreach (var name in unused)
        {
            WhenFree(() => File.Delete(DictionaryPath(name)));
            dictionaries.Remove(name);
        }

        Remove(Index().Values.Where(t => t.Dictionary is not null && unused.Contains(t.Dictionary)).Select(t => t.Path).ToList());
    }

    /// <summary>Writes the index of stored textures to disk.</summary>
    public void Flush()
    {
        if (index is null)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var temporary = ManifestPath + ".part";
        File.WriteAllText(temporary, new TextureManifest(TextureManifest.CurrentSchema, [.. index.Values], [.. dictionaries.Values]).ToJson());
        WhenFree(() => File.Move(temporary, ManifestPath, overwrite: true));
    }

    /// <summary>Empties the cache.</summary>
    public void Purge()
    {
        index = [];
        dictionaries.Clear();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Bytes the cached textures take on disk.</summary>
    public long SizeBytes() => Entries().Sum(t => t.Size) + dictionaries.Values.Where(d => File.Exists(DictionaryPath(d.Name))).Sum(d => d.Size);

    private Dictionary<string, TextureManifestEntry> Index()
    {
        if (index is not null)
        {
            return index;
        }

        index = new Dictionary<string, TextureManifestEntry>(StringComparer.Ordinal);
        if (File.Exists(ManifestPath))
        {
            try
            {
                var manifest = TextureManifest.Parse(File.ReadAllText(ManifestPath));
                if (manifest.IsSupported)
                {
                    // The index is a file on disk like any other: the same test applies to it.
                    foreach (var entry in manifest.Textures.Where(IsSafe))
                    {
                        index[entry.Path] = entry;
                    }

                    foreach (var dictionary in (manifest.Dictionaries ?? []).Where(d => GamePath.IsSafeName(d.Name)))
                    {
                        dictionaries[dictionary.Name] = dictionary;
                    }
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // an unreadable index means an empty cache: everything is fetched again
            }
        }

        return index;
    }
}
