namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// Where the pipeline's translations come from: the blob embedded in the plugin
/// (<see cref="EmbeddedTranslationSource"/>) or, in tests, a list in memory.
/// </summary>
public interface ITranslationSource
{
    IReadOnlyList<TranslationEntry> Load();
}

/// <summary>A list already in memory, for tests.</summary>
public sealed class ListTranslationSource(IReadOnlyList<TranslationEntry> entries) : ITranslationSource
{
    private readonly IReadOnlyList<TranslationEntry> _entries = entries;

    public IReadOnlyList<TranslationEntry> Load() => _entries;
}
