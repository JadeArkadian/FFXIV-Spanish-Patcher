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
/// Everything the pipeline needs to build one <c>.pmp</c>. Immutable; the GUI builds it from the
/// game path, the selected categories and the additional options, then hands it to
/// <see cref="PatchPipeline.Run"/>.
/// </summary>
public sealed record PatchRequest
{
    /// <summary>FFXIV install or sqpack path. Null lets the backend auto-detect (XIVLauncher config).</summary>
    public string? GamePath { get; init; }

    /// <summary>
    /// Category domains enabled by default in Penumbra's Multi group. Null enables all ten.
    /// Every packageable entry is always emitted, regardless of this selection. Compared
    /// case-insensitively.
    /// </summary>
    public IReadOnlyCollection<string>? Categories { get; init; }

    /// <summary>Only entries with one of these statuses are packaged. Defaults to
    /// <see cref="PackageableEntry.DefaultStatuses"/> (<c>approved</c> + <c>gold</c>).</summary>
    public IReadOnlySet<string> Statuses { get; init; } = PackageableEntry.DefaultStatuses;

    /// <summary>Output <c>.pmp</c> path.</summary>
    public string OutputPath { get; init; } = DefaultOutputPath();

    /// <summary>
    /// Optional destination for a verified unpacked Penumbra tree. When supplied, the pipeline
    /// promotes that tree instead of creating a <c>.pmp</c>; the destination must not exist.
    /// </summary>
    public string? TreeOutputPath { get; init; }

    /// <summary>
    /// Directory of a complete <see cref="TextureCache"/>. When set, its translated textures go
    /// into the mod as their own option group; null leaves textures out.
    /// </summary>
    public string? TextureCachePath { get; init; }

    /// <summary>Staging directory for the package tree (wiped and rebuilt each run).</summary>
    public string StagingPath { get; init; } = Path.Combine("artifacts", "pmp-staging");

    /// <summary>Contamination guard threshold (0..1): abort if the content-match rate falls below it.</summary>
    public double MinMatchRate { get; init; } = 0.5;

    /// <summary>Compatibility policy chosen after the GUI has compared exact version strings.</summary>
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

    /// <summary>Default timestamped output path under <c>artifacts/</c>, matching the mockup naming.</summary>
    public static string DefaultOutputPath()
        => Path.Combine("artifacts", $"FFXIVSpanish-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.pmp");
}

/// <summary>Penumbra mod metadata written to <c>meta.json</c>.</summary>
public sealed record PackageMeta
{
    public string Name { get; init; } = "FFXIV en Español";
    public string Author { get; init; } = "Jade Arkadian";
    public string Description { get; init; } = "Traducción al castellano de FFXIV mediante redirección de archivos EXD para Penumbra.";
    public string Version { get; init; } = "0.0.0";
    public string Website { get; init; } = string.Empty;
}
