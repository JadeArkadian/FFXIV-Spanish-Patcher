namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>The part of the pipeline a <see cref="PipelineEvent"/> comes from.</summary>
public enum PipelineComponent
{
    Pipeline,
    Extractor,
    Patcher,
    Packager,
}

/// <summary>How serious a <see cref="PipelineEvent"/> is.</summary>
public enum PipelineLevel
{
    Info,
    Ok,
    Warning,
    Error,
}

/// <summary>
/// A single progress report emitted while the pipeline runs, through
/// <see cref="System.IProgress{T}"/>: the plugin moves its progress bar with it and logs the
/// warnings. <see cref="Count"/> is how many entries or pages the message is about.
/// </summary>
public sealed record PipelineEvent(
    PipelineComponent Component,
    string Message,
    PipelineLevel Level = PipelineLevel.Info,
    int? Count = null);
