using System.Text;
using Lumina.Data;
using Lumina.Excel;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Every translated cell by its Spanish text, and the original of that cell, in the game's language, read from its own
/// data files. Answers for a text on screen whose row the game is not holding.
/// </summary>
internal sealed class GameTexts(SpanishTextFile texts, Lumina.GameData game, Language language)
{
    /// <summary>The language the game runs in: the original the key shows.</summary>
    public Language Language { get; } = language;

    // No references, so the garbage collector neither copies nor scans the index: built as
    // hundreds of thousands of small objects it stalled the first presses after loading by up to 34 ms.
    private readonly record struct Location(int Sheet, uint Row, SpanishCell Cell);

    /// <summary>Every cell sorted by the hash of its text, and the short ones sorted by their text.</summary>
    private sealed record Index((string Name, SpanishTextFile.Sheet Texts)[] Sheets, uint[] Hashes, Location[] Locations, Location[] Sorted);

    private readonly Lock _lock = new();
    private readonly Dictionary<(int, uint, ushort), byte[]?> _originals = [];
    private readonly Dictionary<string, ExcelSheet<RawRow>?> _sheets = [];
    private Dictionary<string, string>? _names;
    private volatile Index? _index;

    /// <summary>Builds the index off the main thread; until then nothing is found.</summary>
    public Task Start() => Task.Run(() =>
    {
        var sheets = new List<(string Name, SpanishTextFile.Sheet Texts)>();
        var hashes = new List<uint>();
        var locations = new List<Location>();
        var shortTexts = new List<Location>();
        texts.ForEachCell((name, sheet, row, cell) =>
        {
            // Cells come sheet by sheet.
            if (sheets.Count == 0 || !ReferenceEquals(sheets[^1].Name, name))
            {
                sheets.Add((name, sheet));
            }

            var text = sheet.Text(cell);
            var location = new Location(sheets.Count - 1, row, cell);
            hashes.Add(RowStore.Hash(text));
            locations.Add(location);

            // Short texts without control bytes, to find the one a shortened name starts.
            if (text.Length is > 3 and <= 96 && text.IndexOfAnyInRange((byte)0, (byte)0x1F) < 0)
            {
                shortTexts.Add(location);
            }
        });

        var sheetArray = sheets.ToArray();
        var hashArray = hashes.ToArray();
        var locationArray = locations.ToArray();
        Array.Sort(hashArray, locationArray);

        ReadOnlySpan<byte> TextOf(Location location) => sheetArray[location.Sheet].Texts.Text(location.Cell);
        shortTexts.Sort((a, b) => TextOf(a).SequenceCompareTo(TextOf(b)));
        var sorted = new List<Location>(shortTexts.Count);
        foreach (var location in shortTexts)
        {
            if (sorted.Count == 0 || !TextOf(sorted[^1]).SequenceEqual(TextOf(location)))
            {
                sorted.Add(location);
            }
        }

        _index = new Index(sheetArray, hashArray, locationArray, [.. sorted]);
    });

    private static ReadOnlySpan<byte> Text(Index index, Location location) => index.Sheets[location.Sheet].Texts.Text(location.Cell);

    /// <summary>
    /// The original of the one Spanish text that starts so, NUL-terminated; null if none, or if texts
    /// starting so have different originals.
    /// </summary>
    public byte[]? OriginalStartingWith(ReadOnlySpan<byte> prefix)
    {
        if (_index is not { } index || Encoding.UTF8.GetCharCount(prefix) < 4)
        {
            return null;
        }

        var sorted = index.Sorted;

        // First text not below the prefix.
        int low = 0, high = sorted.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Text(index, sorted[middle]).SequenceCompareTo(prefix) < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        byte[]? chosen = null;
        for (var i = low; i < sorted.Length && i < low + 16 && Text(index, sorted[i]).StartsWith(prefix); i++)
        {
            if (Original(Text(index, sorted[i])) is not { } original)
            {
                continue;
            }

            if (chosen is not null && !Encoding.UTF8.GetString(chosen).Equals(Encoding.UTF8.GetString(original), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            chosen ??= original;
        }

        return chosen;
    }

    /// <summary>
    /// The original of the cells with this Spanish text, NUL-terminated, or null when there is none or
    /// they disagree (unless only one is a window text), or when the text is more often its own original
    /// (<see cref="SpanishTextFile.UsuallyUnchanged"/>). Unless <paramref name="withMacros"/>, also
    /// null when it holds macros only the game can evaluate. With <paramref name="sheet"/>, its cells go
    /// before the window texts.
    /// </summary>
    public byte[]? Original(ReadOnlySpan<byte> spanish, bool withMacros = false, string? sheet = null)
    {
        var found = texts.UsuallyUnchanged(spanish) ? [] : Find(spanish);
        if (found.Length == 0 || _index is not { } index)
        {
            return null;
        }

        // Window texts first; among them, or among the rest, the original most of the cells have.
        // shortcut: a label such as «Cancelar» is "Cancel" in most Addon rows and something else in a few; the majority wins, unverified per window.
        Location[] In(string name) => found.Where(location => index.Sheets[location.Sheet].Name == name).ToArray();
        var candidates = sheet is not null && In(sheet) is { Length: > 0 } own ? own : In("addon") is { Length: > 0 } addon ? addon : found;
        // Two columns of one row may differ only in case («Lower Decks», «lower decks»): one vote, and
        // the variant whose case follows the Spanish text.
        var capital = spanish.Length > 0 && spanish[0] is >= (byte)'A' and <= (byte)'Z' or >= 0xC3;
        // shortcut: a tie goes to the lowest row id, usually the oldest and most shown («Central Shroud» over «Core Shroud»); unverified per window.
        var chosen = candidates.Select(location => (location.Row, Original: OriginalOf(index, location)))
            .Where(candidate => candidate.Original is not null)
            .GroupBy(candidate => Encoding.UTF8.GetString(candidate.Original!).ToLowerInvariant())
            .Select(group => (Original: capital ? group.Select(candidate => candidate.Original!).MaxBy(Capitals)! : group.Select(candidate => candidate.Original!).MinBy(Capitals)!,
                Count: group.Count(), Row: group.Min(candidate => candidate.Row)))
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Row)
            .Select(group => group.Original)
            .FirstOrDefault();

        return chosen is null || withMacros || PlainEnough(chosen) ? chosen : null;
    }

    private static int Capitals(byte[] text) => text.Count(value => value is >= (byte)'A' and <= (byte)'Z');

    private Location[] Find(ReadOnlySpan<byte> spanish)
    {
        if (_index is not { } index)
        {
            return [];
        }

        var hash = RowStore.Hash(spanish);
        var first = index.Hashes.AsSpan().BinarySearch(hash);
        if (first < 0)
        {
            return [];
        }

        while (first > 0 && index.Hashes[first - 1] == hash)
        {
            first--;
        }

        var matching = new List<Location>();
        for (var i = first; i < index.Hashes.Length && index.Hashes[i] == hash; i++)
        {
            if (Text(index, index.Locations[i]).SequenceEqual(spanish))
            {
                matching.Add(index.Locations[i]);
            }
        }

        return [.. matching];
    }

    private byte[]? OriginalOf(Index index, Location location)
    {
        lock (_lock)
        {
            var key = (location.Sheet, location.Row, location.Cell.Column);
            if (!_originals.TryGetValue(key, out var original))
            {
                original = Read(index.Sheets[location.Sheet].Name, location);
                // shortcut: forgets everything when full, enough for what one session shows.
                if (_originals.Count >= 65536)
                {
                    _originals.Clear();
                }

                _originals[key] = original;
            }

            return original;
        }
    }

    private byte[]? Read(string sheetName, Location location)
    {
        try
        {
            if (Sheet(sheetName) is not { } sheet || sheet.GetRowOrDefault(location.Row) is not { } row)
            {
                return null;
            }

            return [.. row.ReadString((nuint)location.Cell.Column).Data.Span, 0];
        }
        catch (Exception)
        {
            // A sheet Lumina cannot read is left to the other ways of finding a text.
            return null;
        }
    }

    private ExcelSheet<RawRow>? Sheet(string name)
    {
        if (_sheets.TryGetValue(name, out var sheet))
        {
            return sheet;
        }

        _names ??= game.Excel.SheetNames.ToDictionary(sheetName => sheetName.ToLowerInvariant(), StringComparer.Ordinal);
        sheet = null;
        if (_names.TryGetValue(name, out var actual))
        {
            try
            {
                sheet = game.Excel.GetSheet<RawRow>(Language, actual);
            }
            catch (Exception)
            {
                sheet = game.Excel.GetSheet<RawRow>(Language.None, actual);
            }
        }

        return _sheets[name] = sheet;
    }

    /// <summary>
    /// Shown as it is, the text must hold no macro that needs the game to evaluate it: only line
    /// breaks, hyphens, colours and icons.
    /// </summary>
    private static bool PlainEnough(ReadOnlySpan<byte> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != 0x02)
            {
                continue;
            }

            if (i + 1 >= text.Length || text[i + 1] is not (0x10 or 0x16 or 0x1F or 0x12 or 0x13 or 0x14 or 0x48 or 0x49 or 0x1A))
            {
                return false;
            }

            i = Wrapping.SkipPayload(text, i);
        }

        return true;
    }
}
