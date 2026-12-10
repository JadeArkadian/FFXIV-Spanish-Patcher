using System.IO.Compression;
using System.Text;
using System.Text.Json;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

/// <summary>
/// End-to-end pipeline test against a synthetic EXD: patches real binary EXD bytes, broadcasts a
/// translation to a duplicate row, fills an empty-offset column, packages a <c>.pmp</c> and verifies
/// its structure — all without a game install or any versioned <c>.exd</c>.
/// </summary>
public sealed class PatchPipelineTests : IDisposable
{
    private const string ExdPath = "exd/addon_0_en.exd";
    private const string ItemExdPath = "exd/item_9500_en.exd";
    private readonly string _temp;

    public PatchPipelineTests()
    {
        _temp = Path.Combine(Path.GetTempPath(), "ffxivsp-pipeline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
        {
            Directory.Delete(_temp, recursive: true);
        }
    }

    private static FakeExdSource BuildSource()
    {
        var exd = SyntheticExd.BuildExd(
        [
            (1u, "Independent Arms Mender"),     // plain content replacement
            (2u, string.Empty),                  // empty column -> write-at-offset
            (262u, "Healing Magic Potency"),     // listed in the manifest
            (3256u, "Healing Magic Potency"),    // duplicate, reached only by broadcast
        ]);

        return new FakeExdSource()
            .AddPage(ExdPath, exd)
            .AddLayout("Addon", new ExdLayout(4, [0], 1));
    }

    private static FakeExdSource BuildItemSource()
    {
        var exd = SyntheticExd.BuildExd(
        [
            (9553u, ["Shiva's Diamond Bow", "Shiva's Diamond Bows", "Shiva's Diamond Bow"]),
        ], fixedSize: 12);

        return new FakeExdSource()
            .AddPage(ItemExdPath, exd)
            .AddLayout("Item", new ExdLayout(12, [0, 4, 8], 1))
            .AddFieldNames("Item", "Singular", "Plural", "Name");
    }

    private static TranslationEntry Approved(uint rowId, string source, string target)
        => Approved("Addon", rowId, string.Empty, ExdPath, source, target);

    private static TranslationEntry Approved(
        string sheet,
        uint rowId,
        string field,
        string exdPath,
        string source,
        string target)
        => new()
        {
            Source = source,
            Target = target,
            Status = TranslationEntryStatus.Approved,
            SourceKey = new TranslationSourceKey { Sheet = sheet, RowId = rowId, Field = field, ExdPath = exdPath },
        };

    private static IReadOnlyList<TranslationEntry> ApprovedManifest() =>
    [
        Approved(1u, "Independent Arms Mender", "Armero independiente"),
        Approved(2u, string.Empty, "Texto generado"),
        Approved(262u, "Healing Magic Potency", "Potencia de magia curativa"),
    ];

    private PatchRequest Request(
        IReadOnlyCollection<string>? categories = null,
        bool debugLogging = false,
        PatchCompatibilityMode compatibilityMode = PatchCompatibilityMode.Strict) => new()
        {
            OutputPath = Path.Combine(_temp, "out.pmp"),
            StagingPath = Path.Combine(_temp, "staging"),
            Categories = categories,
            DebugLogging = debugLogging,
            CompatibilityMode = compatibilityMode,
        };

    [Fact]
    public void Run_PatchesSyntheticExd_AndProducesValidPmp()
    {
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request(),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        Assert.Equal(1, result.Pages);
        Assert.Equal(0, result.Missed);
        // row 1 (content) + row 2 (empty-offset write) + row 262 (content) + row 3256 (broadcast) = 4
        Assert.Equal(4, result.Applied);
        Assert.True(File.Exists(result.OutputPath));
        Assert.Equal(3, result.Statistics.CategoryStatistics["interfaz"].CandidateEntries);
        Assert.Equal(4, result.Statistics.CategoryStatistics["interfaz"].AppliedWrites);
        Assert.Equal(1, result.Statistics.CategoryStatistics["interfaz"].PatchedPages);

        // The package is a valid categorized Penumbra v4 mod: one Multi group plus payload.
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var names = archive.Entries.Select(e => e.FullName).ToHashSet();
        Assert.Contains("meta.json", names);
        Assert.Contains(TranslationModIdentity.MarkerFileName, names);
        Assert.DoesNotContain("default_mod.json", names);
        Assert.DoesNotContain(names, name => name.StartsWith("group_", StringComparison.Ordinal));
        Assert.Contains("files/categories/09-interfaz/exd/addon_0_en.exd", names);

        using var metadata = JsonDocument.Parse(ReadEntryBytes(archive, "meta.json"));
        Assert.Equal(4, metadata.RootElement.GetProperty("FileVersion").GetInt32());
        Assert.Contains(
            metadata.RootElement.GetProperty("ModTags").EnumerateArray().Select(tag => tag.GetString()),
            tag => tag == "ffxiv-spanish-managed");
        var groups = metadata.RootElement.GetProperty("Groups");
        var group = Assert.Single(groups.EnumerateArray());
        Assert.Equal("Categorías de traducción", group.GetProperty("Name").GetString());
        Assert.Equal("Multi", group.GetProperty("Type").GetString());
        Assert.Equal(10, group.GetProperty("Options").GetArrayLength());
        Assert.Equal((1 << 10) - 1, group.GetProperty("DefaultSettings").GetInt32());

        // The patched EXD carries the Spanish targets and no longer the English source.
        var patched = ReadEntryText(archive, "files/categories/09-interfaz/exd/addon_0_en.exd");
        Assert.Contains("Armero independiente", patched);
        Assert.Contains("Texto generado", patched);
        Assert.Contains("Potencia de magia curativa", patched);
        Assert.DoesNotContain("Independent Arms Mender", patched);

        // Verification is mandatory and reports success before the output is promoted.
        Assert.Contains(events, e => e.Component == PipelineComponent.Verifier && e.Level == PipelineLevel.Ok);
        Assert.DoesNotContain(events, e => e.Level == PipelineLevel.Debug);
    }

    [Fact]
    public void Run_CreatesAMissingOutputFolder()
    {
        var output = Path.Combine(_temp, "Documentos", "Output", "out.pmp");
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(
            Request() with { OutputPath = output },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void Run_ReportsAnOutputFolderItCannotCreateAsAFailedRun()
    {
        // A file where the folder should be: no platform can create a directory beneath it.
        var blocker = Path.Combine(_temp, "blocker");
        File.WriteAllText(blocker, string.Empty);
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request() with { OutputPath = Path.Combine(blocker, "Output", "out.pmp") },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(PatchOutcome.OutputError, result.Outcome);
        Assert.Contains(events, e => e.Component == PipelineComponent.Packager && e.Level == PipelineLevel.Error);
    }

    [Fact]
    public void Run_WithTreeOutput_PromotesVerifiedTreeWithoutCreatingPmp()
    {
        var treeOutput = Path.Combine(_temp, "candidate-tree");
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(
            Request() with { TreeOutputPath = treeOutput },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(treeOutput, result.OutputPath);
        Assert.True(File.Exists(Path.Combine(treeOutput, "meta.json")));
        Assert.True(TranslationModIdentity.HasValidMarker(treeOutput));
        Assert.False(File.Exists(Path.Combine(_temp, "out.pmp")));
        Assert.Empty(new ModTreeVerifier().Verify(treeOutput));
    }

    [Fact]
    public void Run_PlayerGenderMacro_PackagesCompiledConditional()
    {
        const string sheet = "quest/045/ChrHdb811_04542";
        const string exdPath = "exd/quest/045/chrhdb811_04542_0_en.exd";
        const string source = "Could it be!? The Warrior of Darkness!";
        const string target = "¡<Gender>Guerrera de la Oscuridad<GenderElse>Guerrero de la Oscuridad<GenderEnd>!";
        var baseSource = new FakeExdSource()
            .AddPage(exdPath, SyntheticExd.BuildExd([(121u, source)]))
            .AddLayout(sheet, new ExdLayout(4, [0], 1))
            .AddFieldNames(sheet, "Column1");
        var entries = new[] { Approved(sheet, 121u, "Column1", exdPath, source, target) };
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(baseSource));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        Assert.Equal(1, result.Applied);
        Assert.Equal(0, result.Skipped);

        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ReadExdEntryBytes(archive, exdPath);
        var patchedRaw = ExdRowReader.ReadRawStrings(patched, 4, [0])
            .Single(row => row.RowId == 121u)
            .Raw;
        Assert.Equal(
            "¡<If><Raw>\u0005<Run>Guerrera de la Oscuridad<RunEnd><Run#2>Guerrero de la Oscuridad<RunEnd#2><MacroEnd>!",
            SeStringTreeTokenizer.TokenizeRawText(patchedRaw));
    }

    [Fact]
    public void Run_WithDebugLogging_EmitsBroadcastDiagnostics()
    {
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request(debugLogging: true),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Contains(events, e =>
            e.Level == PipelineLevel.Debug
            && e.Message.Contains("broadcast", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("duplicados", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Run_ManyCleanPages_ReportsEveryPatchedPage()
    {
        var entries = new List<TranslationEntry>();
        var source = new FakeExdSource();
        for (var index = 0; index < 120; index++)
        {
            var sheet = $"BulkSheet{index}";
            var path = $"exd/bulksheet_{index}_0_en.exd";
            var english = $"Source {index}";
            entries.Add(Approved(sheet, 1u, string.Empty, path, english, $"Destino {index}"));
            source
                .AddPage(path, SyntheticExd.BuildExd([(1u, english)]))
                .AddLayout(sheet, new ExdLayout(4, [0], 1));
        }

        var events = new List<PipelineEvent>();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(source));

        var result = pipeline.Run(
            Request(),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(120, result.Statistics.PatchedPages);
        Assert.Equal(120, events.Count(item =>
            item.Level == PipelineLevel.Ok
            && item.Message.StartsWith("BulkSheet", StringComparison.Ordinal)));
    }

    [Fact]
    public void Run_PatchingOnManyThreads_MatchesTheSingleThreadedRunExactly()
    {
        (IReadOnlyList<string> Events, Dictionary<string, string> Files) Build(int threads)
        {
            var entries = new List<TranslationEntry>();
            var source = new FakeExdSource();
            for (var index = 0; index < 200; index++)
            {
                var sheet = $"BulkSheet{index}";
                var path = $"exd/bulksheet_{index}_0_en.exd";
                var english = $"Source {index}";
                entries.Add(Approved(sheet, 1u, string.Empty, path, english, $"Destino {index}"));
                if (index % 7 == 0)
                {
                    // Listed in the manifest, absent from the game: a skipped sheet between patched ones.
                    continue;
                }

                // Row 2 duplicates row 1 and is reached only by broadcast; row 3 misses on purpose.
                source
                    .AddPage(path, SyntheticExd.BuildExd([(1u, english), (2u, english), (3u, "Other")]))
                    .AddLayout(sheet, new ExdLayout(4, [0], 1));
                if (index % 5 == 0)
                {
                    entries.Add(Approved(sheet, 3u, string.Empty, path, "Not there", "No está"));
                }
            }

            var events = new List<string>();
            var tree = Path.Combine(_temp, $"tree-{threads}");
            var result = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source)).Run(
                Request() with { TreeOutputPath = tree, MaxDegreeOfParallelism = threads, DebugLogging = true },
                new SyncProgress<PipelineEvent>(item => events.Add($"{item.Component}|{item.Level}|{item.Count}|{item.Message}")),
                TestContext.Current.CancellationToken);

            Assert.True(result.Success);
            var files = Directory.EnumerateFiles(tree, "*", SearchOption.AllDirectories).ToDictionary(
                file => Path.GetRelativePath(tree, file),
                file => Convert.ToHexString(File.ReadAllBytes(file)));
            return (events, files);
        }

        var sequential = Build(1);
        var parallel = Build(8);

        Assert.Equal(sequential.Events, parallel.Events);
        Assert.Equal(sequential.Files, parallel.Files);
        Assert.Contains(sequential.Events, item => item.Contains("broadcast", StringComparison.Ordinal));
        Assert.Contains(sequential.Events, item => item.Contains("omitida hoja", StringComparison.Ordinal));
        Assert.Contains(sequential.Events, item => item.Contains("miss(es)", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_ManyMissingPages_ReportsEveryOmissionAndCompleteStatistics()
    {
        var entries = ApprovedManifest().ToList();
        var source = BuildSource();
        for (var index = 0; index < 100; index++)
        {
            var sheet = $"RemovedSheet{index}";
            var path = $"exd/removedsheet_{index}_0_en.exd";
            entries.Add(Approved(sheet, 1u, string.Empty, path, "Removed", "Eliminado"));
            source.AddLayout(sheet, new ExdLayout(4, [0], 1));
        }

        var events = new List<PipelineEvent>();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(source));

        var result = pipeline.Run(
            Request(compatibilityMode: PatchCompatibilityMode.BestEffortVersionMismatch),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(100, result.Statistics.MissingPages);
        Assert.Equal(100, events.Count(item =>
            item.Message.StartsWith("omitida página", StringComparison.Ordinal)));
        Assert.Contains(events, item =>
            item.Message.Contains("100 página(s) ausente(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_WhenPageHasMiss_WarningIncludesMissedRowIds()
    {
        var entries = ApprovedManifest()
            .Append(Approved(1u, "Source not in row", "Fuente ausente"))
            .ToList();
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(BuildSource()));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request(),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Contains(events, e =>
            e.Level == PipelineLevel.Warning
            && e.Message.Contains("Addon", StringComparison.Ordinal)
            && e.Message.Contains("rowId(s): 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_WithSelectedCategoryThatHasNoEntries_PackagesFullModWithOnlyThatDefault()
    {
        // Addon maps to Interfaz, but a selection only changes Penumbra defaults.
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(
            Request(categories: ["items"]),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        Assert.NotNull(archive.GetEntry("files/categories/09-interfaz/exd/addon_0_en.exd"));
        using var metadata = JsonDocument.Parse(ReadEntryBytes(archive, "meta.json"));
        var group = metadata.RootElement.GetProperty("Groups")[0];
        Assert.Equal(1 << 3, group.GetProperty("DefaultSettings").GetInt32());
    }

    [Fact]
    public void Run_WithMatchingCategory_PackagesNormally()
    {
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(
            Request(categories: ["interfaz"]),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(4, result.Applied);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        using var metadata = JsonDocument.Parse(ReadEntryBytes(archive, "meta.json"));
        Assert.Equal(1 << 9, metadata.RootElement.GetProperty("Groups")[0].GetProperty("DefaultSettings").GetInt32());
    }

    [Fact]
    public void Run_CategorySelectionChangesOnlyDefaultSettings_NotPackagePayload()
    {
        const string itemPath = "exd/item_0_en.exd";
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExd([(1u, "Independent Arms Mender")]))
            .AddLayout("Addon", new ExdLayout(4, [0], 1))
            .AddPage(itemPath, SyntheticExd.BuildExd([(1u, "Potion")]))
            .AddLayout("Item", new ExdLayout(4, [0], 1));
        var entries = new[]
        {
            Approved(1u, "Independent Arms Mender", "Armero independiente"),
            Approved("Item", 1u, string.Empty, itemPath, "Potion", "Poción"),
        };
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));
        var all = pipeline.Run(
            Request() with { OutputPath = Path.Combine(_temp, "all.pmp") },
            cancellationToken: TestContext.Current.CancellationToken);
        var itemsOnly = pipeline.Run(
            Request(categories: ["items"]) with { OutputPath = Path.Combine(_temp, "items.pmp") },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(all.Success);
        Assert.True(itemsOnly.Success);
        using var allArchive = ZipFile.OpenRead(all.OutputPath!);
        using var itemsArchive = ZipFile.OpenRead(itemsOnly.OutputPath!);
        var allPayload = allArchive.Entries.Where(entry => entry.FullName.EndsWith(".exd", StringComparison.Ordinal)).Select(entry => entry.FullName).Order().ToArray();
        var itemsPayload = itemsArchive.Entries.Where(entry => entry.FullName.EndsWith(".exd", StringComparison.Ordinal)).Select(entry => entry.FullName).Order().ToArray();
        Assert.Equal(allPayload, itemsPayload);
        using var allMetadata = JsonDocument.Parse(ReadEntryBytes(allArchive, "meta.json"));
        using var itemsMetadata = JsonDocument.Parse(ReadEntryBytes(itemsArchive, "meta.json"));
        Assert.Equal((1 << 10) - 1, allMetadata.RootElement.GetProperty("Groups")[0].GetProperty("DefaultSettings").GetInt32());
        Assert.Equal(1 << 3, itemsMetadata.RootElement.GetProperty("Groups")[0].GetProperty("DefaultSettings").GetInt32());
    }

    [Fact]
    public void Run_AddsItemNameAliasFromSingular_WhenVanillaTextMatches()
    {
        var entries = new[]
        {
            Approved("Item", 9553u, "Singular", ItemExdPath, "Shiva's Diamond Bow", "Arco de diamante de Shiva"),
        };
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(BuildItemSource()));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        Assert.Equal(2, result.Applied);

        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ReadExdEntryBytes(archive, ItemExdPath);
        var fields = new[] { "Singular", "Plural", "Name" };
        var values = ExdRowReader.ReadRawStrings(patched, 12, [0, 4, 8])
            .Where(row => row.RowId == 9553)
            .ToDictionary(
                row => fields[row.ColumnOrdinal],
                row => Encoding.UTF8.GetString(row.Raw));

        Assert.Equal("Arco de diamante de Shiva", values["Singular"]);
        Assert.Equal("Shiva's Diamond Bows", values["Plural"]);
        Assert.Equal("Arco de diamante de Shiva", values["Name"]);
    }

    [Fact]
    public void Run_SkipsUnsafeSeStringRows_AndPackagesRest()
    {
        // Row 999 holds a real line-break payload; its translation drops it.
        byte[] payloadRow = [.. "Line"u8, 0x02, 0x10, 0x01, 0x03, .. "two"u8];
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw(
            [
                (1u, ["Independent Arms Mender"u8.ToArray()]),
                (2u, [[]]),
                (262u, ["Healing Magic Potency"u8.ToArray()]),
                (999u, [payloadRow]),
                (3256u, ["Healing Magic Potency"u8.ToArray()]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1));
        var entries = ApprovedManifest()
            .Append(Approved(999u, "Line<NewLine>two", "Línea dos"))
            .ToList();
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request(),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(4, result.Applied);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(0, result.Missed);
        Assert.Equal(1, result.Statistics.UnsafeSeStringEntries);
        Assert.Contains(events, e =>
            e.Level == PipelineLevel.Warning
            && e.Message.Contains("omitida fila insegura", StringComparison.Ordinal)
            && e.Message.Contains("Addon/999", StringComparison.Ordinal));
        Assert.Contains(events, e =>
            e.Level == PipelineLevel.Warning
            && e.Message.Contains("SeString gate", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("omitida", StringComparison.OrdinalIgnoreCase));

        // The unsafe row keeps the game's own bytes.
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, ExdPath), 4, [0]);
        Assert.Equal(payloadRow, patched.Single(row => row.RowId == 999u).Raw);
    }

    [Fact]
    public void Run_UnsafeRow_StillReceivesItsByteIdenticalTwinsTranslation()
    {
        // Rows 998 and 999 are the same bytes. 999's own translation drops the line break and is
        // left out; the row is then filled from 998's reviewed one, as any unlisted twin is.
        byte[] payloadRow = [.. "Line"u8, 0x02, 0x10, 0x01, 0x03, .. "two"u8];
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw(
            [
                (998u, [payloadRow]),
                (999u, [payloadRow]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1))
            .AddFieldNames("Addon", "Text");
        List<TranslationEntry> entries =
        [
            Approved("Addon", 998u, "Text", ExdPath, "Line<NewLine>two", "Línea<NewLine>dos"),
            Approved("Addon", 999u, "Text", ExdPath, "Line<NewLine>two", "Línea dos"),
        ];
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(2, result.Applied);
        Assert.Equal(1, result.Statistics.UnsafeSeStringEntries);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, ExdPath), 4, [0]);
        byte[] expected = [.. "Línea"u8, 0x02, 0x10, 0x01, 0x03, .. "dos"u8];
        Assert.Equal(expected, patched.Single(row => row.RowId == 998u).Raw);
        Assert.Equal(expected, patched.Single(row => row.RowId == 999u).Raw);
    }

    [Fact]
    public void Run_UnlistedPayloadRow_TakesItsByteIdenticalTwinsTranslationFromAnotherPage()
    {
        // Row 998 is translated on the first page; row 1999, the same bytes on the second page,
        // is not listed. Each page only saw its own rows, so 1999 shipped in English (Item: the
        // grade 4 skybuilders' materials). Row 2000 only makes the second page one to patch.
        const string SecondPage = "exd/addon_1000_en.exd";
        byte[] payloadRow = [.. "Line"u8, 0x02, 0x10, 0x01, 0x03, .. "two"u8];
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw([(998u, [payloadRow])], fixedSize: 4))
            .AddPage(SecondPage, SyntheticExd.BuildExdRaw(
            [
                (1999u, [payloadRow]),
                (2000u, ["Independent Arms Mender"u8.ToArray()]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1))
            .AddFieldNames("Addon", "Text");
        List<TranslationEntry> entries =
        [
            Approved("Addon", 998u, "Text", ExdPath, "Line<NewLine>two", "Línea<NewLine>dos"),
            Approved("Addon", 2000u, "Text", SecondPage, "Independent Arms Mender", "Armero independiente"),
        ];
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request() with { DebugLogging = true },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(3, result.Applied);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, SecondPage), 4, [0]);
        byte[] expected = [.. "Línea"u8, 0x02, 0x10, 0x01, 0x03, .. "dos"u8];
        Assert.Equal(expected, patched.Single(row => row.RowId == 1999u).Raw);
        Assert.Contains(events, e =>
            e.Level == PipelineLevel.Debug
            && e.Message.Contains(SecondPage, StringComparison.Ordinal)
            && e.Message.Contains("1 de otras páginas", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_TwinsOnTwoPagesThatDisagree_LeaveAThirdPagesTwinInEnglish()
    {
        // The same bytes are translated two ways on two pages: no single translation to reuse, so
        // the unlisted twin on a third page keeps the game's text, as an ambiguous twin within a
        // page does.
        const string SecondPage = "exd/addon_1000_en.exd";
        const string ThirdPage = "exd/addon_2000_en.exd";
        byte[] payloadRow = [.. "Line"u8, 0x02, 0x10, 0x01, 0x03, .. "two"u8];
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw([(998u, [payloadRow])], fixedSize: 4))
            .AddPage(SecondPage, SyntheticExd.BuildExdRaw([(1998u, [payloadRow])], fixedSize: 4))
            .AddPage(ThirdPage, SyntheticExd.BuildExdRaw(
            [
                (2999u, [payloadRow]),
                (3000u, ["Independent Arms Mender"u8.ToArray()]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1))
            .AddFieldNames("Addon", "Text");
        List<TranslationEntry> entries =
        [
            Approved("Addon", 998u, "Text", ExdPath, "Line<NewLine>two", "Línea<NewLine>dos"),
            Approved("Addon", 1998u, "Text", SecondPage, "Line<NewLine>two", "Renglón<NewLine>dos"),
            Approved("Addon", 3000u, "Text", ThirdPage, "Independent Arms Mender", "Armero independiente"),
        ];
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(3, result.Applied);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, ThirdPage), 4, [0]);
        Assert.Equal(payloadRow, patched.Single(row => row.RowId == 2999u).Raw);
    }

    [Fact]
    public void Run_WriteIntoABlankColumn_WithAnInvalidMacro_IsLeftOut()
    {
        // Row 2 is blank in the game, so its entry has no source to compare: the target alone
        // decides, and a gender macro without its else branch must not be written as text.
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw(
            [
                (1u, ["Independent Arms Mender"u8.ToArray()]),
                (2u, [[]]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1));
        List<TranslationEntry> entries =
        [
            Approved(1u, "Independent Arms Mender", "Armero independiente"),
            Approved(2u, string.Empty, "<Gender>Guerrera<GenderEnd>"),
        ];
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(1, result.Applied);
        Assert.Equal(0, result.Missed);
        Assert.Equal(1, result.Statistics.UnsafeSeStringEntries);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, ExdPath), 4, [0]);
        // The reader only lists columns that hold text.
        Assert.DoesNotContain(patched, row => row.RowId == 2u);
    }

    [Fact]
    public void Run_UntranslatedRowWithADamagedPayload_DoesNotStopTheRun()
    {
        // A macro whose string expression declares a negative length. Nothing translates row 7,
        // so the row is left alone and the page is packaged.
        // No zero byte: the column is NUL-terminated.
        byte[] unreadable = [.. "Hi "u8, 0x02, 0x08, 0x07, 0xFF, 0xFE, 0x80, 0x01, 0x01, 0x01, 0x03];
        var source = new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExdRaw(
            [
                (1u, ["Independent Arms Mender"u8.ToArray()]),
                (7u, [unreadable]),
            ], fixedSize: 4))
            .AddLayout("Addon", new ExdLayout(4, [0], 1));
        List<TranslationEntry> entries = [Approved(1u, "Independent Arms Mender", "Armero independiente")];
        var pipeline = new PatchPipeline(new ListTranslationSource(entries), new FakePatchBackendFactory(source));
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request() with { DebugLogging = true },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        Assert.Equal(1, result.Applied);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        var patched = ExdRowReader.ReadRawStrings(ReadExdEntryBytes(archive, ExdPath), 4, [0]);
        Assert.Equal(unreadable, patched.Single(row => row.RowId == 7u).Raw);
    }

    [Fact]
    public void Run_WhenGameDataCannotBeOpened_ReturnsGameDataError()
    {
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), new ThrowingBackendFactory());

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.GameDataError, result.Outcome);
        Assert.False(result.Success);
    }

    [Fact]
    public void Run_WhenSheetDoesNotExist_PackagesReadableSheetsAndReportsCoverage()
    {
        var entries = ApprovedManifest()
            .Append(Approved(
                "RemovedSheet",
                1u,
                "Text",
                "exd/removedsheet_0_en.exd",
                "Old text",
                "Texto antiguo"))
            .ToList();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(1, result.Statistics.MissingSheets);
        Assert.Equal(1, result.Statistics.MissingSheetEntries);
        Assert.Equal(4, result.Applied);
        Assert.True(File.Exists(result.OutputPath));
    }

    [Fact]
    public void Run_WhenPageDoesNotExist_PackagesReadablePagesAndReportsCoverage()
    {
        var missingPath = "exd/removedpage_0_en.exd";
        var entries = ApprovedManifest()
            .Append(Approved("RemovedPage", 8u, "Text", missingPath, "Old text", "Texto antiguo"))
            .ToList();
        var source = BuildSource()
            .AddLayout("RemovedPage", new ExdLayout(4, [0], 1));
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(1, result.Statistics.MissingPages);
        Assert.Equal(1, result.Statistics.MissingPageEntries);
        Assert.Equal(1, result.Statistics.SkippedPages);
        Assert.Equal(4, result.Applied);
    }

    [Fact]
    public void Run_WhenPageVariantIsUnsupported_CountsEveryAffectedEntry()
    {
        const string unsupportedPath = "exd/subrow_0_en.exd";
        var entries = ApprovedManifest()
            .Append(Approved("Subrow", 8u, "Text", unsupportedPath, "Old text", "Texto antiguo"))
            .Append(Approved("Subrow", 9u, "Text", unsupportedPath, "Other text", "Otro texto"))
            .ToList();
        var source = BuildSource()
            .AddPage(unsupportedPath, SyntheticExd.BuildExd([(8u, "Old text"), (9u, "Other text")]))
            .AddLayout("Subrow", new ExdLayout(4, [0], 2));
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(1, result.Statistics.UnsupportedPages);
        Assert.Equal(2, result.Statistics.UnsupportedPageEntries);
        Assert.Equal(2, result.Statistics.SkippedEntries);
    }

    [Fact]
    public void Run_WhenAPageIsDamaged_SkipsItAndPackagesTheRest()
    {
        const string damagedPath = "exd/damaged_0_en.exd";
        // The header claims a thousand index entries; the file ends long before them.
        var damaged = SyntheticExd.BuildExd([(8u, "Old text")]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(damaged.AsSpan(ExdPage.IndexSizeOffset), 8000);
        var entries = ApprovedManifest()
            .Append(Approved("Damaged", 8u, "Text", damagedPath, "Old text", "Texto antiguo"))
            .ToList();
        var source = BuildSource()
            .AddPage(damagedPath, damaged)
            .AddLayout("Damaged", new ExdLayout(4, [0], 1));
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(source));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(1, result.Statistics.UnsupportedPages);
        Assert.Equal(4, result.Applied);
    }

    [Fact]
    public void Run_LowMatchRate_IsFatalInStrictMode()
    {
        var entries = DriftedManifest();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(BuildSingleRowSource()));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(PatchOutcome.Contaminated, result.Outcome);
        Assert.Equal(1, result.Applied);
        Assert.Equal(60, result.Missed);
        Assert.False(File.Exists(Path.Combine(_temp, "out.pmp")));
    }

    [Fact]
    public void Run_LowMatchRate_ContinuesAfterExplicitVersionMismatchConfirmation()
    {
        var entries = DriftedManifest();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(BuildSingleRowSource()));

        var result = pipeline.Run(
            Request(compatibilityMode: PatchCompatibilityMode.BestEffortVersionMismatch),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(PatchOutcome.PackagedWithMisses, result.Outcome);
        Assert.Equal(1, result.Applied);
        Assert.Equal(60, result.Missed);
        Assert.True(File.Exists(result.OutputPath));
    }

    [Fact]
    public void Run_WhenNothingCanBeApplied_DoesNotPublishEmptyPackage()
    {
        var entries = new[] { Approved(1u, "Not present", "No presente") };
        var pipeline = new PatchPipeline(
            new ListTranslationSource(entries),
            new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(PatchOutcome.NothingToPackage, result.Outcome);
        Assert.Equal(0, result.Applied);
        Assert.Equal(1, result.Missed);
        Assert.False(File.Exists(Path.Combine(_temp, "out.pmp")));
    }

    [Fact]
    public void Run_WhenIntegrityFails_PreservesPreviousPackageAndCleansTemporaryFiles()
    {
        var output = Path.Combine(_temp, "out.pmp");
        var previous = Encoding.UTF8.GetBytes("previous verified package");
        File.WriteAllBytes(output, previous);
        var verifier = new FailingVerifier();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(ApprovedManifest()),
            new FakePatchBackendFactory(BuildSource()),
            verifier);

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.ValidationFailed, result.Outcome);
        Assert.False(result.Success);
        Assert.True(verifier.WasCalled);
        Assert.Equal(previous, File.ReadAllBytes(output));
        Assert.Empty(Directory.EnumerateFiles(_temp, ".*.tmp", SearchOption.TopDirectoryOnly));
        var staging = Path.Combine(_temp, "staging");
        Assert.False(Directory.Exists(staging) && Directory.EnumerateFileSystemEntries(staging).Any());
    }

    [Fact]
    public void Run_WhenIntegrityPasses_AtomicallyReplacesPreviousPackage()
    {
        var output = Path.Combine(_temp, "out.pmp");
        var previous = Encoding.UTF8.GetBytes("previous verified package");
        File.WriteAllBytes(output, previous);
        var pipeline = new PatchPipeline(
            new ListTranslationSource(ApprovedManifest()),
            new FakePatchBackendFactory(BuildSource()));

        var result = pipeline.Run(Request(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotEqual(previous, File.ReadAllBytes(output));
        using var archive = ZipFile.OpenRead(output);
        Assert.NotNull(archive.GetEntry("meta.json"));
        Assert.Empty(Directory.EnumerateFiles(_temp, ".*.tmp", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public void Run_WhenVerifierThrows_ReportsValidationFailureAndPreservesPreviousPackage()
    {
        var output = Path.Combine(_temp, "out.pmp");
        var previous = Encoding.UTF8.GetBytes("previous verified package");
        File.WriteAllBytes(output, previous);
        var events = new List<PipelineEvent>();
        var pipeline = new PatchPipeline(
            new ListTranslationSource(ApprovedManifest()),
            new FakePatchBackendFactory(BuildSource()),
            new ThrowingVerifier());

        var result = pipeline.Run(
            Request(),
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.ValidationFailed, result.Outcome);
        Assert.Equal(previous, File.ReadAllBytes(output));
        Assert.Contains(events, item =>
            item.Component == PipelineComponent.Verifier
            && item.Level == PipelineLevel.Error
            && item.Message.Contains("verificar", StringComparison.OrdinalIgnoreCase));
    }

    private static FakeExdSource BuildSingleRowSource()
        => new FakeExdSource()
            .AddPage(ExdPath, SyntheticExd.BuildExd([(1u, "Present")]))
            .AddLayout("Addon", new ExdLayout(4, [0], 1));

    // Best effort is what the plugin always runs with, and its log keeps errors only.
    [Theory]
    [InlineData(PatchCompatibilityMode.Strict)]
    [InlineData(PatchCompatibilityMode.BestEffortVersionMismatch)]
    public void Run_NothingMatches_IsReportedAsContaminatedNotAsEmpty(PatchCompatibilityMode mode)
    {
        var pipeline = new PatchPipeline(
            new ListTranslationSource([.. DriftedManifest().Skip(1)]),
            new FakePatchBackendFactory(BuildSingleRowSource()));
        var events = new List<PipelineEvent>();
        var leftover = Path.Combine(Request().StagingPath, "killed-run");
        Directory.CreateDirectory(leftover);

        var result = pipeline.Run(
            Request() with { CompatibilityMode = mode },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.Contaminated, result.Outcome);
        Assert.Contains(events, e => e.Level == PipelineLevel.Error && e.Message.Contains("contaminada", StringComparison.Ordinal));
        Assert.False(Directory.Exists(leftover));
    }

    private static IReadOnlyList<TranslationEntry> DriftedManifest()
    {
        var entries = new List<TranslationEntry> { Approved(1u, "Present", "Presente") };
        for (var index = 0; index < 60; index++)
        {
            entries.Add(Approved(1u, $"Missing source {index}", $"Fuente ausente {index}"));
        }

        return entries;
    }

    private static string ReadEntryText(ZipArchive archive, string entryName)
        => Encoding.UTF8.GetString(ReadEntryBytes(archive, entryName));

    private static byte[] ReadEntryBytes(ZipArchive archive, string entryName)
    {
        using var stream = archive.GetEntry(entryName)!.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static byte[] ReadExdEntryBytes(ZipArchive archive, string exdGamePath)
        => ReadEntryBytes(
            archive,
            archive.Entries.Single(entry => entry.FullName.EndsWith('/' + exdGamePath, StringComparison.Ordinal)).FullName);

    private sealed class ThrowingBackendFactory : IPatchBackendFactory
    {
        public IPatchBackend Open(PatchRequest request)
            => throw new DirectoryNotFoundException("no sqpack");
    }

    private sealed class FailingVerifier : IIntegrityVerifier
    {
        public bool WasCalled { get; private set; }

        public IReadOnlyList<string> Verify(
            string pmpPath,
            IReadOnlyDictionary<string, string> declaredFiles)
        {
            WasCalled = true;
            return ["integrity failure injected by test"];
        }
    }

    private sealed class ThrowingVerifier : IIntegrityVerifier
    {
        public IReadOnlyList<string> Verify(
            string pmpPath,
            IReadOnlyDictionary<string, string> declaredFiles)
            => throw new InvalidOperationException("verifier exception injected by test");
    }

    private const string TexturePath = "ui/icon/124000/en/124308_hr1.tex";

    /// <summary>A texture cache holding one translated texture made for <paramref name="vanilla"/>.</summary>
    private string CacheWithOneTexture(byte[] translated, byte[] vanilla, byte[]? dictionary = null)
    {
        var directory = Path.Combine(_temp, "texture-cache");
        var packed = TextureCodec.Compress(translated, dictionary);
        var entry = new TextureManifestEntry(
            TexturePath,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(packed)),
            packed.Length,
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(vanilla)),
            "source",
            dictionary is null ? null : "style-1");
        var cache = new TextureCache(directory);
        if (dictionary is not null)
        {
            var published = TextureCodec.Compress(dictionary, null);
            Assert.True(cache.StoreDictionary(
                new TextureDictionaryEntry("style-1", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(published)), published.Length),
                published));
        }

        Assert.True(cache.Store(entry, packed));
        cache.Flush();
        return directory;
    }

    [Fact]
    public void Run_ATextureCompressedWithADictionary_IsReadBackWithIt()
    {
        byte[] vanilla = [1, 2, 3];
        var dictionary = Enumerable.Range(0, 2048).Select(i => (byte)(i * 7)).ToArray();
        var translated = dictionary[300..700];
        var backend = new FakePatchBackendFactory(BuildSource(), new Dictionary<string, byte[]> { [TexturePath] = vanilla });
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), backend);

        var result = pipeline.Run(
            Request() with { TextureCachePath = CacheWithOneTexture(translated, vanilla, dictionary) },
            new SyncProgress<PipelineEvent>(_ => { }),
            TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        Assert.Equal(translated, ReadEntryBytes(archive, "files/textures/" + TexturePath));
    }

    [Fact]
    public void Run_WithATextureCache_AddsTheTextureGroup()
    {
        byte[] vanilla = [1, 2, 3];
        byte[] translated = [9, 8, 7, 6];
        var backend = new FakePatchBackendFactory(BuildSource(), new Dictionary<string, byte[]> { [TexturePath] = vanilla });
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), backend);
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request() with { TextureCachePath = CacheWithOneTexture(translated, vanilla) },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.Equal(PatchOutcome.Ok, result.Outcome);
        Assert.Equal(1, result.Pages);      // textures are not counted as patched pages
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        Assert.Equal(translated, ReadEntryBytes(archive, "files/textures/" + TexturePath));
        using var metadata = JsonDocument.Parse(ReadEntryBytes(archive, "meta.json"));
        var groups = metadata.RootElement.GetProperty("Groups").EnumerateArray().ToArray();
        Assert.Equal(["Categorías de traducción", "Texturas"], groups.Select(g => g.GetProperty("Name").GetString()));
        var option = Assert.Single(groups[1].GetProperty("Options").EnumerateArray());
        Assert.Equal("files/textures/" + TexturePath, option.GetProperty("Files").GetProperty(TexturePath).GetString());
        Assert.Equal(1, groups[1].GetProperty("DefaultSettings").GetInt32());
        Assert.Contains(events, e => e.Component == PipelineComponent.Packager && e.Level == PipelineLevel.Ok && e.Count == 1);
    }

    [Fact]
    public void Run_OmitsATextureWhoseVanillaOriginalChanged()
    {
        byte[] vanillaAtExport = [1, 2, 3];
        byte[] vanillaNow = [1, 2, 4];      // a game patch replaced the original
        var backend = new FakePatchBackendFactory(BuildSource(), new Dictionary<string, byte[]> { [TexturePath] = vanillaNow });
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), backend);
        var events = new List<PipelineEvent>();

        var result = pipeline.Run(
            Request() with { TextureCachePath = CacheWithOneTexture([9, 8, 7, 6], vanillaAtExport) },
            new SyncProgress<PipelineEvent>(events.Add),
            TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        using var archive = ZipFile.OpenRead(result.OutputPath!);
        Assert.DoesNotContain(archive.Entries, e => e.FullName.StartsWith("files/textures/", StringComparison.Ordinal));
        using var metadata = JsonDocument.Parse(ReadEntryBytes(archive, "meta.json"));
        Assert.Single(metadata.RootElement.GetProperty("Groups").EnumerateArray());
        Assert.Contains(events, e => e.Level == PipelineLevel.Warning && e.Message.Contains(TexturePath, StringComparison.Ordinal));
    }

    [Fact]
    public void Run_WithTreeOutputAndTextures_VerifiesAndPromotesTheTree()
    {
        byte[] vanilla = [1, 2, 3];
        var backend = new FakePatchBackendFactory(BuildSource(), new Dictionary<string, byte[]> { [TexturePath] = vanilla });
        var pipeline = new PatchPipeline(new ListTranslationSource(ApprovedManifest()), backend);
        var tree = Path.Combine(_temp, "tree");

        var result = pipeline.Run(
            Request() with { TextureCachePath = CacheWithOneTexture([9, 8, 7, 6], vanilla), TreeOutputPath = tree },
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.True(File.Exists(Path.Combine(tree, "files", "textures", TexturePath)));
        Assert.Empty(new ModTreeVerifier().Verify(tree));
    }

}

/// <summary>Synchronous <see cref="IProgress{T}"/> so tests observe every event inline (the BCL
/// <see cref="Progress{T}"/> marshals callbacks asynchronously, which would race the assertions).</summary>
internal sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
