using System.Security.Cryptography;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>What the cache needs to match a published manifest.</summary>
/// <param name="ToDownload">Textures missing from the cache or published with other content.</param>
/// <param name="ToDelete">Game paths cached but no longer published.</param>
public sealed record TextureDelta(IReadOnlyList<TextureManifestEntry> ToDownload, IReadOnlyList<string> ToDelete)
{
    public bool IsEmpty => ToDownload.Count == 0 && ToDelete.Count == 0;

    public long DownloadBytes => ToDownload.Sum(t => t.Size);
}

/// <summary>
/// Local store of downloaded textures (<c>.tex.zst</c>, verified) plus the manifest entries they
/// were verified against. Nothing enters the cache without matching its published hash, so a file
/// that is present is whole.
/// </summary>
public sealed class TextureCache(string directory)
{
    private string ManifestPath => Path.Combine(directory, "manifest.json");

    /// <summary>Where a texture's compressed file lives in the cache.</summary>
    public string FilePath(string gamePath) => Path.Combine(directory, "tex", gamePath + ".zst");

    /// <summary>Entries whose files are in the cache.</summary>
    public IReadOnlyList<TextureManifestEntry> Entries()
    {
        if (!File.Exists(ManifestPath))
        {
            return [];
        }

        try
        {
            var manifest = TextureManifest.Parse(File.ReadAllText(ManifestPath));
            return manifest.IsSupported ? [.. manifest.Textures.Where(t => File.Exists(FilePath(t.Path)))] : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];      // an unreadable index means an empty cache: everything is fetched again
        }
    }

    /// <summary>Compares the cache with what is published now.</summary>
    public TextureDelta Diff(TextureManifest published)
    {
        var cached = Entries().ToDictionary(t => t.Path, StringComparer.Ordinal);
        var wanted = published.Textures.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        return new TextureDelta(
            [.. published.Textures.Where(t => !cached.TryGetValue(t.Path, out var have) || have.Sha256 != t.Sha256)],
            [.. cached.Keys.Where(path => !wanted.Contains(path)).Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Adds a downloaded texture. Returns false, leaving the cache untouched, when the bytes are not
    /// the published ones.
    /// </summary>
    public bool Store(TextureManifestEntry entry, byte[] compressed)
    {
        if (compressed.LongLength != entry.Size || Convert.ToHexStringLower(SHA256.HashData(compressed)) != entry.Sha256)
        {
            return false;
        }

        var target = FilePath(entry.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + ".part";
        File.WriteAllBytes(temporary, compressed);
        File.Move(temporary, target, overwrite: true);
        // shortcut: the index is re-read and rewritten per texture (fine for hundreds), batch it if a first download of thousands gets slow
        Save([.. Entries().Where(t => t.Path != entry.Path), entry]);
        return true;
    }

    /// <summary>Drops textures that are no longer published.</summary>
    public void Remove(IEnumerable<string> gamePaths)
    {
        var gone = gamePaths.ToHashSet(StringComparer.Ordinal);
        var kept = Entries().Where(t => !gone.Contains(t.Path)).ToList();
        foreach (var path in gone)
        {
            File.Delete(FilePath(path));
        }

        Save(kept);
    }

    /// <summary>Empties the cache.</summary>
    public void Purge()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Bytes the cached textures take on disk.</summary>
    public long SizeBytes() => Entries().Sum(t => t.Size);

    private void Save(IReadOnlyList<TextureManifestEntry> entries)
    {
        Directory.CreateDirectory(directory);
        var temporary = ManifestPath + ".part";
        File.WriteAllText(temporary, new TextureManifest(TextureManifest.CurrentSchema, entries).ToJson());
        File.Move(temporary, ManifestPath, overwrite: true);
    }
}
