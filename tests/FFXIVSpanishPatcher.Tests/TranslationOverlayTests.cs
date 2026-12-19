using XivSpanish.BlobBuilder;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class TranslationOverlayTests : IDisposable
{
    private readonly string _temp;

    public TranslationOverlayTests()
    {
        _temp = Path.Combine(Path.GetTempPath(), "ffxivsp-overlay-" + Guid.NewGuid().ToString("N"));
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
    public void Apply_ReplacesTheRowWithTheSameKeyInPlace()
    {
        var corpus = new[] { Row("Addon", 1, "Text", "Uno"), Row("Item", 7, "Name", "item level"), Row("Addon", 2, "Text", "Dos") };
        var overlay = new[] { Row("Item", 7, "Name", "nivel de objeto") };

        var (entries, report) = TranslationOverlay.Apply(corpus, overlay);

        Assert.Equal(["Uno", "nivel de objeto", "Dos"], entries.Select(entry => entry.Target));
        Assert.Equal((0, 1, 0), (report.Added, report.Replaced, report.Unchanged));
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void Apply_AddsRowsTheCorpusLacksAtTheEnd()
    {
        var corpus = new[] { Row("Addon", 464, "Text", "Nv.") };
        var overlay = new[] { Row("Addon", 1968, "Text", "Nv.") };

        var (entries, report) = TranslationOverlay.Apply(corpus, overlay);

        Assert.Equal([464u, 1968u], entries.Select(entry => entry.SourceKey!.RowId!.Value));
        Assert.Equal(1, report.Added);
    }

    [Fact]
    public void Apply_IsIdempotent()
    {
        var corpus = new[] { Row("Item", 7, "Name", "item level") };
        var overlay = new[] { Row("Item", 7, "Name", "nivel de objeto"), Row("Addon", 1968, "Text", "Nv.") };

        var (once, _) = TranslationOverlay.Apply(corpus, overlay);
        var (twice, report) = TranslationOverlay.Apply(once, overlay);

        Assert.Equal(once.Select(Describe), twice.Select(Describe));
        Assert.Equal((0, 0, 2), (report.Added, report.Replaced, report.Unchanged));
    }

    [Fact]
    public void Apply_MatchesTheSheetIgnoringCaseButNotTheField()
    {
        var corpus = new[] { Row("ITEM", 7, "Name", "viejo"), Row("Item", 7, "Singular", "otro") };
        var overlay = new[] { Row("Item", 7, "Name", "nuevo") };

        var (entries, report) = TranslationOverlay.Apply(corpus, overlay);

        Assert.Equal(["nuevo", "otro"], entries.Select(entry => entry.Target));
        Assert.Equal(1, report.Replaced);
    }

    [Fact]
    public void Apply_CollapsesDuplicateCorpusRowsOntoTheOverlayRow()
    {
        var corpus = new[] { Row("Item", 7, "Name", "a"), Row("Item", 7, "Name", string.Empty) };
        var overlay = new[] { Row("Item", 7, "Name", "b") };

        var (entries, _) = TranslationOverlay.Apply(corpus, overlay);

        Assert.Equal(["b"], entries.Select(entry => entry.Target));
    }

    // The game text the corpus translated is not the one the overlay was written for: the overlay
    // still wins, but the person running it is told.
    [Fact]
    public void Apply_WarnsWhenTheCorpusTranslatesAnotherSource()
    {
        var corpus = new[] { Row("Item", 7, "Name", "a", fingerprint: 0x1) };
        var overlay = new[] { Row("Item", 7, "Name", "b", fingerprint: 0x2) };

        var (entries, report) = TranslationOverlay.Apply(corpus, overlay);

        Assert.Equal(0x2ul, Assert.Single(entries).Fingerprint);
        Assert.Contains("Item#7.Name", Assert.Single(report.Warnings));
    }

    [Fact]
    public void ParseLine_ReadsTheFingerprintAndNeverNeedsTheEnglishText()
    {
        var entry = TranslationOverlay.ParseLine(
            """{"sourceKey":{"sheet":"Addon","rowId":1968,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E5F","target":"Nv.","status":"approved","note":"como Addon#464"}""",
            "test:1");

        Assert.Equal(0x0A1B2C3D4E5Ful, entry.Fingerprint);
        Assert.Equal(("Addon", 1968u, "Text"), (entry.SourceKey!.Sheet, entry.SourceKey.RowId!.Value, entry.SourceKey.Field));
        Assert.Equal("Nv.", entry.Target);
    }

    [Theory]
    [InlineData("""{"sourceKey":{"sheet":"Addon","rowId":1,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E5F","target":"x","status":"draft"}""", "approved")]
    [InlineData("""{"sourceKey":{"sheet":"Addon","rowId":1,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E","target":"x","status":"approved"}""", "hexadecimales")]
    [InlineData("""{"sourceKey":{"sheet":"Addon","rowId":1},"sourceFingerprint":"0A1B2C3D4E5F","target":"x","status":"approved"}""", "sourceKey")]
    [InlineData("""{"sourceKey":{"sheet":"Addon","rowId":1,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E5F","target":"   ","status":"approved"}""", "visible")]
    [InlineData("""{"sourceKey":{"sheet":"Addon","rowId":1,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E5F","target":"a\u0002b","status":"approved"}""", "control")]
    [InlineData("""{"sourceKey":""", "JSON")]
    public void ParseLine_RejectsRowsThePatcherWouldNotShip(string json, string reason)
    {
        var error = Assert.Throws<InvalidDataException>(() => TranslationOverlay.ParseLine(json, "capa.jsonl:3"));

        Assert.StartsWith("capa.jsonl:3", error.Message);
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void ReadDirectory_RejectsTheSameKeyTwice()
    {
        const string Line = """{"sourceKey":{"sheet":"Addon","rowId":1,"field":"Text"},"sourceFingerprint":"0A1B2C3D4E5F","target":"x","status":"approved"}""";
        File.WriteAllLines(Path.Combine(_temp, "a.jsonl"), [Line]);
        File.WriteAllLines(Path.Combine(_temp, "b.jsonl"), [string.Empty, Line]);

        var error = Assert.Throws<InvalidDataException>(() => TranslationOverlay.ReadDirectory(_temp));

        Assert.Contains("b.jsonl:2", error.Message);
        Assert.Contains("a.jsonl:1", error.Message);
    }

    [Fact]
    public void BlobFile_RoundTripsWhatTheOverlayProduced()
    {
        var corpus = new[] { Row("Item", 7, "Name", "item level", fingerprint: 0xABCDEF012345) };
        var (entries, _) = TranslationOverlay.Apply(corpus, [Row("Item", 7, "Name", "nivel de objeto", fingerprint: 0xABCDEF012345)]);
        var path = Path.Combine(_temp, "translations.dat");

        TranslationBlobFile.Write(path, entries);
        var read = TranslationBlobFile.Read(path);

        var row = Assert.Single(read);
        Assert.Equal((0xABCDEF012345ul, "nivel de objeto", "approved"), (row.Fingerprint, row.Target, row.Status));
        Assert.False(File.Exists(path + ".tmp"));
    }

    private static TranslationEntry Row(string sheet, uint row, string field, string target, ulong fingerprint = 0x123456789ABC)
        => new()
        {
            SourceKey = new TranslationSourceKey { Sheet = sheet, RowId = row, Field = field },
            Fingerprint = fingerprint,
            Target = target,
            Status = "approved",
        };

    private static string Describe(TranslationEntry entry)
        => $"{entry.SourceKey!.Sheet}#{entry.SourceKey.RowId}.{entry.SourceKey.Field}={entry.Target}@{entry.Fingerprint:X12}";
}
