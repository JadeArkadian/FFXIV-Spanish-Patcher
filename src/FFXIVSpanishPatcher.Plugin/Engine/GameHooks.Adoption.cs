using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.Excel;
using FFXIVClientStructs.FFXIV.Component.Excel;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>The rows the game loaded before the hooks existed, adopted a few per frame.</summary>
internal sealed unsafe partial class GameHooks
{
    // Beyond these the memory is not what the layout says: the walk stops instead of reading on.
    private const int MaxListedSheets = 100_000;
    private const uint MaxPageSlots = 0x10000;
    private const int MaxRingRows = 0x100000;

    private const int RowsPerClockCheck = 256;

    // Where the adoption of the rows loaded before the hooks goes on in the next frame: the sheet,
    // and inside a large one its resolver, the next row and what the rows before it showed.
    private int _adoptCursor;

    // What the walk found, for one line in the log once it is done: it adopted nothing without any error.
    private readonly SortedDictionary<string, int> _walkFound = new(StringComparer.Ordinal);

    /// <summary>What the walk of the rows loaded before the hooks found, by kind.</summary>
    public string AdoptionReport => string.Join(", ", _walkFound.Select(found => $"{found.Key}: {found.Value:N0}"));

    private void Found(string what) => _walkFound[what] = _walkFound.GetValueOrDefault(what) + 1;
    private int _adoptedThisPass;
    private byte* _adoptResolver;
    private int _adoptRow;
    private int _adoptSeen;
    private byte* _adoptRowsSheet;

    /// <summary>
    /// Adopts the rows the game loaded before the hooks existed, a few thousand rows per frame so that
    /// no frame stalls: about 120,000 rows took over 100 ms at once, and Action alone 20 ms. Returns the rows
    /// adopted in this call and whether a whole pass found nothing left. Sheets are walked again
    /// from the start until a pass adopts nothing, since the game may reorder its lists between frames.
    /// </summary>
    public (int Adopted, bool Done) AdoptLoadedRows(double budgetMs)
    {
        var framework = Framework.Instance();
        if (framework == null || framework->ExdModule == null || framework->ExdModule->ExcelModule == null)
        {
            Found("no excel module");
            return (0, true);
        }

        if (Failure is not null || _sheetList is not { } layout)
        {
            Found(Failure is not null ? "stopped by a failure" : "sheet list layout not found");
            return (0, true);
        }

        var started = Stopwatch.GetTimestamp();
        var adopted = 0;
        var ordinal = 0;

        // Checked as walked: the layout comes from the code, the memory may still disagree.
        var module = (byte*)framework->ExdModule->ExcelModule;
        if (!SafeMemory.Readable((nint)module + layout.Lists, layout.Buckets * layout.Stride))
        {
            return LayoutChanged("the loaded sheets list is not readable");
        }

        for (var bucket = 0; bucket < layout.Buckets; bucket++)
        {
            var list = module + layout.Lists + (bucket * layout.Stride);
            var sheet = *(ExcelSheet**)(list + layout.First);
            var count = *(int*)(list + layout.Count);
            if (count is < 0 or > MaxListedSheets)
            {
                return LayoutChanged($"sheet list {bucket} with {count} entries");
            }

            for (var left = count; left > 0 && sheet != null; left--, ordinal++)
            {
                if (!SafeMemory.Readable((nint)sheet, sizeof(ExcelSheet)))
                {
                    return LayoutChanged($"sheet list entry {ordinal} not readable");
                }

                var resolver = (byte*)sheet->RowResolver;
                sheet = sheet->Base.Next;
                if (ordinal < _adoptCursor)
                {
                    continue;
                }

                if (_adoptResolver == null)
                {
                    Found("sheets");
                }

                var found = AdoptSheet(resolver, started, budgetMs);
                if (Failure is not null)
                {
                    return (adopted, true);
                }

                adopted += Math.Max(found, 0);
                if (_adoptResolver != null)
                {
                    // Out of time inside this sheet: the next frame goes on from its row.
                    _adoptedThisPass += adopted;
                    return (adopted, false);
                }

                _adoptCursor = ordinal + 1;
                if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > budgetMs)
                {
                    _adoptedThisPass += adopted;
                    return (adopted, false);
                }
            }
        }

        var done = _adoptedThisPass + adopted == 0;
        (_adoptCursor, _adoptedThisPass) = (0, 0);
        return (adopted, done);
    }

    private readonly GameCode.TableLayout? _table;

    private readonly GameCode.SheetListLayout? _sheetList;

    private int AdoptSheet(byte* resolver, long started, double budgetMs)
    {
        // Goes on where the last frame stopped, if this is still that resolver; else from its first row.
        var resumed = resolver == _adoptResolver;
        var start = resumed ? _adoptRow : 0;
        var seen = resumed ? _adoptSeen : 0;
        var rowsSheet = resumed ? _adoptRowsSheet : null;
        _adoptResolver = null;
        if (resolver == null)
        {
            Found("sheets without resolver");
            return 0;
        }

        var index = 0;
        bool OutOfTime(int at, int seen, byte* rowsSheet)
        {
            // Checked every few rows, and never before the first one of this frame, so each frame moves on.
            if (at == start || at % RowsPerClockCheck != 0 || Stopwatch.GetElapsedTime(started).TotalMilliseconds <= budgetMs)
            {
                return false;
            }

            _adoptResolver = resolver;
            _adoptRowsSheet = rowsSheet;
            (_adoptRow, _adoptSeen) = (at, seen);
            return true;
        }

        // The resolver's type is told by its row store function, one of the two hooked: anything else
        // is skipped without writing.
        if (!SafeMemory.Readable((nint)resolver, sizeof(RingBufferExcelPageRowResolver)) || !SafeMemory.Readable(*(nint*)resolver, 4 * sizeof(nint)))
        {
            LayoutChanged("row resolver not readable");
            return 0;
        }

        var adopted = 0;
        var store = (*(nint**)resolver)[3];
        if (store == _storeTable && _table is { } table)
        {
            if (!resumed)
            {
                Found("table resolvers");
            }

            var blocks = *(uint*)(resolver + table.Blocks);
            var pages = *(byte**)(resolver + table.Pages);
            if (blocks > 4096 || (blocks > 0 && !SafeMemory.Readable((nint)pages, (int)blocks * table.PageSize)))
            {
                LayoutChanged($"row table with {blocks} blocks not readable");
                return 0;
            }

            for (var block = 0; block < blocks; block++)
            {
                var page = pages + (block * table.PageSize);
                var slots = *(uint*)(page + table.Used);
                var slotArray = *(byte**)(page + table.Slots);
                if (slots > MaxPageSlots || (slots > 0 && !SafeMemory.Readable((nint)slotArray, (int)slots * GameCode.TableLayout.SlotSize)))
                {
                    LayoutChanged($"row page with {slots} slots not readable");
                    return 0;
                }

                for (var i = 0; i < slots; i++)
                {
                    var at = index++;
                    if (at < start)
                    {
                        continue;
                    }

                    if (OutOfTime(at, seen, rowsSheet))
                    {
                        return adopted;
                    }

                    var slot = slotArray + (i * GameCode.TableLayout.SlotSize);
                    if (AdoptOnce(*(nint*)(slot + table.SlotRow), (uint*)(slot + table.SlotDescriptor), ref rowsSheet, ref seen) is not { } one)
                    {
                        return 0;
                    }

                    adopted += one;
                }
            }
        }
        else if (store == _storeRing)
        {
            if (!resumed)
            {
                Found("ring resolvers");
            }

            var ring = (RingBufferExcelPageRowResolver*)resolver;
            var node = ring->First.Next;
            var count = ring->RowsAllocated;
            if (count > MaxRingRows)
            {
                LayoutChanged($"row ring with {count} nodes");
                return 0;
            }

            for (var left = count; left > 0 && node != null; left--, node = node->LinkedList.Next)
            {
                if (!SafeMemory.Readable((nint)node, sizeof(RingBufferExcelPageRowResolver.RowWrapperList)))
                {
                    LayoutChanged("row ring node not readable");
                    return 0;
                }

                var at = index++;
                if (at < start)
                {
                    continue;
                }

                if (OutOfTime(at, seen, rowsSheet))
                {
                    return adopted;
                }

                if (AdoptOnce((nint)node->RowWrapper.Row, (uint*)&node->RowDescriptor, ref rowsSheet, ref seen) is not { } one)
                {
                    return 0;
                }

                adopted += one;
            }
        }
        else
        {
            Found(store == _storeTable ? "table resolvers without table layout" : "resolvers of another kind");
            return -1;
        }

        return adopted;
    }

    /// <summary>
    /// Adopts a row found by walking the game's lists, after checking it is one: its sheet looks like
    /// a sheet and is the same for every row of the resolver. The first rows of each resolver are also
    /// checked readable, with their data. Null when the layout does not hold (the walk then stops),
    /// else 1 if adopted.
    /// </summary>
    private int? AdoptOnce(nint row, uint* descriptor, ref byte* rowsSheet, ref int seen)
    {
        if (row == 0)
        {
            return 0;
        }

        // shortcut: memory queries are slow under Wine, so only the first rows of each resolver are queried; the layout holds for all or none.
        if (seen++ < 4 && (!SafeMemory.Readable(row, sizeof(ExcelRow)) || !SafeMemory.Readable((nint)((ExcelRow*)row)->Data, 4)))
        {
            LayoutChanged("row or row data not readable");
            return null;
        }

        var sheet = (byte*)((ExcelRow*)row)->Sheet;
        if (rowsSheet == null)
        {
            if (!SafeMemory.IsSheet(sheet))
            {
                LayoutChanged("the row does not point to a sheet");
                return null;
            }

            rowsSheet = sheet;
        }
        else if (sheet != rowsSheet)
        {
            LayoutChanged("rows of one resolver with different sheets");
            return null;
        }

        Found("rows");
        if (Rows.Contains(row))
        {
            Found("rows already translated");
            return 0;
        }

        // shortcut: the old block of an already visible row is leaked, reload the game to get it back.
        if (Adopt(descriptor, row, releaseOld: false))
        {
            return 1;
        }

        Found($"rows skipped, {_skipped}");
        return 0;
    }

    /// <summary>
    /// A hand-written offset no longer matches the game, most likely after a patch: stop translating
    /// rows rather than write where the plugin cannot tell what is there.
    /// </summary>
    private (int, bool) LayoutChanged(string what)
    {
        if (Failure is null)
        {
            Failure = $"Game memory is not shaped as expected ({what}), probably after a patch. No more rows are translated.";
            _log.Warning(Failure);
        }

        return (0, true);
    }
}
