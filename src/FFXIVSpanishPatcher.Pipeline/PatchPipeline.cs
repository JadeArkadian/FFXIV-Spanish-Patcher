using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using XivSpanish.GameData;
using XivSpanish.Packager;
using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// Orchestrates a full run: load translations -> resolve/group pages -> patch each page (SeString
/// gate, duplicate-row broadcast and safe field aliases) -> contamination guard -> package
/// -> mandatory integrity verification -> atomic promotion. Progress is reported as
/// <see cref="PipelineEvent"/>s so
/// the GUI can stream a console. This is the orchestration ported from the upstream Packager's
/// Program.cs Main; the game-data and packaging primitives it calls stay vendored.
/// </summary>
public sealed class PatchPipeline
{
    // Measured on the shipped corpus: patching allocates heavily, so past about eight workers the
    // garbage collector's pauses cost more than the extra threads give back.
    private const int MaxUsefulWorkers = 8;

    private readonly ITranslationSource _translations;
    private readonly IPatchBackendFactory _backendFactory;
    private readonly IIntegrityVerifier _verifier;

    public PatchPipeline(
        ITranslationSource translations,
        IPatchBackendFactory backendFactory,
        IIntegrityVerifier? verifier = null)
    {
        _translations = translations;
        _backendFactory = backendFactory;
        _verifier = verifier ?? new IntegrityVerifier();
    }

    /// <summary>Wires the production client backend over a translation source.</summary>
    public static PatchPipeline ForClient(ITranslationSource translations)
        => new(translations, new ClientPatchBackendFactory());

    public PatchResult Run(
        PatchRequest request,
        IProgress<PipelineEvent>? progress = null,
        CancellationToken cancellationToken = default)
    {
        void Report(PipelineComponent component, string message, PipelineLevel level = PipelineLevel.Info, int? count = null)
            => progress?.Report(new PipelineEvent(component, message, level, count));

        void Debug(string message, int? count = null)
        {
            if (request.DebugLogging)
            {
                Report(PipelineComponent.Patcher, message, PipelineLevel.Debug, count);
            }
        }

        void Conflict(string message) => Report(PipelineComponent.Patcher, message, PipelineLevel.Warning);

        var workers = Math.Clamp(request.MaxDegreeOfParallelism, 1, MaxUsefulWorkers);
        Report(PipelineComponent.Pipeline, "Iniciando generación del mod...");

        // 1. Load the approved translation entries.
        IReadOnlyList<TranslationEntry> entries;
        try
        {
            entries = _translations.Load();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException)
        {
            Report(PipelineComponent.Patcher,
                $"No se pudieron cargar las traducciones: {exception.Message}", PipelineLevel.Error);
            return PatchResult.Failure(PatchOutcome.ValidationFailed);
        }

        Report(PipelineComponent.Patcher, "Cargando traducciones (FFXIVSpanish)", PipelineLevel.Ok, entries.Count);

        bool IsPackageableEntry(TranslationEntry e)
            => PackageableEntry.IsPackageable(e, request.Statuses);
        var candidateEntries = entries.Count(IsPackageableEntry);
        var categoryStatistics = TranslationCategoryCatalog.All.ToDictionary(
            category => category.Domain,
            _ => new MutableCategoryStatistics(),
            StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.Where(IsPackageableEntry))
        {
            categoryStatistics[TranslationCategoryCatalog.DomainOf(entry)].CandidateEntries++;
        }

        var appliedWrites = 0;
        var unsafeSeStringEntries = 0;
        var rowMisses = 0;
        var missingSheetEntries = 0;
        var missingPageEntries = 0;
        var unresolvedRows = 0;
        var unsupportedPages = 0;
        var unsupportedPageEntries = 0;
        var skippedPages = 0;
        var missingSheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        PatchStatistics Statistics(int patchedPages = 0) => new(
            CandidateEntries: candidateEntries,
            AppliedWrites: appliedWrites,
            RowMisses: rowMisses,
            MissingSheets: missingSheets.Count,
            MissingSheetEntries: missingSheetEntries,
            MissingPages: missingPages.Count,
            MissingPageEntries: missingPageEntries,
            UnresolvedRows: unresolvedRows,
            UnsafeSeStringEntries: unsafeSeStringEntries,
            UnsupportedPages: unsupportedPages,
            UnsupportedPageEntries: unsupportedPageEntries,
            PatchedPages: patchedPages,
            SkippedPages: skippedPages,
            Categories: categoryStatistics.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Snapshot(),
                StringComparer.OrdinalIgnoreCase));

        // Every page that cannot be patched is counted once, under the reason it was left out.
        void SkipPage(
            PageSkip reason,
            string exdPath,
            PagePatch page,
            MutableCategoryStatistics category,
            string message)
        {
            var entryCount = page.ManifestEntryCount;
            switch (reason)
            {
                case PageSkip.MissingSheet:
                    missingSheets.Add(page.Sheet);
                    missingSheetEntries += entryCount;
                    category.MissingSheetEntries += entryCount;
                    break;
                case PageSkip.MissingPage:
                    missingPages.Add(exdPath);
                    missingPageEntries += entryCount;
                    category.MissingPageEntries += entryCount;
                    break;
                case PageSkip.Unsupported:
                    unsupportedPages++;
                    unsupportedPageEntries += entryCount;
                    category.UnsupportedPageEntries += entryCount;
                    break;
            }

            skippedPages++;
            category.SkippedPages++;
            Report(PipelineComponent.Patcher, message, PipelineLevel.Warning, entryCount);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // 2. Open the game-data backend (live client or vanilla snapshot).
        Report(PipelineComponent.Extractor, "Verificando archivos base del juego...");
        IPatchBackend backend;
        try
        {
            backend = _backendFactory.Open(request);
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException
                                          or FileNotFoundException
                                          or UnauthorizedAccessException
                                          or IOException
                                          or InvalidDataException)
        {
            Report(PipelineComponent.Extractor, exception.Message, PipelineLevel.Error);
            return PatchResult.Failure(PatchOutcome.GameDataError, Statistics());
        }

        using (backend)
        {
            Report(PipelineComponent.Extractor, "Archivos base verificados", PipelineLevel.Ok);

            // 3. Group candidates by EXD page path.
            var pages = new Dictionary<string, PagePatch>(StringComparer.OrdinalIgnoreCase);
            var unresolvedBySheet = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var missingBySheet = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsPackageableEntry(entry))
                {
                    continue;
                }

                var key = entry.SourceKey!;
                var category = categoryStatistics[TranslationCategoryCatalog.DomainOf(entry)];
                var resolution = backend.ResolveExd(key);
                if (resolution.Kind == ExdResolutionKind.MissingSheet)
                {
                    missingSheets.Add(key.Sheet);
                    missingSheetEntries++;
                    category.MissingSheetEntries++;
                    Increment(missingBySheet, key.Sheet);
                    continue;
                }

                if (resolution.Kind != ExdResolutionKind.Resolved || resolution.Path is null)
                {
                    unresolvedRows++;
                    category.UnresolvedRows++;
                    Increment(unresolvedBySheet, key.Sheet);
                    continue;
                }

                var exdPath = resolution.Path;
                var domain = TranslationCategoryCatalog.DomainOf(entry);
                if (!pages.TryGetValue(exdPath, out var page))
                {
                    page = new PagePatch(key.Sheet, domain);
                    pages[exdPath] = page;
                }
                else if (!string.Equals(page.Domain, domain, StringComparison.OrdinalIgnoreCase))
                {
                    Report(
                        PipelineComponent.Patcher,
                        $"página {exdPath} pertenece a varias categorías ({page.Domain}, {domain}); corrige la taxonomía antes de generar.",
                        PipelineLevel.Error);
                    return PatchResult.Failure(PatchOutcome.ValidationFailed, Statistics());
                }

                page.AddManifest(
                    key.RowId!.Value,
                    new StringReplacement(entry.Fingerprint, entry.Target, string.IsNullOrWhiteSpace(key.Field) ? null : key.Field),
                    Conflict);
            }

            foreach (var (sheet, count) in missingBySheet.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                Report(
                    PipelineComponent.Extractor,
                    $"omitida hoja {sheet}: no existe en esta versión ({count} entrada(s))",
                    PipelineLevel.Warning,
                    count);
            }

            foreach (var (sheet, count) in unresolvedBySheet.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                Report(
                    PipelineComponent.Extractor,
                    $"omitidas {count} fila(s) de {sheet}: no pertenecen a ninguna página de esta versión",
                    PipelineLevel.Warning,
                    count);
            }

            if (pages.Count == 0)
            {
                Report(PipelineComponent.Pipeline, "No hay entradas empaquetables para la selección.", PipelineLevel.Warning);
                return PatchResult.Failure(PatchOutcome.NothingToPackage, Statistics());
            }

            // 4. Broadcast table: approved target per sheet+field+source (ambiguous source -> null).
            var broadcast = BuildBroadcastCatalog(entries, request.Statuses);

            // 4b. Payload twins across pages. A page only sees its own translated rows, so a
            // duplicate whose byte-identical twin is translated on another page of the sheet stayed
            // in English. Read before any page is patched, from the same gate-approved rows each
            // page uses on its own; single-page sheets need nothing beyond what the page sees.
            var payloadCatalogs = BuildPayloadSignatureCatalogs(backend.BaseSource, pages, workers, cancellationToken);

            // 5. Patch each page into an isolated per-run staging tree.
            // A run that was killed never reached its own cleanup: its tree is still in here.
            DeleteDirectoryBestEffort(request.StagingPath);
            var runStaging = Path.Combine(request.StagingPath, Guid.NewGuid().ToString("N"));
            var temporaryOutput = string.Empty;
            var missedAbsentSource = 0;
            var gameReadErrors = 0;
            try
            {
                temporaryOutput = SiblingTemporaryPath(request.OutputPath);
                var writer = new PenumbraModTreeWriter(runStaging);
                // Game reads stay serialized: the partitioner pulls one page at a time under its own
                // lock, so the backend never sees concurrent access. Only the CPU work fans out,
                // and results come back in page order so counters, events and files stay deterministic.
                IEnumerable<PageWork> ReadPages()
                {
                    foreach (var (exdPath, page) in pages)
                    {
                        yield return ReadPage(backend.BaseSource, exdPath, page);
                    }
                }

                var patchedPages = Partitioner
                    .Create(ReadPages(), EnumerablePartitionerOptions.NoBuffering)
                    .AsParallel()
                    .AsOrdered()
                    .WithDegreeOfParallelism(workers)
                    .WithCancellation(cancellationToken)
                    .Select(work => PatchPage(
                        work,
                        broadcast,
                        payloadCatalogs.GetValueOrDefault(work.Page.Sheet),
                        request.DebugLogging));

                foreach (var work in patchedPages)
                {
                    work.Failure?.Throw();
                    var exdPath = work.ExdPath;
                    var page = work.Page;
                    var category = categoryStatistics[page.Domain];
                    foreach (var pageEvent in work.Events)
                    {
                        progress?.Report(pageEvent);
                    }

                    if (work.Skip is { } skip)
                    {
                        if (work.ReadFailed)
                        {
                            gameReadErrors++;
                        }

                        SkipPage(skip, exdPath, page, category, work.SkipMessage!);
                        continue;
                    }

                    // SeString gate: rows left out because their target does not fit the game's text.
                    unsafeSeStringEntries += work.UnsafeEntries;
                    category.UnsafeSeStringEntries += work.UnsafeEntries;

                    var result = work.Result!;
                    appliedWrites += result.Applied;
                    rowMisses += result.Missed.Count;
                    category.AppliedWrites += result.Applied;
                    category.RowMisses += result.Missed.Count;
                    foreach (var miss in result.Missed)
                    {
                        if (miss.Reason == ContaminationGuard.AbsentSourceReason)
                        {
                            missedAbsentSource++;
                        }

                        Debug($"miss {page.Sheet}/{miss.RowId}{(miss.Field is null ? string.Empty : $".{miss.Field}")}: {miss.Reason}");
                    }

                    if (result.Applied > 0)
                    {
                        writer.AddPatchedExd(exdPath, result.Bytes, page.Domain);
                        category.PatchedPages++;
                    }
                    else
                    {
                        skippedPages++;
                        category.SkippedPages++;
                    }

                    Report(
                        PipelineComponent.Patcher,
                        PageResultMessage(page.Sheet, result.Missed),
                        result.Missed.Count == 0 ? PipelineLevel.Ok : PipelineLevel.Warning,
                        result.Applied);
                }

                if (unsafeSeStringEntries > 0)
                {
                    Report(PipelineComponent.Pipeline,
                        $"SeString gate: {unsafeSeStringEntries} fila(s) omitida(s) por SeString incompatible. Se continúa con el resto.", PipelineLevel.Warning);
                }

                // 6. Guard over readable rows only. Missing sheets/pages never lower this rate. Before the
                // empty-package check: a fully contaminated base applies nothing, and must say why.
                var guard = ContaminationGuard.Evaluate(
                    appliedWrites,
                    missedAbsentSource,
                    request.MinMatchRate,
                    minVolume: 50);
                if (guard.Contaminated)
                {
                    // Best effort keeps the pages that did match. With none, there is nothing to
                    // keep, and "empty package" would hide the cause.
                    if (request.CompatibilityMode == PatchCompatibilityMode.Strict || appliedWrites == 0)
                    {
                        Report(PipelineComponent.Pipeline,
                            $"Base EXD contaminada o incompatible (coincidencia {guard.MatchRate:P1} < umbral {request.MinMatchRate:P1}). " +
                            "Usa una instalación limpia del juego o confirma el modo de compatibilidad desde la aplicación.",
                            PipelineLevel.Error);
                        return PatchResult.Failure(PatchOutcome.Contaminated, Statistics(writer.FileCount));
                    }

                    Report(PipelineComponent.Pipeline,
                        $"Compatibilidad best effort: coincidencia baja ({guard.MatchRate:P1}); se conservarán las páginas válidas.",
                        PipelineLevel.Warning);
                }

                if (appliedWrites == 0 || writer.FileCount == 0)
                {
                    if (gameReadErrors > 0 && gameReadErrors == pages.Count)
                    {
                        Report(PipelineComponent.Extractor,
                            "No se pudo leer ninguna página del juego; comprueba la instalación y los permisos.",
                            PipelineLevel.Error);
                        return PatchResult.Failure(PatchOutcome.GameDataError, Statistics(writer.FileCount));
                    }

                    Report(PipelineComponent.Pipeline,
                        "No se aplicó ninguna traducción; no se generará un paquete vacío.",
                        PipelineLevel.Error);
                    return PatchResult.Failure(PatchOutcome.NothingToPackage, Statistics(writer.FileCount));
                }

                AddTextures(request, backend, writer, (component, message, level, count) => Report(component, message, level, count));

                // 7. Write and verify the v4 tree, archive it, verify the ZIP, then promote atomically.
                writer.WriteTree(request.Meta, request.Categories);
                var treeProblems = new ModTreeVerifier().Verify(writer.StagingPath, writer.DeclaredFiles);
                if (treeProblems.Count > 0)
                {
                    foreach (var problem in treeProblems)
                    {
                        Report(PipelineComponent.Verifier, problem, PipelineLevel.Error);
                    }

                    Report(PipelineComponent.Pipeline,
                        "La integridad del árbol v4 falló. El paquete anterior, si existía, se conserva.",
                        PipelineLevel.Error);
                    return PatchResult.Failure(PatchOutcome.ValidationFailed, Statistics(writer.FileCount));
                }

                if (!string.IsNullOrWhiteSpace(request.TreeOutputPath))
                {
                    PromoteVerifiedTree(writer.StagingPath, request.TreeOutputPath);
                    Report(PipelineComponent.Verifier, "Integridad del árbol verificada", PipelineLevel.Ok);
                    Report(PipelineComponent.Packager, "Árbol de mod publicado en su destino", PipelineLevel.Ok);
                    var treeStatistics = Statistics(writer.FileCount);
                    var treeOutcome = treeStatistics.HasOmissions ? PatchOutcome.PackagedWithMisses : PatchOutcome.Ok;
                    Report(PipelineComponent.Pipeline, CoverageMessage(treeStatistics),
                        treeOutcome == PatchOutcome.Ok ? PipelineLevel.Ok : PipelineLevel.Warning);
                    return new PatchResult(treeOutcome, request.TreeOutputPath, treeStatistics);
                }

                Report(PipelineComponent.Packager, "Generando .pmp temporal...");
                var output = PmpArchiveWriter.Create(writer.StagingPath, temporaryOutput);
                Report(PipelineComponent.Packager,
                    "Comprimiendo y empaquetando archivos", PipelineLevel.Ok, writer.FileCount);

                IReadOnlyList<string> problems;
                try
                {
                    problems = _verifier.Verify(output, writer.DeclaredFiles);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    problems = [$"No se pudo verificar el paquete: {exception.Message}"];
                }

                if (problems.Count > 0)
                {
                    foreach (var problem in problems)
                    {
                        Report(PipelineComponent.Verifier, problem, PipelineLevel.Error);
                    }

                    Report(PipelineComponent.Pipeline,
                        "La integridad falló. El paquete anterior, si existía, se conserva.",
                        PipelineLevel.Error);
                    return PatchResult.Failure(PatchOutcome.ValidationFailed, Statistics(writer.FileCount));
                }

                Report(PipelineComponent.Verifier, "Integridad verificada", PipelineLevel.Ok);
                PromoteVerifiedOutput(output, request.OutputPath);
                Report(PipelineComponent.Packager, "Paquete publicado en su destino", PipelineLevel.Ok);

                var statistics = Statistics(writer.FileCount);
                var outcome = statistics.HasOmissions ? PatchOutcome.PackagedWithMisses : PatchOutcome.Ok;
                Report(PipelineComponent.Pipeline, CoverageMessage(statistics),
                    outcome == PatchOutcome.Ok ? PipelineLevel.Ok : PipelineLevel.Warning);
                Report(PipelineComponent.Pipeline,
                    outcome == PatchOutcome.Ok
                        ? "Proceso completado correctamente."
                        : "Proceso completado con omisiones; el paquete verificado es utilizable.",
                    outcome == PatchOutcome.Ok ? PipelineLevel.Ok : PipelineLevel.Warning);
                return new PatchResult(outcome, request.OutputPath, statistics);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Report(PipelineComponent.Packager,
                    $"No se pudo escribir el paquete: {exception.Message}", PipelineLevel.Error);
                return PatchResult.Failure(PatchOutcome.OutputError, Statistics());
            }
            finally
            {
                if (temporaryOutput.Length > 0)
                {
                    DeleteFileBestEffort(temporaryOutput);
                }

                DeleteDirectoryBestEffort(runStaging);
            }
        }
    }

    /// <summary>Reads one page's base bytes, layout and field names. Never throws: a page that
    /// cannot be read is marked skipped, anything unexpected is carried to the caller's thread.</summary>
    private static PageWork ReadPage(IBaseExdSource source, string exdPath, PagePatch page)
    {
        var work = new PageWork(exdPath, page);
        try
        {
            ExdLayout? layout;
            byte[]? raw;
            try
            {
                layout = source.ReadStringLayout(page.Sheet);
                raw = layout is null ? null : source.ReadBaseExd(exdPath);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                work.ReadFailed = true;
                return work.Skipped(PageSkip.MissingPage,
                    $"omitida página {exdPath}: no se pudo leer ({exception.Message})");
            }

            if (layout is null)
            {
                return work.Skipped(PageSkip.MissingSheet,
                    $"omitida hoja {page.Sheet}: falta su layout EXH ({page.ManifestEntryCount} entrada(s))");
            }

            if (raw is null)
            {
                return work.Skipped(PageSkip.MissingPage,
                    $"omitida página {exdPath}: no existe en esta versión ({page.ManifestEntryCount} entrada(s))");
            }

            if (layout.Value.Variant == 2)
            {
                return work.Skipped(PageSkip.Unsupported,
                    $"omitida página {exdPath}: {page.Sheet} es subrow variant 2 (no soportado)");
            }

            try
            {
                work.FieldNames = source.ResolveFieldNames(
                    page.Sheet,
                    layout.Value.StringColumnOffsets.Count);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                work.ReadFailed = true;
                return work.Skipped(PageSkip.MissingPage,
                    $"omitida página {exdPath}: no se pudo leer su esquema ({exception.Message})");
            }

            work.Layout = layout.Value;
            work.Raw = raw;
        }
        catch (Exception exception)
        {
            work.Failure = ExceptionDispatchInfo.Capture(exception);
        }

        return work;
    }

    /// <summary>
    /// The payload signatures of every sheet with more than one page to patch, recorded from each
    /// page's explicit rows that pass the SeString gate: what <see cref="PatchPage"/> itself would
    /// record for that page. Reads go one page at a time, like the main pass.
    /// </summary>
    private static Dictionary<string, PayloadSignatureCatalog> BuildPayloadSignatureCatalogs(
        IBaseExdSource source,
        IReadOnlyDictionary<string, PagePatch> pages,
        int workers,
        CancellationToken cancellationToken)
    {
        var catalogs = new Dictionary<string, PayloadSignatureCatalog>(StringComparer.OrdinalIgnoreCase);
        var multiPage = pages
            .GroupBy(pair => pair.Value.Sheet, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)
            .ToList();
        if (multiPage.Count == 0)
        {
            return catalogs;
        }

        IEnumerable<PageWork> ReadPages()
        {
            foreach (var (exdPath, page) in multiPage)
            {
                yield return ReadPage(source, exdPath, page);
            }
        }

        var signed = Partitioner
            .Create(ReadPages(), EnumerablePartitionerOptions.NoBuffering)
            .AsParallel()
            .AsOrdered()
            .WithDegreeOfParallelism(workers)
            .WithCancellation(cancellationToken)
            .Select(work => (work.Page, Signatures: GatedPayloadRows(work)));
        foreach (var (page, signatures) in signed)
        {
            if (signatures is not { } rows)
            {
                continue;
            }

            if (!catalogs.TryGetValue(page.Sheet, out var catalog))
            {
                catalog = new PayloadSignatureCatalog();
                catalogs[page.Sheet] = catalog;
            }

            catalog.Record(rows.Columns, rows.Explicit);
        }

        return catalogs;
    }

    /// <summary>
    /// One page's columns and the explicit rows the SeString gate lets through, exactly as
    /// <see cref="PatchPage"/> filters them; null for a page the main pass will skip or report, so
    /// it adds nothing here and its problem is told once, by the main pass.
    /// </summary>
    private static (IReadOnlyList<BroadcastColumn> Columns, IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> Explicit)?
        GatedPayloadRows(PageWork work)
    {
        if (work.Skip is not null || work.Failure is not null)
        {
            return null;
        }

        try
        {
            var columns = ReadBroadcastColumns(
                work.Raw!,
                work.Layout.FixedDataSize,
                work.Layout.StringColumnOffsets,
                work.FieldNames!,
                out _);
            var byRow = columns.ToLookup(column => column.RowId);
            var gated = new Dictionary<uint, IReadOnlyList<StringReplacement>>();
            foreach (var (rowId, replacements) in work.Page.ToReplacements())
            {
                var kept = replacements
                    .Where(replacement => !byRow[rowId].Any(column =>
                        column.Fingerprint == replacement.Fingerprint
                        && ManifestSeStringGate.Check(column.Source, replacement.Target) is not null))
                    .ToList();
                if (kept.Count > 0)
                {
                    gated[rowId] = kept;
                }
            }

            return (columns, gated);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        finally
        {
            work.Raw = null;
        }
    }

    /// <summary>Broadcasts and patches one page. Runs on a worker thread, so it touches nothing but
    /// its own <paramref name="work"/> and the read-only <paramref name="broadcast"/> and
    /// <paramref name="sheetSignatures"/> catalogs.</summary>
    private static PageWork PatchPage(
        PageWork work,
        BroadcastCatalog broadcast,
        PayloadSignatureCatalog? sheetSignatures,
        bool debugLogging)
    {
        if (work.Skip is not null || work.Failure is not null)
        {
            return work;
        }

        try
        {
            var exdPath = work.ExdPath;
            var page = work.Page;
            var layout = work.Layout;
            var raw = work.Raw!;
            var fieldNames = work.FieldNames!;

            void Conflict(string message)
                => work.Events.Add(new PipelineEvent(PipelineComponent.Patcher, message, PipelineLevel.Warning));

            void Debug(string message, int count)
            {
                if (debugLogging)
                {
                    work.Events.Add(new PipelineEvent(PipelineComponent.Patcher, message, PipelineLevel.Debug, count));
                }
            }

            // Broadcast approved targets to duplicate base rows the manifest does not list.
            // Payload-bearing strings require the raw signature of an explicit approved row.
            IReadOnlyList<BroadcastColumn> broadcastColumns;
            try
            {
                broadcastColumns = ReadBroadcastColumns(
                    raw,
                    layout.FixedDataSize,
                    layout.StringColumnOffsets,
                    fieldNames,
                    out var unreadable);
                if (unreadable > 0)
                {
                    Debug($"{exdPath}: {unreadable} columna(s) con payload ilegible, sin gate ni broadcast", unreadable);
                }
            }
            catch (InvalidDataException exception)
            {
                return work.Skipped(PageSkip.Unsupported, $"omitida página {exdPath}: {exception.Message}");
            }

            // SeString gate. The source is the game's own text, so it is only known here: a listed
            // row whose target is not payload-compatible with the column it translates is left
            // out, and the rest of the page is packaged. A few bad corpus rows must not abort it.
            var unsafeRows = new List<(uint RowId, StringReplacement Replacement, SeStringCompatibilityReport Report)>();
            foreach (var column in broadcastColumns)
            {
                foreach (var replacement in page.Row(column.RowId))
                {
                    if (replacement.Fingerprint == column.Fingerprint
                        && ManifestSeStringGate.Check(column.Source, replacement.Target) is { } report)
                    {
                        unsafeRows.Add((column.RowId, replacement, report));
                    }
                }
            }

            // A write into a blank column has no game text to compare: its target stands alone.
            foreach (var (rowId, replacements) in page.ToReplacements())
            {
                foreach (var replacement in replacements)
                {
                    if (replacement.HasEmptySource
                        && ManifestSeStringGate.Check(string.Empty, replacement.Target) is { } report)
                    {
                        unsafeRows.Add((rowId, replacement, report));
                    }
                }
            }

            foreach (var (rowId, replacement, report) in unsafeRows)
            {
                // The same text in two columns reports the row twice; it is left out once.
                if (page.Remove(rowId, replacement))
                {
                    work.UnsafeEntries++;
                    var label = $"{page.Sheet}/{rowId}{(replacement.Field is null ? string.Empty : $".{replacement.Field}")}";
                    Conflict($"omitida fila insegura: {ManifestSeStringGate.Describe(label, report)}");
                }
            }

            var broadcasted = 0;
            var payloadBroadcasted = 0;
            var otherPageBroadcasted = 0;
            foreach (var column in broadcastColumns)
            {
                var decision = BroadcastPlanner.Decide(broadcast, page.Sheet, column);
                if (decision is null)
                {
                    continue;
                }

                if (page.Add(
                        column.RowId,
                        new StringReplacement(column.Fingerprint, decision.Target, decision.ReplacementField),
                        Conflict))
                {
                    broadcasted++;
                }
            }

            // Payload-bearing duplicates are broadcast by raw byte identity, never through the
            // sheet-wide catalog: every base row byte-identical to an explicitly-translated payload
            // row receives that row's reviewed replacement. This closes the gap that left duplicate
            // payload rows (e.g. Addon 196, a byte-identical twin of the translated row 111)
            // showing vanilla English. A twin on another page of the sheet counts too, through
            // the sheet's signatures, whenever this page has no twin of its own.
            foreach (var sibling in BroadcastPlanner.PlanPayloadSiblings(
                         broadcastColumns,
                         page.ToReplacements(),
                         sheetSignatures))
            {
                if (page.Add(sibling.RowId, sibling.Replacement, Conflict))
                {
                    broadcasted++;
                    payloadBroadcasted++;
                    if (sibling.FromOtherPage)
                    {
                        otherPageBroadcasted++;
                    }
                }
            }

            if (broadcasted > 0)
            {
                var otherPages = otherPageBroadcasted > 0 ? $", {otherPageBroadcasted} de otras páginas" : string.Empty;
                Debug(
                    $"broadcast {exdPath}: +{broadcasted} duplicados ({payloadBroadcasted} payload-safe{otherPages})",
                    broadcasted);
            }

            var fieldAliasBroadcasted = 0;
            foreach (var decision in FieldAliasPlanner.Decide(
                         page.Sheet,
                         broadcastColumns,
                         page.ToReplacements()))
            {
                if (page.Add(
                        decision.RowId,
                        new StringReplacement(decision.Fingerprint, decision.Target, decision.ReplacementField),
                        Conflict))
                {
                    fieldAliasBroadcasted++;
                }
            }

            if (fieldAliasBroadcasted > 0)
            {
                Debug(
                    $"field-alias {exdPath}: +{fieldAliasBroadcasted} alias de campo",
                    fieldAliasBroadcasted);
            }

            ExdPatchResult result;
            try
            {
                result = ExdPatcher.Patch(
                    raw,
                    layout.FixedDataSize,
                    layout.StringColumnOffsets,
                    page.ToReplacements(),
                    fieldNames);
            }
            catch (InvalidDataException exception)
            {
                return work.Skipped(PageSkip.Unsupported, $"omitida página {exdPath}: {exception.Message}");
            }

            // The game trusts these offsets blindly. A page that does not hang together is
            // left in English rather than handed to the client.
            if (ExdPage.FindStructuralProblem(result.Bytes) is { } structuralProblem)
            {
                return work.Skipped(PageSkip.Unsupported,
                    $"omitida página {exdPath}: el resultado no es coherente ({structuralProblem})");
            }

            work.Result = result;
        }
        catch (Exception exception)
        {
            work.Failure = ExceptionDispatchInfo.Capture(exception);
        }
        finally
        {
            work.Raw = null;
        }

        return work;
    }

    private static BroadcastCatalog BuildBroadcastCatalog(
        IReadOnlyList<TranslationEntry> entries, IReadOnlySet<string> statuses)
    {
        var broadcast = new BroadcastCatalog();
        foreach (var entry in entries)
        {
            if (!PackageableEntry.IsPackageable(entry, statuses))
            {
                broadcast.AddNotPackaged(entry);
                continue;
            }

            broadcast.Add(entry);
        }

        return broadcast;
    }

    private static IReadOnlyList<BroadcastColumn> ReadBroadcastColumns(
        byte[] raw,
        int fixedDataSize,
        IReadOnlyList<int> stringColumnOffsets,
        IReadOnlyList<string> fieldNames,
        out int unreadable)
    {
        unreadable = 0;
        var columns = new List<BroadcastColumn>();
        foreach (var (rowId, ordinal, rawString) in ExdRowReader.ReadRawStrings(raw, fixedDataSize, stringColumnOffsets))
        {
            var source = SeStringTokenizer.TokenizeRawText(rawString);
            if (string.IsNullOrEmpty(source))
            {
                continue;
            }

            var field = ordinal < fieldNames.Count ? fieldNames[ordinal] : string.Empty;
            // The raw signature only identifies payload-bearing duplicates; plain rows match by text.
            var hasPayload = SeStringCompatibilityValidator.HasPayloads(source);
            if (hasPayload)
            {
                // The corpus fingerprints the run-aware text. Plain text reads the same either way.
                try
                {
                    source = SeStringTreeTokenizer.TokenizeRawText(rawString);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // A payload the tree parser cannot read takes no part in the gate or the
                    // broadcast, rather than failing the whole run.
                    unreadable++;
                    continue;
                }
            }

            columns.Add(new BroadcastColumn(
                rowId,
                field,
                source,
                hasPayload,
                hasPayload ? Convert.ToHexString(SHA256.HashData(rawString)) : string.Empty));
        }

        return columns;
    }

    private static void Increment(Dictionary<string, int> counts, string key)
        => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static string SiblingTemporaryPath(string outputPath)
    {
        var fullOutput = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullOutput)
            ?? throw new IOException($"No se puede determinar el directorio de salida de {outputPath}.");
        Directory.CreateDirectory(directory);
        return Path.Combine(
            directory,
            $".{Path.GetFileName(outputPath)}.{Guid.NewGuid():N}.tmp");
    }

    private static void PromoteVerifiedOutput(string temporaryPath, string outputPath)
    {
        var fullOutput = Path.GetFullPath(outputPath);
        if (File.Exists(fullOutput))
        {
            File.Replace(temporaryPath, fullOutput, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporaryPath, fullOutput);
        }
    }

    private static void PromoteVerifiedTree(string temporaryTree, string treeOutputPath)
    {
        if (Directory.Exists(treeOutputPath) || File.Exists(treeOutputPath))
        {
            throw new IOException($"Ya existe el destino del árbol de mod: {treeOutputPath}");
        }

        var parent = Path.GetDirectoryName(treeOutputPath);
        if (string.IsNullOrWhiteSpace(parent))
        {
            throw new IOException("El destino del árbol de mod no tiene directorio padre.");
        }

        Directory.CreateDirectory(parent);
        Directory.Move(temporaryTree, treeOutputPath);
    }

    private static void DeleteFileBestEffort(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Cleanup must not hide the real pipeline result.
        }
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Cleanup must not hide the real pipeline result.
        }
    }

    private static string CoverageMessage(PatchStatistics statistics)
        => $"Cobertura: {statistics.AppliedWrites} escritura(s), {statistics.RowMisses} miss(es), " +
           $"{statistics.MissingSheets} hoja(s) ausente(s), {statistics.MissingPages} página(s) ausente(s), " +
           $"{statistics.UnresolvedRows} fila(s) fuera de versión, {statistics.UnsupportedPageEntries} entrada(s) " +
           $"en páginas no soportadas y {statistics.UnsafeSeStringEntries} fila(s) SeString omitida(s).";

    private static string PageResultMessage(string sheet, IReadOnlyList<MissedReplacement> missed)
    {
        if (missed.Count == 0)
        {
            return sheet;
        }

        var distinctRowIds = missed
            .Select(miss => miss.RowId)
            .Distinct()
            .OrderBy(rowId => rowId)
            .ToArray();
        var visibleRowIds = string.Join(", ", distinctRowIds.Take(20));
        var remainder = distinctRowIds.Length > 20
            ? $" … y {distinctRowIds.Length - 20} más"
            : string.Empty;
        return $"{sheet}: {missed.Count} miss(es), rowId(s): {visibleRowIds}{remainder}";
    }

    /// <summary>Replacements grouped for one EXD page, deduped per (field, source fingerprint).</summary>
    private sealed class PagePatch(string sheet, string domain)
    {
        private readonly Dictionary<uint, List<StringReplacement>> _rows = new();

        public string Sheet { get; } = sheet;
        public string Domain { get; } = domain;
        public int ManifestEntryCount { get; private set; }

        public bool AddManifest(uint rowId, StringReplacement replacement, Action<string>? onConflict = null)
        {
            ManifestEntryCount++;
            return Add(rowId, replacement, onConflict);
        }

        public bool Add(uint rowId, StringReplacement replacement, Action<string>? onConflict = null)
        {
            if (!_rows.TryGetValue(rowId, out var list))
            {
                list = [];
                _rows[rowId] = list;
            }

            // shortcut: the first of two entries for one row, field and source wins even when the
            // gate later rejects it, which loses the second; keep both until the gate has run if
            // the corpus ever lists a row twice (today it never does).
            var existing = list.FirstOrDefault(item =>
                item.Fingerprint == replacement.Fingerprint
                && string.Equals(item.Field, replacement.Field, StringComparison.Ordinal));
            if (existing is null)
            {
                list.Add(replacement);
                return true;
            }

            if (existing.Target != replacement.Target)
            {
                onConflict?.Invoke(
                    $"conflicto fila {rowId}: la misma fuente (campo '{replacement.Field}') tiene varios destinos, se mantiene '{existing.Target}'");
            }

            return false;
        }

        /// <summary>The replacements gathered for one row; none when the row has no entry.</summary>
        public IReadOnlyList<StringReplacement> Row(uint rowId)
            => _rows.TryGetValue(rowId, out var list) ? list : [];

        public bool Remove(uint rowId, StringReplacement replacement)
        {
            if (!_rows.TryGetValue(rowId, out var list) || !list.Remove(replacement))
            {
                return false;
            }

            // A row left with nothing is unlisted again, so a duplicate's translation can fill it.
            if (list.Count == 0)
            {
                _rows.Remove(rowId);
            }

            return true;
        }

        public IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> ToReplacements()
            => _rows.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<StringReplacement>)pair.Value);
    }

    /// <summary>One page on its way through read -> patch -> collect. Owned by a single thread at
    /// a time; the events it gathers are replayed in page order by the collecting thread.</summary>
    private sealed class PageWork(string exdPath, PagePatch page)
    {
        public string ExdPath { get; } = exdPath;
        public PagePatch Page { get; } = page;
        public List<PipelineEvent> Events { get; } = [];
        public ExdLayout Layout { get; set; }
        public byte[]? Raw { get; set; }
        public IReadOnlyList<string>? FieldNames { get; set; }
        public PageSkip? Skip { get; private set; }
        public string? SkipMessage { get; private set; }
        public bool ReadFailed { get; set; }
        public int UnsafeEntries { get; set; }
        public ExdPatchResult? Result { get; set; }
        public ExceptionDispatchInfo? Failure { get; set; }

        public PageWork Skipped(PageSkip reason, string message)
        {
            Skip = reason;
            SkipMessage = message;
            return this;
        }
    }

    /// <summary>Why a page was left out; each reason has its own counters.</summary>
    private enum PageSkip
    {
        MissingSheet,
        MissingPage,
        Unsupported,
    }

    private sealed class MutableCategoryStatistics
    {
        public int CandidateEntries { get; set; }
        public int AppliedWrites { get; set; }
        public int RowMisses { get; set; }
        public int MissingSheetEntries { get; set; }
        public int MissingPageEntries { get; set; }
        public int UnresolvedRows { get; set; }
        public int UnsafeSeStringEntries { get; set; }
        public int UnsupportedPageEntries { get; set; }
        public int PatchedPages { get; set; }
        public int SkippedPages { get; set; }

        public CategoryPatchStatistics Snapshot()
            => new(
                CandidateEntries,
                AppliedWrites,
                RowMisses,
                MissingSheetEntries,
                MissingPageEntries,
                UnresolvedRows,
                UnsafeSeStringEntries,
                UnsupportedPageEntries,
                PatchedPages,
                SkippedPages);
    }

    /// <summary>
    /// Copies the cached translated textures into the tree. A texture goes in only while the game
    /// still ships the vanilla texture it was made for; after a patch changes that one, ours would
    /// show stale art, so it is left out and the game's own texture stays visible.
    /// </summary>
    private static void AddTextures(
        PatchRequest request,
        IPatchBackend backend,
        PenumbraModTreeWriter writer,
        Action<PipelineComponent, string, PipelineLevel, int?> report)
    {
        if (string.IsNullOrWhiteSpace(request.TextureCachePath))
        {
            return;
        }

        var cache = new TextureCache(request.TextureCachePath);
        var omitted = 0;
        // One decompressor per dictionary: loading a dictionary costs more than reading a texture with it.
        var decompressors = new Dictionary<string, ZstdSharp.Decompressor>(StringComparer.Ordinal);
        try
        {
            foreach (var entry in cache.Entries().OrderBy(entry => entry.Path, StringComparer.Ordinal))
            {
                var vanilla = backend.ReadGameFile(entry.Path);
                if (vanilla is null || Convert.ToHexStringLower(SHA256.HashData(vanilla)) != entry.VanillaSha256)
                {
                    omitted++;
                    report(PipelineComponent.Patcher, $"Textura omitida: el juego ya no trae la original esperada ({entry.Path})", PipelineLevel.Warning, null);
                    continue;
                }

                try
                {
                    var key = entry.Dictionary ?? string.Empty;
                    if (!decompressors.TryGetValue(key, out var decompressor))
                    {
                        decompressor = new ZstdSharp.Decompressor();
                        if (cache.ReadDictionary(entry) is { } dictionary)
                        {
                            decompressor.LoadDictionary(dictionary);
                        }

                        decompressors[key] = decompressor;
                    }

                    writer.AddTexture(entry.Path, decompressor.Unwrap(File.ReadAllBytes(cache.FilePath(entry.Path)), TextureCodec.MaxDecompressedBytes).ToArray());
                }
                catch (Exception error) when (error is ZstdSharp.ZstdException or IOException)
                {
                    omitted++;
                    report(PipelineComponent.Patcher, $"Textura omitida: no se pudo leer de la caché ({entry.Path})", PipelineLevel.Warning, null);
                }
            }
        }
        finally
        {
            foreach (var decompressor in decompressors.Values)
            {
                decompressor.Dispose();
            }
        }

        report(
            PipelineComponent.Packager,
            omitted == 0 ? "Texturas traducidas incluidas" : $"Texturas traducidas incluidas ({omitted} omitidas)",
            omitted == 0 ? PipelineLevel.Ok : PipelineLevel.Warning,
            writer.TextureCount);
    }
}
