using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class TextureCacheTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "texture-cache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (TextureManifestEntry Entry, byte[] Bytes) Texture(string path, string content)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        return (new TextureManifestEntry(path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, "vanilla", "source"), bytes);
    }

    private static TextureManifest Manifest(params TextureManifestEntry[] entries) => new(TextureManifest.CurrentSchema, entries);

    [Fact]
    public void Diff_AnEmptyCacheNeedsEverything()
    {
        var (a, _) = Texture("ui/a.tex", "a");
        var (b, _) = Texture("ui/b.tex", "bb");

        var delta = new TextureCache(directory).Diff(Manifest(a, b));

        Assert.Equal([a, b], delta.ToDownload);
        Assert.Empty(delta.ToDelete);
        Assert.Equal(3, delta.DownloadBytes);
    }

    [Fact]
    public void Diff_OnlyAddedChangedAndRemovedTexturesShowUp()
    {
        var cache = new TextureCache(directory);
        var (kept, keptBytes) = Texture("ui/kept.tex", "kept");
        var (old, oldBytes) = Texture("ui/changed.tex", "old");
        var (gone, goneBytes) = Texture("ui/gone.tex", "gone");
        Assert.True(cache.Store(kept, keptBytes));
        Assert.True(cache.Store(old, oldBytes));
        Assert.True(cache.Store(gone, goneBytes));
        var (changed, _) = Texture("ui/changed.tex", "new");
        var (added, _) = Texture("ui/added.tex", "added");

        var delta = cache.Diff(Manifest(kept, changed, added));

        Assert.Equal([changed, added], delta.ToDownload);
        Assert.Equal(["ui/gone.tex"], delta.ToDelete);
    }

    [Fact]
    public void Store_RejectsBytesThatAreNotThePublishedOnes()
    {
        var cache = new TextureCache(directory);
        var (entry, _) = Texture("ui/a.tex", "right");

        Assert.False(cache.Store(entry, "wrong"u8.ToArray()));

        Assert.False(File.Exists(cache.FilePath("ui/a.tex")));
        Assert.Empty(cache.Entries());
    }

    [Theory]
    [InlineData("../outside.tex")]
    [InlineData("ui/../../outside.tex")]
    [InlineData("/abs/outside.tex")]
    [InlineData("C:/outside.tex")]
    [InlineData("ui\\outside.tex")]
    [InlineData("exd/addon_0_en.exd")]      // safe, but not a texture: the manifest may only replace textures
    public void Store_APathThatLeavesTheCacheIsRefusedAndNeverAskedFor(string path)
    {
        var (entry, bytes) = Texture(path, "x");
        var cache = new TextureCache(directory);

        Assert.False(cache.Store(entry, bytes));
        Assert.Empty(cache.Diff(Manifest(entry)).ToDownload);
        Assert.False(Directory.Exists(directory));      // nothing was written, inside or outside
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    public void StoreDictionary_ANameThatIsNotOneSafeSegmentIsRefused(string name)
    {
        var bytes = "d"u8.ToArray();
        var dictionary = new TextureDictionaryEntry(name, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.Length);
        var cache = new TextureCache(directory);
        var (texture, _) = Texture("ui/a.tex", "a");

        Assert.False(cache.StoreDictionary(dictionary, bytes));
        Assert.Empty(cache.Diff(new TextureManifest(TextureManifest.CurrentSchema, [texture with { Dictionary = name }], [dictionary])).ToDownload);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void Diff_AFileDeletedBehindTheCachesBackIsFetchedAgain()
    {
        var cache = new TextureCache(directory);
        var (entry, bytes) = Texture("ui/a.tex", "a");
        cache.Store(entry, bytes);
        File.Delete(cache.FilePath("ui/a.tex"));

        Assert.Equal([entry], cache.Diff(Manifest(entry)).ToDownload);
    }

    [Fact]
    public void Remove_DropsFilesAndEntries()
    {
        var cache = new TextureCache(directory);
        var (a, aBytes) = Texture("ui/a.tex", "a");
        var (b, bBytes) = Texture("ui/b.tex", "b");
        cache.Store(a, aBytes);
        cache.Store(b, bBytes);

        cache.Remove(["ui/a.tex"]);

        Assert.Equal([b], cache.Entries());
        Assert.False(File.Exists(cache.FilePath("ui/a.tex")));
        Assert.Empty(cache.Diff(Manifest(b)).ToDownload);
    }

    // Publishing everything again under new dictionaries must not leave the old files behind for good.
    [Fact]
    public void KeepDictionaries_AlsoDropsTheTexturesNothingCanReadAnymore()
    {
        var bytes = "d"u8.ToArray();
        var dictionary = new TextureDictionaryEntry("old", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.Length);
        var (plain, plainBytes) = Texture("ui/plain.tex", "plain");
        var (packed, packedBytes) = Texture("ui/packed.tex", "packed");
        packed = packed with { Dictionary = "old" };
        var cache = new TextureCache(directory);
        Assert.True(cache.StoreDictionary(dictionary, bytes));
        Assert.True(cache.Store(plain, plainBytes));
        Assert.True(cache.Store(packed, packedBytes));

        cache.KeepDictionaries(new TextureManifest(TextureManifest.CurrentSchema, [plain, packed], [dictionary]));
        Assert.Equal(2, cache.Entries().Count);

        cache.KeepDictionaries(new TextureManifest(TextureManifest.CurrentSchema, [plain, packed with { Dictionary = "new" }], [dictionary with { Name = "new" }]));

        Assert.False(File.Exists(cache.FilePath(packed.Path)));
        Assert.False(File.Exists(cache.DictionaryPath("old")));
        Assert.Equal([plain], new TextureCache(directory).Entries());
    }

    [Fact]
    public void Purge_LeavesNothing()
    {
        var cache = new TextureCache(directory);
        var (a, aBytes) = Texture("ui/a.tex", "a");
        cache.Store(a, aBytes);
        Assert.Equal(1, cache.SizeBytes());

        cache.Purge();

        Assert.False(Directory.Exists(directory));
        Assert.Equal(0, cache.SizeBytes());
    }

    [Fact]
    public void Flush_MakesStoredTexturesVisibleToANewInstance()
    {
        var cache = new TextureCache(directory);
        var (a, aBytes) = Texture("ui/a.tex", "a");
        cache.Store(a, aBytes);
        Assert.Empty(new TextureCache(directory).Entries());      // stored, not yet flushed

        cache.Flush();

        Assert.Equal([a], new TextureCache(directory).Entries());
    }

    [Fact]
    public void Entries_ACorruptIndexMeansAnEmptyCache()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "manifest.json"), "{ not json");

        Assert.Empty(new TextureCache(directory).Entries());
    }
}
