using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.TextureBuilder;
using Xunit;
using ZstdSharp;

namespace FFXIVSpanishPatcher.Tests;

public class TextureBuilderTests
{
    private const int Width = 16;
    private const int Height = 8;

    /// <summary>Straight-alpha test pattern: an opaque gold block, a half-transparent one, the rest empty.</summary>
    private static byte[] StraightBgra()
    {
        var bgra = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                byte alpha = x < 8 ? (byte)255 : y < 4 ? (byte)128 : (byte)0;
                if (alpha == 0)
                {
                    continue;
                }

                var i = ((y * Width) + x) * 4;
                (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = (30, 170, 220, alpha);
            }
        }

        return bgra;
    }

    /// <summary>A minimal .psd holding only the composite, blended over white as editors write it.</summary>
    private static byte[] SyntheticPsd(byte[] bgra, bool packBits)
    {
        using var stream = new MemoryStream();
        void U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); stream.Write(b); }
        void U32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, (uint)v); stream.Write(b); }
        stream.Write("8BPS"u8);
        U16(1);
        stream.Write(new byte[6]);
        U16(4);
        U32(Height);
        U32(Width);
        U16(8);
        U16(3);
        U32(0);
        U32(0);
        U32(0);
        U16(packBits ? 1 : 0);
        var planes = new byte[4][];
        for (var c = 0; c < 4; c++)
        {
            planes[c] = new byte[Width * Height];
            for (var i = 0; i < Width * Height; i++)
            {
                int a = bgra[(i * 4) + 3];
                planes[c][i] = c == 3 ? (byte)a : (byte)(((bgra[(i * 4) + (2 - c)] * a) + (255 * (255 - a))) / 255);
            }
        }

        if (packBits)
        {
            // One literal run per row: length byte n-1 followed by n bytes.
            for (var i = 0; i < 4 * Height; i++)
            {
                U16(Width + 1);
            }

            foreach (var plane in planes)
            {
                for (var row = 0; row < Height; row++)
                {
                    stream.WriteByte(Width - 1);
                    stream.Write(plane, row * Width, Width);
                }
            }
        }
        else
        {
            foreach (var plane in planes)
            {
                stream.Write(plane);
            }
        }

        return stream.ToArray();
    }

    private static byte[] VanillaHeader(int width, int height, int mips = 1)
    {
        var tex = new byte[TexFile.HeaderSize + (width * height * 4)];
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(0), 0x00800000);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(4), 0x1450);
        BinaryPrimitives.WriteUInt16LittleEndian(tex.AsSpan(8), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(tex.AsSpan(10), (ushort)height);
        BinaryPrimitives.WriteUInt16LittleEndian(tex.AsSpan(14), (ushort)mips);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(28), TexFile.HeaderSize);
        return tex;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Composite_UndoesTheWhiteBlend(bool packBits)
    {
        var expected = StraightBgra();

        var image = PsdComposite.Read(SyntheticPsd(expected, packBits));

        Assert.Equal((Width, Height), (image.Width, image.Height));
        for (var i = 0; i < expected.Length; i += 4)
        {
            Assert.Equal(expected[i + 3], image.Bgra[i + 3]);
            for (var c = 0; c < 3; c++)
            {
                // Blending and un-blending round twice; at alpha 128 that is at most 2 levels.
                Assert.InRange(image.Bgra[i + c], expected[i + c] - 2, expected[i + c] + 2);
            }
        }
    }

    [Fact]
    public void Composite_RejectsAFileWithoutAlpha()
    {
        var psd = SyntheticPsd(StraightBgra(), packBits: false);
        BinaryPrimitives.WriteUInt16BigEndian(psd.AsSpan(12), 3);

        Assert.Throws<InvalidDataException>(() => PsdComposite.Read(psd));
    }

    [Fact]
    public void Build_KeepsTheVanillaHeaderAndEncodesBc7()
    {
        var bgra = StraightBgra();
        var vanilla = VanillaHeader(Width, Height);

        var tex = TexFile.Build(new PsdImage(Width, Height, bgra), vanilla, "test.tex");

        Assert.Equal(TexFile.Bc7Format, BinaryPrimitives.ReadUInt32LittleEndian(tex.AsSpan(4)));
        Assert.Equal((Width, Height, 1), TexFile.ReadShape(tex));
        Assert.Equal(vanilla[..4], tex[..4]);
        Assert.Equal(vanilla[8..TexFile.HeaderSize], tex[8..TexFile.HeaderSize]);
        var decoded = new BcDecoder().DecodeRaw(tex[TexFile.HeaderSize..], Width, Height, CompressionFormat.Bc7);
        Assert.Equal(255, decoded[0].a);
        Assert.InRange(decoded[0].r, 216, 224);
        Assert.Equal(0, decoded[(Height * Width) - 1].a);
    }

    [Fact]
    public void EncodeUniqueBlocks_MatchesThePlainEncodingByteForByte()
    {
        // 300 blocks wide forces a second row in the compact picture; repeats and noise both appear.
        const int width = 300 * 4, height = 3 * 4;
        var random = new Random(7);
        var noise = new byte[width * height * 4];
        random.NextBytes(noise);
        var bgra = new byte[noise.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                // Every third column of blocks repeats the same noisy block; the rest are their own.
                var source = x / 4 % 3 == 0 ? ((y % 4 * width) + (x % 4)) * 4 : i;
                noise.AsSpan(source, 4).CopyTo(bgra.AsSpan(i));
            }
        }

        Assert.Equal(TexFile.Encode(bgra, width, height), TexFile.EncodeUniqueBlocks(bgra, width, height));
    }

    /// <summary>
    /// A made-up banner: letters with soft edges over nothing, on a grainy background strip. Under
    /// transparency it keeps black, as a real .psd does.
    /// </summary>
    private static PsdImage Banner()
    {
        const int width = 256, height = 64;
        var random = new Random(11);
        var bgra = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var fromCentre = Math.Abs((x % 32) - 16) + (Math.Abs(y - 24) / 2.0);
                var alpha = y >= 48 ? 255 : (int)Math.Clamp((12 - fromCentre) * 300, 0, 255);
                if (alpha > 0)
                {
                    var grain = random.Next(8);
                    var i = ((y * width) + x) * 4;
                    (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = ((byte)(60 + grain), (byte)(150 + y + grain), (byte)(200 + grain), (byte)alpha);
                }
            }
        }

        return new PsdImage(width, height, bgra);
    }

    [Fact]
    public void RdoEncoder_CompressesBetterAndNoBlockLooksWorse()
    {
        var image = Banner();
        var plain = TexFile.EncodeUniqueBlocks(image.Bgra, image.Width, image.Height);

        var encoded = RdoEncoder.Encode(image, plain);

        Assert.Equal(plain.Length, encoded.Length);
        Assert.InRange(TextureCodec.Compress(encoded, null).Length, 1, TextureCodec.Compress(plain, null).Length * 8 / 10);
        var before = BlockErrors(image, plain);
        var after = BlockErrors(image, encoded);
        for (var b = 0; b < before.Length; b++)
        {
            Assert.True(after[b] <= Math.Max(before[b], 4) + 6, $"block {b}: {before[b]:f1} -> {after[b]:f1}");
        }
    }

    // The game scales the interface and mixes neighbours: black under a transparent pixel would show as a dark rim.
    [Fact]
    public void RdoEncoder_GivesTransparentPixelsTheColourNextToThem()
    {
        var image = Banner();

        var decoded = Decode(image, RdoEncoder.Encode(image, TexFile.EncodeUniqueBlocks(image.Bgra, image.Width, image.Height)));

        var rim = Enumerable.Range(1, decoded.Length - 2)
            .Where(i => i / image.Width < 48 && i % image.Width is > 0 and < 255
                && image.Bgra[(i * 4) + 3] == 0 && Math.Max(image.Bgra[((i - 1) * 4) + 3], image.Bgra[((i + 1) * 4) + 3]) > 200)
            .Select(i => (int)decoded[i].r).ToList();
        Assert.NotEmpty(rim);
        Assert.All(rim, red => Assert.InRange(red, 150, 255));
    }

    private static ColorRgba32[] Decode(PsdImage image, byte[] blocks) => new BcDecoder().DecodeRaw(blocks, image.Width, image.Height, CompressionFormat.Bc7);

    /// <summary>How far each 4x4 block is from the picture, seen over black and over white (root mean square, in levels).</summary>
    private static double[] BlockErrors(PsdImage image, byte[] blocks)
    {
        var decoded = Decode(image, blocks);
        var errors = new double[blocks.Length / 16];
        for (var i = 0; i < decoded.Length; i++)
        {
            double wanted = image.Bgra[(i * 4) + 3] / 255.0, got = decoded[i].a / 255.0;
            foreach (var (from, to) in new[] { (image.Bgra[(i * 4) + 2], decoded[i].r), (image.Bgra[(i * 4) + 1], decoded[i].g), (image.Bgra[i * 4], decoded[i].b) })
            {
                var overBlack = (from * wanted) - (to * got);
                var overWhite = overBlack - (255 * (wanted - got));
                errors[(i / image.Width / 4 * (image.Width / 4)) + (i % image.Width / 4)] += ((overBlack * overBlack) + (overWhite * overWhite)) / 96;
            }
        }

        return [.. errors.Select(Math.Sqrt)];
    }

    [Fact]
    public void Build_RejectsASourceOfTheWrongSize()
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            TexFile.Build(new PsdImage(Width, Height, StraightBgra()), VanillaHeader(32, 8), "ui/x.tex"));

        Assert.Contains("16x8", error.Message);
        Assert.Contains("32x8", error.Message);
    }

    [Fact]
    public void Build_RejectsAMipmappedGameTexture() =>
        Assert.Throws<InvalidDataException>(() =>
            TexFile.Build(new PsdImage(Width, Height, StraightBgra()), VanillaHeader(Width, Height, mips: 3), "ui/x.tex"));

    [Fact]
    public void Halve_AveragesByAlphaSoTransparencyDoesNotDarkenEdges()
    {
        // 2x2 block: one opaque gold pixel, three fully transparent (colour 0).
        var bgra = new byte[2 * 2 * 4];
        (bgra[0], bgra[1], bgra[2], bgra[3]) = (30, 170, 220, 255);

        var half = new PsdImage(2, 2, bgra).Halve();

        Assert.Equal((1, 1), (half.Width, half.Height));
        Assert.Equal(new byte[] { 30, 170, 220, 64 }, half.Bgra);
    }

    [Fact]
    public void Halve_KeepsAFlatAreaUnchanged()
    {
        var half = new PsdImage(Width, Height, StraightBgra()).Halve();

        Assert.Equal(new byte[] { 30, 170, 220, 255 }, half.Bgra[..4]);
        Assert.Equal(0, half.Bgra[^1]);
    }

    [Fact]
    public void Halve_RejectsOddSizes() =>
        Assert.Throws<InvalidDataException>(() => new PsdImage(3, 2, new byte[3 * 2 * 4]).Halve());

    [Fact]
    public void PadTo_CentresThePictureOnATransparentCanvas()
    {
        var pixel = new byte[] { 30, 170, 220, 255 };

        var padded = new PsdImage(1, 1, pixel).PadTo(3, 3);

        Assert.Equal((3, 3), (padded.Width, padded.Height));
        Assert.Equal(pixel, padded.Bgra[16..20]);
        Assert.Equal(pixel.Sum(b => b), padded.Bgra.Sum(b => b));
    }

    [Theory]
    [InlineData(16, 8)]     // same size
    [InlineData(20, 8)]     // more than the rounding to whole 4x4 blocks
    [InlineData(14, 8)]     // smaller
    public void PadTo_LeavesAnyOtherSizeForBuildToReport(int width, int height)
    {
        var image = new PsdImage(Width, Height, StraightBgra());

        Assert.Same(image, image.PadTo(width, height));
    }

    [Theory]
    [InlineData("ui/icon/124000/en/124308_hr1.tex", "ui/icon/124000/en/124308.tex")]
    [InlineData("ui/icon/124000/en/124308.tex", null)]
    [InlineData("ui/uld/moviesubtitle_opening_125002_en_hr1.tex", "ui/uld/moviesubtitle_opening_125002_en.tex")]
    public void LowResTwin_DropsTheHighResSuffix(string gameFile, string? expected) =>
        Assert.Equal(expected, GamePath.LowResTwin(gameFile));

    [Fact]
    public void Compress_RoundTrips()
    {
        var tex = TexFile.Build(new PsdImage(Width, Height, StraightBgra()), VanillaHeader(Width, Height), "test.tex");

        using var decompressor = new Decompressor();
        Assert.Equal(tex, decompressor.Unwrap(TextureCodec.Compress(tex, null)).ToArray());
    }

    /// <summary>A sources tree with one _hr1 .psd, an output dir, and a fake game holding both sizes.</summary>
    private sealed class ExportFixture : IDisposable
    {
        public const string Hr = "ui/icon/124000/en/124308_hr1.tex";
        public const string Lo = "ui/icon/124000/en/124308.tex";
        private readonly string root = Directory.CreateTempSubdirectory("texture-export-").FullName;
        public Dictionary<string, byte[]> Game { get; } = new()
        {
            [Hr] = VanillaHeader(Width, Height),
            [Lo] = VanillaHeader(Width / 2, Height / 2),
        };

        public string Sources => Path.Combine(root, "psd");
        public string Out => Path.Combine(root, "out");
        public string HrPsd => Path.Combine(Sources, "ui/icon/124000/en/124308_hr1.psd");
        public List<string> Log { get; } = [];

        public ExportFixture()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HrPsd)!);
            File.WriteAllBytes(HrPsd, SyntheticPsd(StraightBgra(), packBits: true));
        }

        public ExportSummary Run() => TextureExporter.Run(Sources, Out, path => Game.GetValueOrDefault(path), Log.Add);
        public TextureManifest Manifest() => TextureManifest.Parse(File.ReadAllText(Path.Combine(Out, "manifest.json")));
        public string Published(string gamePath) => Path.Combine(Out, "tex", gamePath + ".zst");
        public void Dispose() => Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void Export_PublishesTheSourceItsTwinAndAManifest()
    {
        using var fixture = new ExportFixture();

        var summary = fixture.Run();

        Assert.Equal(new ExportSummary(Exported: 2, Unchanged: 0, Removed: 0, Failed: 0), summary);
        var manifest = fixture.Manifest();
        Assert.Equal([ExportFixture.Lo, ExportFixture.Hr], manifest.Textures.Select(t => t.Path));
        foreach (var entry in manifest.Textures)
        {
            var published = File.ReadAllBytes(fixture.Published(entry.Path));
            Assert.Equal(published.Length, entry.Size);
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(published)), entry.Sha256);
            Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fixture.Game[entry.Path])), entry.VanillaSha256);
        }
    }

    [Fact]
    public void Export_SecondRunWritesNothing()
    {
        using var fixture = new ExportFixture();
        fixture.Run();
        var stamps = Directory.EnumerateFiles(fixture.Out, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.GetLastWriteTimeUtc);

        var summary = fixture.Run();

        Assert.Equal(new ExportSummary(Exported: 0, Unchanged: 2, Removed: 0, Failed: 0), summary);
        Assert.Equal(stamps, Directory.EnumerateFiles(fixture.Out, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.GetLastWriteTimeUtc));
    }

    [Fact]
    public void Export_ReexportsWhenTheSourceOrTheGameTextureChanges()
    {
        using var fixture = new ExportFixture();
        fixture.Run();

        var edited = StraightBgra();
        edited[0] = 99;
        File.WriteAllBytes(fixture.HrPsd, SyntheticPsd(edited, packBits: true));
        Assert.Equal(2, fixture.Run().Exported);

        fixture.Game[ExportFixture.Lo][0] ^= 1;     // a game patch touched only the low-res texture
        Assert.Equal(new ExportSummary(Exported: 1, Unchanged: 1, Removed: 0, Failed: 0), fixture.Run());
    }

    [Fact]
    public void Export_PadsATwinTheGameRoundedUpToWholeBlocks()
    {
        using var fixture = new ExportFixture();
        fixture.Game[ExportFixture.Lo] = VanillaHeader(Width / 2, (Height / 2) + 2);     // like 1200x180 -> 600x92

        var summary = fixture.Run();

        Assert.Equal(new ExportSummary(Exported: 2, Unchanged: 0, Removed: 0, Failed: 0), summary);
        using var decompressor = new Decompressor();
        var twin = decompressor.Unwrap(File.ReadAllBytes(fixture.Published(ExportFixture.Lo))).ToArray();
        Assert.Equal((Width / 2, (Height / 2) + 2, 1), TexFile.ReadShape(twin));
    }

    [Fact]
    public void Export_AHandDrawnTwinReplacesTheHalvedOne()
    {
        using var fixture = new ExportFixture();
        var small = new PsdImage(Width, Height, StraightBgra()).Halve();
        File.WriteAllBytes(Path.ChangeExtension(fixture.HrPsd.Replace("_hr1", string.Empty), ".psd"), SmallPsd(small));

        fixture.Run();

        var entries = fixture.Manifest().Textures.ToDictionary(t => t.Path);
        Assert.NotEqual(entries[ExportFixture.Hr].SourceSha256, entries[ExportFixture.Lo].SourceSha256);
    }

    [Fact]
    public void Export_RemovesTexturesWhoseSourceIsGone()
    {
        using var fixture = new ExportFixture();
        fixture.Run();
        File.Delete(fixture.HrPsd);

        var summary = fixture.Run();

        Assert.Equal(new ExportSummary(Exported: 0, Unchanged: 0, Removed: 2, Failed: 0), summary);
        Assert.Empty(fixture.Manifest().Textures);
        Assert.False(File.Exists(fixture.Published(ExportFixture.Hr)));
    }

    [Fact]
    public void Export_AFailingSourceKeepsWhatWasPublished()
    {
        using var fixture = new ExportFixture();
        fixture.Run();
        File.WriteAllBytes(fixture.HrPsd, "not a psd"u8.ToArray());

        var summary = fixture.Run();

        Assert.Equal(new ExportSummary(Exported: 0, Unchanged: 0, Removed: 0, Failed: 1), summary);
        Assert.Equal(2, fixture.Manifest().Textures.Count);
        Assert.True(File.Exists(fixture.Published(ExportFixture.Hr)));
        Assert.Single(fixture.Log);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"schema": 2}""")]
    [InlineData("""{"schema": 2, "textures": null}""")]
    public void Manifest_WithoutAListOfTexturesIsRejected(string json) =>
        Assert.Throws<System.Text.Json.JsonException>(() => TextureManifest.Parse(json));

    [Fact]
    public void Manifest_UnknownSchemaIsNotSupported() =>
        Assert.False(TextureManifest.Parse("""{"schema": 99, "textures": []}""").IsSupported);

    [Fact]
    public void Manifest_TheSchemaBeforeDictionariesIsStillRead()
    {
        var manifest = TextureManifest.Parse("""{"schema": 1, "textures": [{"path": "ui/a.tex", "sha256": "x", "size": 1, "vanillaSha256": "v", "sourceSha256": "s"}]}""");

        Assert.True(manifest.IsSupported);
        Assert.Null(Assert.Single(manifest.Textures).Dictionary);
    }

    [Fact]
    public void Codec_ADictionaryRoundTripsAndIsNeededToReadBack()
    {
        var dictionary = Enumerable.Range(0, 4096).Select(i => (byte)(i * 31)).ToArray();
        var tex = dictionary[100..900];

        var packed = TextureCodec.Compress(tex, dictionary);

        Assert.Equal(tex, TextureCodec.Decompress(packed, dictionary));
        Assert.True(packed.Length < TextureCodec.Compress(tex, null).Length);       // it found the bytes in the dictionary
        Assert.ThrowsAny<ZstdException>(() => TextureCodec.Decompress(packed, null));
    }

    [Fact]
    public void Decompress_AFileThatExpandsPastTheCapIsRefused()
    {
        using var compressor = new Compressor(1);
        var bomb = compressor.Wrap(new byte[TextureCodec.MaxDecompressedBytes + 1]).ToArray();

        Assert.True(bomb.Length < 64 * 1024);
        Assert.ThrowsAny<ZstdException>(() => TextureCodec.Decompress(bomb, null));
    }

    [Fact]
    public void Export_AFileTheManifestNoLongerDescribesIsEncodedAgain()
    {
        using var fixture = new ExportFixture();
        Directory.CreateDirectory(fixture.Out);
        fixture.Run();
        var expected = TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(ExportFixture.Hr)), null);
        // What an interrupted repack leaves behind: the manifest says "no dictionary", the group now
        // has one, and the file on disk reads with neither.
        File.WriteAllText(Path.Combine(fixture.Out, "dictionaries.json"), """[{ "name": "duty-1", "prefixes": ["ui/icon/124000/"] }]""");
        File.WriteAllBytes(fixture.Published(ExportFixture.Hr), [1, 2, 3, 4]);
        // The dictionary is built from the low-resolution twin alone; the broken file is skipped there too.

        fixture.Run();

        var manifest = fixture.Manifest();
        var entry = manifest.Textures.Single(t => t.Path == ExportFixture.Hr);
        var dictionary = TextureCodec.Decompress(File.ReadAllBytes(Path.Combine(fixture.Out, "dict", "duty-1.zst")), null);
        Assert.Equal(expected, TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(ExportFixture.Hr)), entry.Dictionary is null ? null : dictionary));
    }

    [Fact]
    public void Export_ADictionaryIsBuiltFromWhatIsPublishedAndNeverRebuilt()
    {
        using var fixture = new ExportFixture();
        Directory.CreateDirectory(fixture.Out);
        File.WriteAllText(Path.Combine(fixture.Out, "dictionaries.json"), """[{ "name": "duty-1", "prefixes": ["ui/icon/124000/"] }]""");
        var dictionaryFile = Path.Combine(fixture.Out, "dict", "duty-1.zst");

        // Nothing is published yet, so there is nothing to build the dictionary from.
        fixture.Run();
        Assert.All(fixture.Manifest().Textures, t => Assert.Null(t.Dictionary));
        Assert.False(File.Exists(dictionaryFile));
        var plain = fixture.Manifest().Textures.ToDictionary(t => t.Path, t => TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(t.Path)), null));

        // The second run builds it and repacks both textures against it, without encoding them again.
        Assert.Equal(new ExportSummary(Exported: 2, Unchanged: 0, Removed: 0, Failed: 0), fixture.Run());
        var manifest = fixture.Manifest();
        var listed = Assert.Single(manifest.Dictionaries!);
        Assert.Equal("duty-1", listed.Name);
        var published = File.ReadAllBytes(dictionaryFile);
        Assert.Equal((long)published.Length, listed.Size);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(published)), listed.Sha256);
        var dictionary = TextureCodec.Decompress(published, null);
        var blocks = MemoryMarshal.Cast<byte, UInt128>(dictionary).ToArray();
        Assert.Distinct(blocks);     // readers keep it in memory: nothing goes in twice
        foreach (var entry in manifest.Textures)
        {
            Assert.Equal("duty-1", entry.Dictionary);
            Assert.Equal(plain[entry.Path], TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(entry.Path)), dictionary));
        }

        // From then on it is frozen.
        Assert.Equal(new ExportSummary(Exported: 0, Unchanged: 2, Removed: 0, Failed: 0), fixture.Run());
        Assert.Equal(published, File.ReadAllBytes(dictionaryFile));
    }

    // "New style, new name": the published files still name the old dictionary, which is gone.
    [Fact]
    public void Export_ARenamedDictionaryIsRebuiltUnderItsNewName()
    {
        using var fixture = new ExportFixture();
        Directory.CreateDirectory(fixture.Out);
        var config = Path.Combine(fixture.Out, "dictionaries.json");
        File.WriteAllText(config, """[{ "name": "duty-1", "prefixes": ["ui/icon/124000/"] }]""");
        fixture.Run();
        var plain = fixture.Manifest().Textures.ToDictionary(t => t.Path, t => TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(t.Path)), null));
        fixture.Run();
        Assert.All(fixture.Manifest().Textures, t => Assert.Equal("duty-1", t.Dictionary));

        File.WriteAllText(config, """[{ "name": "duty-2", "prefixes": ["ui/icon/124000/"] }]""");
        File.Delete(Path.Combine(fixture.Out, "dict", "duty-1.zst"));
        fixture.Run();
        fixture.Run();

        var manifest = fixture.Manifest();
        Assert.Equal("duty-2", Assert.Single(manifest.Dictionaries!).Name);
        var dictionary = TextureCodec.Decompress(File.ReadAllBytes(Path.Combine(fixture.Out, "dict", "duty-2.zst")), null);
        Assert.All(manifest.Textures, t =>
        {
            Assert.Equal("duty-2", t.Dictionary);
            Assert.Equal(plain[t.Path], TextureCodec.Decompress(File.ReadAllBytes(fixture.Published(t.Path)), dictionary));
        });
    }

    private static byte[] SmallPsd(PsdImage image)
    {
        // Same writer as SyntheticPsd, for an image of another size.
        var psd = SyntheticPsd(StraightBgra(), packBits: false)[..(26 + 12 + 2)];
        BinaryPrimitives.WriteUInt32BigEndian(psd.AsSpan(14), (uint)image.Height);
        BinaryPrimitives.WriteUInt32BigEndian(psd.AsSpan(18), (uint)image.Width);
        var pixels = image.Width * image.Height;
        var planes = new byte[4 * pixels];
        for (var i = 0; i < pixels; i++)
        {
            int a = image.Bgra[(i * 4) + 3];
            for (var c = 0; c < 3; c++)
            {
                planes[(c * pixels) + i] = (byte)(((image.Bgra[(i * 4) + (2 - c)] * a) + (255 * (255 - a))) / 255);
            }

            planes[(3 * pixels) + i] = (byte)a;
        }

        return [.. psd, .. planes];
    }
}
