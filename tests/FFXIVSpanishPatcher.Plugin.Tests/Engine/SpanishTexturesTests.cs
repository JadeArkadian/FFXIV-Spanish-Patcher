using System.Buffers.Binary;
using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class SpanishTexturesTests : IDisposable
{
    private const string Icon = "ui/icon/120000/en/120001.tex";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "spanish-textures-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    /// <summary>A .tex: an 80-byte header with format, width and height, then the pixels.</summary>
    private static byte[] Tex(ushort width, ushort height = 32, uint format = 0x6432, int seed = 1)
    {
        var bytes = new byte[80 + width * height];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), format);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), width);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), height);
        bytes[14] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1C), 80);
        new Random(seed).NextBytes(bytes.AsSpan(80));
        return bytes;
    }

    /// <summary>The game's own texture each translation was made for.</summary>
    private static readonly byte[] Vanilla = Tex(64, seed: 9);

    private static TextureManifestEntry Entry(string path, byte[] compressed, string? dictionary = null)
        => new(path, Convert.ToHexStringLower(SHA256.HashData(compressed)), compressed.Length, Convert.ToHexStringLower(SHA256.HashData(Vanilla)), "source", dictionary);

    private SpanishTextures Open(Func<string, byte[]?>? vanilla = null) => new(_directory, vanilla ?? (_ => Vanilla));

    private void Store(string path, byte[] tex)
    {
        var cache = new TextureCache(_directory);
        var compressed = TextureCodec.Compress(tex, null);
        Assert.True(cache.Store(Entry(path, compressed), compressed));
        cache.Flush();
    }

    [Fact]
    public void Missing_cache_has_nothing()
    {
        var textures = Open();

        Assert.Equal(0, textures.Count);
        Assert.Null(textures.Read(Icon));
    }

    [Fact]
    public void Reads_a_stored_texture()
    {
        var tex = Tex(64);
        Store(Icon, tex);

        var textures = Open();

        Assert.Equal(1, textures.Count);
        Assert.True(textures.Has(Icon));
        Assert.Equal(tex, textures.Read(Icon));
    }

    /// <summary>The game reads as many bytes as the header promises: fewer would be read past the end.</summary>
    [Theory]
    [InlineData(1, 80u)]
    [InlineData(0, 96u)]
    [InlineData(0, 0u)]
    [InlineData(0, uint.MaxValue)]
    public void A_texture_without_all_its_pixels_is_not_used(int missing, uint dataOffset)
    {
        var tex = Tex(64);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(0x1C), dataOffset);
        Store(Icon, tex[..^missing]);

        Assert.Null(Open().Read(Icon));
    }

    /// <summary>What is published: the texture and the dictionary it needs.</summary>
    private TextureManifest StoreWithDictionary(byte[] tex)
    {
        var dictionary = Tex(64, seed: 2);
        var cache = new TextureCache(_directory);
        var published = TextureCodec.Compress(dictionary, null);
        var dictionaryEntry = new TextureDictionaryEntry("icons", Convert.ToHexStringLower(SHA256.HashData(published)), published.Length);
        Assert.True(cache.StoreDictionary(dictionaryEntry, published));
        var compressed = TextureCodec.Compress(tex, dictionary);
        var entry = Entry(Icon, compressed, "icons");
        Assert.True(cache.Store(entry, compressed));
        cache.Flush();
        return new TextureManifest(TextureManifest.CurrentSchema, [entry], [dictionaryEntry]);
    }

    [Fact]
    public void Reads_with_dictionary()
    {
        var tex = Tex(64);
        StoreWithDictionary(tex);

        var textures = Open();

        Assert.Equal(tex, textures.Read(Icon));
    }

    /// <summary>The first download, or one after emptying the cache: the reader opened before the dictionary existed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_with_a_dictionary_downloaded_after_opening(bool emptied)
    {
        var textures = new SpanishTextures(_directory, _ => Vanilla, emptied);
        var tex = Tex(64);

        textures.Add(StoreWithDictionary(tex).Textures[0]);

        Assert.Equal(tex, textures.Read(Icon));
    }

    /// <summary>A power cut right after the download can leave a file empty or full of zeros.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 100)]
    [InlineData(true, 0)]
    [InlineData(true, 100)]
    public void A_damaged_file_reads_null_and_is_downloaded_again(bool dictionary, int zeros)
    {
        var published = StoreWithDictionary(Tex(64));
        var cache = new TextureCache(_directory);
        File.WriteAllBytes(dictionary ? cache.DictionaryPath("icons") : cache.FilePath(Icon), new byte[zeros]);

        Assert.Null(Open().Read(Icon));

        var update = new TextureCache(_directory).Diff(published);
        Assert.Equal(published.Textures, update.ToDownload);
        Assert.Equal(dictionary ? published.Dictionaries : [], update.Dictionaries);
    }

    [Fact]
    public async Task Concurrent_reads_agree()
    {
        var tex = Tex(256, 256);
        Store(Icon, tex);
        var textures = Open();

        var reads = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => textures.Read(Icon))));

        Assert.All(reads, read => Assert.Equal(tex, read));
    }

    [Fact]
    public void Changed_original_reads_null()
    {
        Store(Icon, Tex(64));

        var textures = Open(_ => Tex(64, seed: 10));

        Assert.True(textures.Has(Icon));
        Assert.Null(textures.Read(Icon));
    }

    [Fact]
    public void Missing_original_reads_null()
    {
        Store(Icon, Tex(64));

        Assert.Null(Open(_ => null).Read(Icon));
    }

    [Fact]
    public void Original_is_checked_once_per_path()
    {
        Store(Icon, Tex(64));
        var reads = 0;
        var textures = Open(_ =>
        {
            Interlocked.Increment(ref reads);
            return Vanilla;
        });

        textures.Read(Icon);
        textures.Read(Icon);

        Assert.Equal(1, reads);
    }

    [Fact]
    public void Added_texture_is_read_at_once()
    {
        const string Other = "ui/icon/120000/en/120002.tex";
        var textures = Open();
        var tex = Tex(64, seed: 3);
        var compressed = TextureCodec.Compress(tex, null);
        var entry = Entry(Other, compressed);
        Assert.True(new TextureCache(_directory).Store(entry, compressed));

        textures.Add(entry);

        Assert.True(textures.Has(Other));
        Assert.Equal(tex, textures.Read(Other));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]      // off in the window: English, key or no key
    [InlineData(true, false, true)]      // key held
    [InlineData(true, true, true)]
    public void Inactive_category_shows_original(bool original, bool inactive, bool expected)
    {
        var off = inactive ? new HashSet<string> { "rotulos" } : [];

        Assert.Equal(expected, TextureHooks.ShowsOriginal(original, Icon, off));
    }

    [Fact]
    public void Same_shape_compares_format_and_size()
    {
        Assert.True(SpanishTextures.SameShape(Tex(64), Tex(64, seed: 3)));
        Assert.False(SpanishTextures.SameShape(Tex(64), Tex(128)));
        Assert.False(SpanishTextures.SameShape(Tex(64), Tex(64, format: 0x1450)));
        Assert.False(SpanishTextures.SameShape(Tex(64), Tex(64).AsSpan(0, 15)));
        var mips = Tex(64);
        mips[14] = 2;
        Assert.False(SpanishTextures.SameShape(Tex(64), mips));
    }

    [Fact]
    public void Same_shape_allows_another_format_with_the_same_block_size()
    {
        const uint Bc1 = 0x3420, Bc3 = 0x3431, Bc7 = 0x6432;

        Assert.True(SpanishTextures.SameShape(Tex(64, format: Bc3), Tex(64, format: Bc7)));
        Assert.False(SpanishTextures.SameShape(Tex(64, format: Bc1), Tex(64, format: Bc7)));
        Assert.False(SpanishTextures.SameShape(Tex(64, format: 0x1450), Tex(64, format: Bc7)));
    }
}
