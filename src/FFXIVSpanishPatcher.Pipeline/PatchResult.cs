namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Terminal outcome of a pipeline run.</summary>
public enum PatchOutcome
{
    /// <summary>Pages written, every replacement applied.</summary>
    Ok,

    /// <summary>Pages written, but some replacements were missed (still usable).</summary>
    PackagedWithMisses,

    /// <summary>No translation applies to this game version. Nothing was written.</summary>
    NothingToPackage,

    /// <summary>Base EXD looks contaminated / already translated. Aborted before writing.</summary>
    Contaminated,

    /// <summary>The translations could not be loaded.</summary>
    ValidationFailed,

    /// <summary>No page of the game could be read.</summary>
    GameDataError,

    /// <summary>The pages could not be written or moved to their destination.</summary>
    OutputError,
}

/// <summary>Auditable coverage of one run.</summary>
public sealed record PatchStatistics(
    int CandidateEntries = 0,
    int AppliedWrites = 0,
    int RowMisses = 0,
    int MissingSheets = 0,
    int MissingSheetEntries = 0,
    int MissingPages = 0,
    int MissingPageEntries = 0,
    int UnresolvedRows = 0,
    int UnsafeSeStringEntries = 0,
    int UnsupportedPages = 0,
    int UnsupportedPageEntries = 0,
    int PatchedPages = 0,
    int SkippedPages = 0)
{
    /// <summary>True when the pages cover less than the whole manifest.</summary>
    public bool HasOmissions =>
        RowMisses > 0
        || MissingSheetEntries > 0
        || MissingPageEntries > 0
        || UnresolvedRows > 0
        || UnsafeSeStringEntries > 0
        || UnsupportedPageEntries > 0
        || SkippedPages > 0;

    /// <summary>Entries left in the original, whatever the reason.</summary>
    public int SkippedEntries =>
        RowMisses
        + MissingSheetEntries
        + MissingPageEntries
        + UnresolvedRows
        + UnsafeSeStringEntries
        + UnsupportedPageEntries;
}

/// <summary>Result of <see cref="PatchPipeline.Run"/>.</summary>
public sealed record PatchResult(
    PatchOutcome Outcome,
    string? OutputPath,
    PatchStatistics Statistics)
{
    /// <summary>True when the pages were written and can be used.</summary>
    public bool Success => Outcome is PatchOutcome.Ok or PatchOutcome.PackagedWithMisses;

    public int Pages => Statistics.PatchedPages;
    public int Applied => Statistics.AppliedWrites;
    public int Missed => Statistics.RowMisses;
    public int Skipped => Statistics.SkippedEntries;

    internal static PatchResult Failure(PatchOutcome outcome, PatchStatistics? statistics = null)
        => new(outcome, null, statistics ?? new PatchStatistics());
}
