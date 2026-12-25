using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;

namespace FFXIVSpanishPatcher.Tests;

/// <summary>In-memory <see cref="IBaseExdSource"/> over synthetic EXD pages and layouts: lets the
/// pipeline run with no FFXIV install. Field names are left empty so replacements fall back to
/// content matching (the fixtures use empty source-key fields).</summary>
internal sealed class FakeExdSource : IBaseExdSource
{
    private readonly Dictionary<string, byte[]> _pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ExdLayout> _layouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _fieldNames = new(StringComparer.OrdinalIgnoreCase);

    public FakeExdSource AddPage(string exdPath, byte[] bytes)
    {
        _pages[exdPath] = bytes;
        return this;
    }

    public FakeExdSource AddLayout(string sheet, ExdLayout layout)
    {
        _layouts[sheet] = layout;
        return this;
    }

    public FakeExdSource AddFieldNames(string sheet, params string[] fieldNames)
    {
        _fieldNames[sheet] = fieldNames;
        return this;
    }

    /// <summary>The fixtures name each row's page, as the corpus does.</summary>
    public ExdResolution ResolveExd(TranslationSourceKey key)
        => string.IsNullOrWhiteSpace(key.ExdPath) ? ExdResolution.UnresolvedRow() : ExdResolution.Resolved(key.ExdPath);

    public byte[]? ReadBaseExd(string exdPath) => _pages.GetValueOrDefault(exdPath);

    public ExdLayout? ReadStringLayout(string sheet) => _layouts.TryGetValue(sheet, out var layout) ? layout : null;

    public IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount)
        => _fieldNames.GetValueOrDefault(sheet) ?? [];
}
