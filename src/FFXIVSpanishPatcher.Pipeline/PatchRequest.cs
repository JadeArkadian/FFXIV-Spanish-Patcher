using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>How strictly the pipeline treats drift between translation and game data.</summary>
public enum PatchCompatibilityMode
{
    /// <summary>Keep contamination protection strict. Default for matching or unknown versions.</summary>
    Strict,

    /// <summary>
    /// Continue when the selected installation is a different version and readable pages still
    /// contain useful matches. Missing sheets, pages and rows remain visible in the result.
    /// </summary>
    BestEffortVersionMismatch,
}

/// <summary>
/// Everything <see cref="PatchPipeline.Run"/> needs to build one tree. Immutable.
/// </summary>
public sealed record PatchRequest
{
    /// <summary>
    /// Category domains enabled by default in Penumbra's Multi group. Null enables all ten.
    /// Every packageable entry is always emitted, regardless of this selection. Compared
    /// case-insensitively.
    /// </summary>
    public IReadOnlyCollection<string>? Categories { get; init; }

    /// <summary>Only entries with one of these statuses are packaged. Defaults to
    /// <see cref="PackageableEntry.DefaultStatuses"/> (<c>approved</c> + <c>gold</c>).</summary>
    public IReadOnlySet<string> Statuses { get; init; } = PackageableEntry.DefaultStatuses;

    /// <summary>Destination of the verified Penumbra tree; it must not exist.</summary>
    public required string TreeOutputPath { get; init; }

    /// <summary>Staging directory for the tree (wiped and rebuilt each run).</summary>
    public required string StagingPath { get; init; }

    /// <summary>Contamination guard threshold (0..1): abort if the content-match rate falls below it.</summary>
    public double MinMatchRate { get; init; } = 0.5;

    /// <summary>What to do when the game is not the version the translation was made for.</summary>
    public PatchCompatibilityMode CompatibilityMode { get; init; } = PatchCompatibilityMode.Strict;

    /// <summary>
    /// Upper bound on the worker threads that validate and patch pages; the pipeline caps it
    /// further where more threads stop helping. A host that shares the machine with something
    /// latency-sensitive (the plugin runs inside the game) lowers it.
    /// </summary>
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;

    /// <summary>Emit verbose diagnostic events intended for troubleshooting, hidden by default.</summary>
    public bool DebugLogging { get; init; }

    /// <summary>Penumbra <c>meta.json</c> fields.</summary>
    public PackageMeta Meta { get; init; } = new();
}

/// <summary>Penumbra mod metadata written to <c>meta.json</c>.</summary>
public sealed record PackageMeta
{
    public string Name { get; init; } = "FFXIV en Español";
    public string Author { get; init; } = "Jade Arkadian";
    public string Description { get; init; } = "Spanish translation of FFXIV through EXD file redirection for Penumbra.";
    public string Version { get; init; } = "0.0.0";
    public string Website { get; init; } = string.Empty;
}
