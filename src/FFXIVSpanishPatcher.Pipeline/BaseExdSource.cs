using System.Collections.Concurrent;
using XivSpanish.GameData;

namespace FFXIVSpanishPatcher.Pipeline;

public enum ExdResolutionKind
{
    Resolved,
    MissingSheet,
    UnresolvedRow,
}

public readonly record struct ExdResolution(ExdResolutionKind Kind, string? Path = null)
{
    public static ExdResolution Resolved(string path) => new(ExdResolutionKind.Resolved, path);
    public static ExdResolution MissingSheet() => new(ExdResolutionKind.MissingSheet);
    public static ExdResolution UnresolvedRow() => new(ExdResolutionKind.UnresolvedRow);
}

/// <summary>
/// The game's own EXD pages, before any translation: which one holds a row, its bytes and where its
/// texts are. The plugin reads them from the installed client (<see cref="ClientExdSource"/>);
/// tests supply synthetic pages built in code.
/// </summary>
public interface IBaseExdSource
{
    /// <summary>The page a translation belongs to, or why it has none in this game version.</summary>
    ExdResolution ResolveExd(TranslationSourceKey key);

    /// <summary>Raw bytes of a base EXD page (e.g. <c>exd/addon_0_en.exd</c>), or null if missing.</summary>
    byte[]? ReadBaseExd(string exdPath);

    /// <summary>Fixed row size and String-column offsets for a sheet, or null if missing.</summary>
    ExdLayout? ReadStringLayout(string sheet);

    /// <summary>
    /// Ordered string-column field names for a sheet, where the i-th name belongs to the i-th EXH
    /// String column. The patcher uses these to target a replacement at its exact column by its
    /// source-key <c>Field</c>. Implementations align each generated member to its physical column
    /// when the live client is available (correct even when declaration order is permuted relative
    /// to on-disk offsets, e.g. <c>TextCommand</c>), otherwise fall back to the reflection-only
    /// declaration-order resolution.
    /// </summary>
    IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount);
}

/// <summary>Reads base EXD bytes and layout from the installed FFXIV client via Lumina.</summary>
public sealed class ClientExdSource(ExdResolver resolver) : IBaseExdSource
{
    private readonly ExdResolver _resolver = resolver;

    // A sheet's layout and field names are the same for every one of its pages, and resolving the
    // names walks the sheet through reflection. Kept per instance, so a new run reads them afresh.
    private readonly ConcurrentDictionary<string, ExdLayout?> _layouts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Sheet, int Count), IReadOnlyList<string>> _fieldNames = new();

    /// <summary>The page the key names, or else the one that holds its row.</summary>
    public ExdResolution ResolveExd(TranslationSourceKey key)
    {
        if (!string.IsNullOrWhiteSpace(key.ExdPath))
        {
            return ExdResolution.Resolved(key.ExdPath);
        }

        if (!key.RowId.HasValue)
        {
            return ExdResolution.UnresolvedRow();
        }

        if (_resolver.ReadHeader(key.Sheet) is null)
        {
            return ExdResolution.MissingSheet();
        }

        var location = _resolver.Resolve(key.Sheet, key.RowId.Value, "en");
        return location is null ? ExdResolution.UnresolvedRow() : ExdResolution.Resolved(location.GamePath);
    }

    public byte[]? ReadBaseExd(string exdPath) => _resolver.ReadRawFile(exdPath);

    public ExdLayout? ReadStringLayout(string sheet)
        => _layouts.GetOrAdd(sheet, _resolver.ReadStringLayout);

    // Prefer the offset-correct alignment (uses the open client's typed sheet metadata); fall back
    // to reflection-only declaration order when the alignment cannot be determined unambiguously.
    public IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount)
        => _fieldNames.GetOrAdd(
            (sheet, stringColumnCount),
            key => SheetStringFieldResolver.ResolveByOffset(_resolver.GameData, key.Sheet, key.Count)
                ?? SheetStringFieldResolver.Resolve(key.Sheet, key.Count));
}
