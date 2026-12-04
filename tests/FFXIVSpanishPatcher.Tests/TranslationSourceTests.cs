using System.Text;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.Translation;
using Xunit;
using ZstdSharp;

namespace FFXIVSpanishPatcher.Tests;

public sealed class TranslationSourceTests : IDisposable
{
    private readonly string _temp;

    public TranslationSourceTests()
    {
        _temp = Path.Combine(Path.GetTempPath(), "ffxivsp-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    [Fact]
    public void ListTranslationSource_ReturnsTheSameEntries()
    {
        var entries = new List<TranslationEntry> { new() { Source = "only" } };

        var loaded = new ListTranslationSource(entries).Load();

        Assert.Single(loaded);
        Assert.Same(entries[0], loaded[0]);
    }

    /// <summary>The blob as XivSpanish.BlobBuilder writes it: a Zstandard-compressed TranslationBlob.</summary>
    private static byte[] Blob(params TranslationEntry[] entries)
    {
        using var payload = new MemoryStream();
        TranslationBlob.Write(payload, entries);
        using var compressor = new Compressor();
        return compressor.Wrap(payload.ToArray()).ToArray();
    }

    [Fact]
    public void EmbeddedTranslationSource_LoadsTheBlob_WithEachRowsSourceFingerprint()
    {
        var blob = Blob(
            new TranslationEntry { Source = "A", Target = "a", Status = TranslationEntryStatus.Approved },
            new TranslationEntry { Source = "B", Target = "b", Status = TranslationEntryStatus.Approved });

        var loaded = new EmbeddedTranslationSource(() => new MemoryStream(blob)).Load();

        Assert.Equal(2, loaded.Count);
        Assert.Equal("a", loaded[0].Target);
        Assert.Equal("b", loaded[1].Target);
        Assert.Equal(SourceFingerprint.Of("A"), loaded[0].Fingerprint);
        Assert.Equal(SourceFingerprint.Of("B"), loaded[1].Fingerprint);
    }

    [Fact]
    public void Blob_CarriesTheFingerprintOfTheSource_NeverItsText()
    {
        // A raw corpus line, as the blob builder reads it from upstream.
        var entry = JsonlSerialization.Deserialize(
            """{"source":"Healing Magic Potency","target":"Potencia de magia curativa","status":"approved","sourceKey":{"sheet":"Addon","rowId":262,"field":"Text"}}""")!;
        using var payload = new MemoryStream();

        TranslationBlob.Write(payload, [entry]);

        Assert.Equal(SourceFingerprint.Of("Healing Magic Potency"), entry.Fingerprint);
        var written = Encoding.Latin1.GetString(payload.ToArray());
        Assert.Contains("Potencia de magia curativa", written);
        Assert.DoesNotContain("Healing", written);
        Assert.DoesNotContain("\"source\"", written);
    }

    [Fact]
    public void EmbeddedTranslationSource_ABlobInAnotherFormat_IsReportedAsInvalidData()
    {
        // The format before fingerprints: Zstandard of bare JSON lines.
        using var compressor = new Compressor();
        var blob = compressor.Wrap("""{"source":"A","target":"a","status":"approved"}"""u8.ToArray()).ToArray();

        Assert.Throws<InvalidDataException>(() => new EmbeddedTranslationSource(() => new MemoryStream(blob)).Load());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void EmbeddedTranslationSource_RowsThatDoNotMatchTheFingerprints_AreInvalidData(int extraRows)
    {
        // One row off and every later translation would sit under its neighbour's fingerprint.
        TranslationEntry[] entries =
        [
            new() { Source = "A", Target = "a", Status = TranslationEntryStatus.Approved },
            new() { Source = "B", Target = "b", Status = TranslationEntryStatus.Approved },
        ];
        using var payload = new MemoryStream();
        TranslationBlob.Write(payload, entries);
        var bytes = payload.ToArray();
        var lastLine = Array.LastIndexOf(bytes, (byte)'\n', bytes.Length - 2) + 1;
        byte[] damaged = extraRows < 0 ? bytes[..lastLine] : [.. bytes, .. bytes[lastLine..]];
        using var compressor = new Compressor();
        var blob = compressor.Wrap(damaged).ToArray();

        Assert.Throws<InvalidDataException>(() => new EmbeddedTranslationSource(() => new MemoryStream(blob)).Load());
    }

    [Fact]
    public void EmbeddedTranslationSource_AnImpossibleRowCount_IsInvalidDataBeforeAnythingIsReserved()
    {
        using var compressor = new Compressor();
        // 100 million rows: a count the format allows but no corpus reaches.
        var blob = compressor.Wrap([.. "XSB2"u8, 0x00, 0xE1, 0xF5, 0x05]).ToArray();

        Assert.Throws<InvalidDataException>(() => new EmbeddedTranslationSource(() => new MemoryStream(blob)).Load());
    }

    [Fact]
    public void EmbeddedTranslationSource_SharesRepeatedKeyStrings()
    {
        static TranslationEntry Row(uint rowId) => new()
        {
            Source = $"Source {rowId}",
            Target = $"Destino {rowId}",
            Status = TranslationEntryStatus.Approved,
            SourceKey = new TranslationSourceKey { Sheet = "Addon", RowId = rowId, Field = "Text", ExdPath = "exd/addon_0_en.exd" },
        };

        var blob = Blob(Row(1), Row(2));
        var loaded = new EmbeddedTranslationSource(() => new MemoryStream(blob)).Load();

        Assert.Equal(2, loaded.Count);
        Assert.Same(loaded[0].Status, loaded[1].Status);
        Assert.Same(loaded[0].SourceKey!.Sheet, loaded[1].SourceKey!.Sheet);
        Assert.Same(loaded[0].SourceKey!.Field, loaded[1].SourceKey!.Field);
        Assert.Same(loaded[0].SourceKey!.ExdPath, loaded[1].SourceKey!.ExdPath);
        Assert.Equal("Destino 2", loaded[1].Target);
    }

    [Fact]
    public void EmbeddedTranslationSource_FromFileLoadsTheBlob()
    {
        var path = Path.Combine(_temp, "translations.dat");
        File.WriteAllBytes(path, Blob(new TranslationEntry
        {
            Source = "External",
            Target = "Lateral",
            Status = TranslationEntryStatus.Approved,
        }));

        var loaded = EmbeddedTranslationSource.FromFile(path).Load();

        var entry = Assert.Single(loaded);
        Assert.Equal("Lateral", entry.Target);
    }

    [Fact]
    public void EmbeddedTranslationSource_UnreadableBlob_ThrowsTheReadFailureItself()
    {
        // The pipeline reports a damaged blob by catching IOException; the parallel parse must not
        // hand it an AggregateException instead.
        var source = new EmbeddedTranslationSource(() => new UnreadableStream());

        var failure = Assert.Throws<IOException>(() => source.Load());

        Assert.Equal("disk gone", failure.Message);
    }

    private sealed class UnreadableStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("disk gone");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
