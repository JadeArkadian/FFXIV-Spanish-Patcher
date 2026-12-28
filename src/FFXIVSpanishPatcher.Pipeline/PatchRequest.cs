namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// Everything <see cref="PatchPipeline.Run"/> needs to build one tree. Immutable.
/// </summary>
public sealed record PatchRequest
{
    /// <summary>Destination of the patched pages, each at its game path; it must not exist.</summary>
    public required string TreeOutputPath { get; init; }

    /// <summary>Staging directory for the tree (wiped and rebuilt each run).</summary>
    public required string StagingPath { get; init; }

    /// <summary>
    /// Upper bound on the worker threads that validate and patch pages; the pipeline caps it
    /// further where more threads stop helping. A host that shares the machine with something
    /// latency-sensitive (the plugin runs inside the game) lowers it.
    /// </summary>
    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;
}
