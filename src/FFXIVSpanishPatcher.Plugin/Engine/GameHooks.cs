using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.Excel;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Hooks on a row's life: when the game stores it and when it frees it. Nothing here runs when the
/// game reads a text. Addresses and layouts are in <see cref="GameCode"/>.
/// </summary>
internal sealed unsafe partial class GameHooks : IGameHeap, IDisposable
{
    private delegate byte StoreRowDelegate(nint resolver, uint* descriptor, nint row);

    private delegate void ClearDelegate(nint row);

    private delegate void SetTextDelegate(AtkTextNode* node, byte* text);

    private sealed record KnownSheet(byte[] Name, SpanishTextFile.Sheet? Texts, ushort[] Columns, bool Preferred);

    private readonly IPluginLog _log;
    private readonly SpanishTextFile _texts;
    private readonly nint* _allocator;
    private readonly nint _storeTable;
    private readonly nint _storeRing;
    private readonly Hook<StoreRowDelegate> _storeTableHook;
    private readonly Hook<StoreRowDelegate> _storeRingHook;
    private readonly Hook<ClearDelegate> _clearHook;
    private readonly Hook<SetTextDelegate> _setTextHook;
    private long _setTextTicks;
    private readonly Dictionary<nint, KnownSheet> _sheets = [];
    private readonly HashSet<int> _threads = [];
    private readonly Lock _sheetLock = new();
    private long _storeTicks;

    /// <summary>Throws without having changed anything when the game does not look as expected.</summary>
    public GameHooks(ISigScanner scanner, IGameInteropProvider interop, IPluginLog log, SpanishTextFile texts, GameTexts game)
    {
        _log = log;
        _texts = texts;
        Game = game;
        Rows = new RowStore(this);
        _storeTable = GameCode.Single(scanner, GameCode.StoreTable, "table StoreRow");
        _storeRing = GameCode.Single(scanner, GameCode.StoreRing, "ring StoreRow");
        var clear = GameCode.Single(scanner, GameCode.Clear, "ExcelRow.Clear");
        var setText = AtkTextNode.Addresses.SetText.Value;
        if (setText == 0)
        {
            throw new InvalidOperationException("FFXIVClientStructs did not find AtkTextNode.SetText.");
        }

        var setupText = AtkUldManager.Addresses.SetupText.Value;
        if (setupText == 0 || GameCode.ReadLabelCall(new ReadOnlySpan<byte>((void*)setupText, GameCode.Window)) is not { } label)
        {
            throw new InvalidOperationException("AtkUldManager.SetupText no longer looks labels up as expected.");
        }

        Label = (delegate* unmanaged<nint, uint, int, byte*>)(setupText + label);

        if (GameCode.ReadAllocatorLoad(new ReadOnlySpan<byte>((void*)clear, GameCode.Window)) is not { } at)
        {
            throw new InvalidOperationException("ExcelRow.Clear no longer frees the row as expected.");
        }

        var load = (byte*)clear + at;
        _allocator = (nint*)(load + 7 + *(int*)(load + 3));
        _table = GameCode.ReadTableLayout(new ReadOnlySpan<byte>((void*)_storeTable, GameCode.Window));
        if (_table is null)
        {
            log.Warning("Table StoreRow changed shape: rows loaded before the plugin in those sheets stay untranslated until the game loads them again.");
        }

        _sheetList = scanner.ScanAllText(GameCode.SheetList) is [var sheetList]
            ? GameCode.ReadSheetListLayout(new ReadOnlySpan<byte>((void*)sheetList, GameCode.Window))
            : null;
        if (_sheetList is null)
        {
            log.Warning("The loaded sheets list changed shape: rows loaded before the plugin stay untranslated until the game loads them again.");
        }

        _storeTableHook = interop.HookFromAddress<StoreRowDelegate>(_storeTable, StoreTable);
        _storeRingHook = interop.HookFromAddress<StoreRowDelegate>(_storeRing, StoreRing);
        _clearHook = interop.HookFromAddress<ClearDelegate>(clear, Clear);
        _setTextHook = interop.HookFromAddress<SetTextDelegate>(setText, SetText);

        // Without these two the game is still translated: only the key reaches fewer texts.
        try
        {
            _macroHook = interop.HookFromAddress<MacroDelegate>(GameCode.Single(scanner, GameCode.Macro, "macro formatting"), Macro);
        }
        catch (Exception exception)
        {
            ComposeFailure = exception.Message;
            log.Warning($"Composed texts will not switch with the key: {exception.Message}");
        }

        try
        {
            _objectName = (delegate* unmanaged<int, uint, uint, uint, byte*>)GameCode.Single(scanner, GameCode.ObjectName, "object name");
        }
        catch (Exception exception)
        {
            NamesFailure = exception.Message;
            log.Warning($"Character names will not switch with the key: {exception.Message}");
        }
    }

    /// <inheritdoc cref="SpanishTextFile.UsuallyUnchanged"/>
    public bool UsuallyUnchanged(ReadOnlySpan<byte> text) => _texts.UsuallyUnchanged(text);

    /// <summary>The other language of a composed text, or of a cell whose row the game already freed.</summary>
    public byte[]? Paired(ReadOnlySpan<byte> text, bool toOriginal)
        => toOriginal && UsuallyUnchanged(text) ? null : Composed.Find(text, toOriginal) ?? Rows.Retired.Find(text, toOriginal) ?? (toOriginal ? Game.Original(text) : null);

    /// <summary>Every translated cell with its original from the game's data files, for rows the game is not holding.</summary>
    public GameTexts Game { get; }

    /// <summary>The text each node was given, and by which game function.</summary>
    public GivenTexts Given { get; } = new();

    /// <summary>SetText calls since the counter was last read, and what recording them cost.</summary>
    public int SetTextCalls;

    public TimeSpan SetTextTime => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _setTextTicks));

    public string? SetTextFailure { get; private set; }

    public RowStore Rows { get; }

    /// <summary>The game's lookup of a window's fixed label: text module, TextId, SheetType.</summary>
    public delegate* unmanaged<nint, uint, int, byte*> Label { get; }

    public int StoredRows { get; private set; }

    public TimeSpan StoreTime => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _storeTicks));

    /// <summary>Threads seen storing rows: more than one means the lock is doing real work.</summary>
    public int StoreThreads { get { lock (_sheetLock) { return _threads.Count; } } }

    /// <summary>Texts the game composed, each with the same composition in the other language.</summary>
    public ComposedTexts Composed { get; } = new();

    public string? Failure { get; private set; }

    public void Enable()
    {
        // Clear first: a row must never be adopted without its release being watched.
        _clearHook.Enable();
        _storeTableHook.Enable();
        _storeRingHook.Enable();
        _macroHook?.Enable();
        _setTextHook.Enable();
    }

    public nint Allocate(int size)
    {
        var environment = *_allocator;
        return ((delegate* unmanaged<nint, nint, nint, nint>)(*(nint**)environment)[GameCode.AllocateSlot])(environment, size, 0);
    }

    public void Free(nint block)
    {
        var environment = *_allocator;
        ((delegate* unmanaged<nint, nint, void>)(*(nint**)environment)[GameCode.FreeSlot])(environment, block);
    }

    // The game's own calls are checked fully until this many have passed: by then the hooks and the
    // row layout are known to match, and later calls only get the cheap checks.
    private const int CheckedCalls = 256;
    private int _checkedCalls;

    // The game stores and frees rows on any thread: a call may still be in here when Dispose removes the
    // hooks. OriginalDisposeSafe still reaches the game's function then, where Original would throw into it.
    private byte StoreTable(nint resolver, uint* descriptor, nint row)
    {
        Prepare(descriptor, row);
        return _storeTableHook.OriginalDisposeSafe(resolver, descriptor, row);
    }

    private byte StoreRing(nint resolver, uint* descriptor, nint row)
    {
        Prepare(descriptor, row);
        return _storeRingHook.OriginalDisposeSafe(resolver, descriptor, row);
    }

    private void Prepare(uint* descriptor, nint row)
    {
        if (Failure is not null || row == 0 || !_texts.TryRead())
        {
            return;
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            StoredRows++;
            if (_checkedCalls < CheckedCalls && Interlocked.Increment(ref _checkedCalls) <= CheckedCalls
                && (!SafeMemory.Readable(row, sizeof(ExcelRow)) || !SafeMemory.Readable((nint)descriptor, 8)
                    || ((byte*)((ExcelRow*)row)->Sheet is var sheet && sheet != null && !SafeMemory.IsSheet(sheet))))
            {
                LayoutChanged("the row the game stores is not shaped as expected");
                return;
            }

            if (!Rows.Contains(row))
            {
                Adopt(descriptor, row, releaseOld: true);
            }
        }
        catch (Exception exception)
        {
            // An exception must not cross into the game. The row keeps the text it came with.
            Failure = exception.Message;
            _log.Error(exception, "No longer translating new rows.");
        }
        finally
        {
            _texts.EndRead();
        }

        Interlocked.Add(ref _storeTicks, Stopwatch.GetTimestamp() - started);
    }

    // Why the last Adopt left its row as it was, for the report of the rows loaded before the hooks.
    private string _skipped = "";

    private bool Adopt(uint* descriptor, nint row, bool releaseOld)
    {
        var sheet = ((ExcelRow*)row)->Sheet;
        // Bit 0 marks a row without data. Subrow sheets and other languages are not translated.
        var data = (nint)((ExcelRow*)row)->Data;
        if ((data & 1) != 0 || data == 0 || sheet == null)
        {
            _skipped = "no data";
            return false;
        }

        if (((ExcelRowDescriptor*)descriptor)->SubRowCount != 0)
        {
            _skipped = "subrows";
            return false;
        }

        // Parse_v3 handles every version above 2.
        if (sheet->Version < 3)
        {
            _skipped = "old version";
            return false;
        }

        // Language 0 is a sheet with no language; any other must be the game's, which the cache replaces.
        if ((int)sheet->Language != 0 && (int)sheet->Language != (int)Game.Language)
        {
            _skipped = $"language {(int)sheet->Language}";
            return false;
        }

        KnownSheet known;
        lock (_sheetLock)
        {
            _threads.Add(Environment.CurrentManagedThreadId);
            var name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(sheet->SheetNameVar.SheetNamePtr.Value);
            // The game may free a sheet and reuse its address, so the name is checked every time.
            if (!_sheets.TryGetValue((nint)sheet, out known!) || !name.SequenceEqual(known.Name))
            {
                var texts = _texts.Find(Encoding.UTF8.GetString(name).ToLowerInvariant());
                var columns = new List<ushort>();
                foreach (var column in sheet->ColumnDefinitionSpan)
                {
                    if (*(ushort*)&column == 0)
                    {
                        columns.Add(column.Offset);
                    }
                }

                _sheets[(nint)sheet] = known = new KnownSheet(name.ToArray(), texts, [.. columns], name.SequenceEqual("Addon"u8));
            }
        }

        if (known.Texts is not { } translated)
        {
            _skipped = "sheet not in cache";
            return false;
        }

        if (!translated.TryGet(*descriptor, out var cells))
        {
            _skipped = "row not in cache";
            return false;
        }

        _skipped = "cells already Spanish or no room";
        return Rows.Adopt(row, (int)sheet->DataOffset, known.Columns, translated, cells, releaseOld, known.Preferred);
    }

    private void Clear(nint row)
    {
        try
        {
            if (((nint)((ExcelRow*)row)->Data & 1) == 0)
            {
                Rows.Forget(row);
            }
        }
        catch (Exception exception)
        {
            // An exception must not cross into the game, which still has to free the row.
            Failure = exception.Message;
            _log.Error(exception, "No longer translating rows.");
        }

        _clearHook.OriginalDisposeSafe(row);
    }

    /// <summary>
    /// While the key is held, the texts asked on the press. A window that writes again a text it had
    /// cached gets the original at once; changed a frame later, it flickered.
    /// </summary>
    public TextQuery? Held { get; set; }

    /// <summary>Set around the plugin's own writes: the hook leaves them alone.</summary>
    [ThreadStatic]
    internal static bool OwnWrite;

    /// <summary>Notes what the node was given; the text goes through unchanged unless the key is held.</summary>
    private void SetText(AtkTextNode* node, byte* text)
    {
        _setTextHook.Original(node, text);
        if (node == null || text == null || SetTextFailure is not null || OwnWrite)
        {
            return;
        }

        var started = Stopwatch.GetTimestamp();
        SetTextCalls++;
        try
        {
            var given = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text);
            if (Held is { } held && given.Length > 0
                && ((held.MayContain(RowStore.Hash(given)) ? held.Find(given, (nint)text, out _) : null) ?? Paired(given, toOriginal: true)) is { } original
                && !given.SequenceEqual(original.AsSpan(0, original.Length - 1)))
            {
                // This overload leaves the node pointing at its own copy, as ScreenRefresher.Write does.
                OwnWrite = true;
                try
                {
                    node->SetText((ReadOnlySpan<byte>)original);
                }
                finally
                {
                    OwnWrite = false;
                }
            }

            Given.Seen((nint)node, text, MemoryMarshal.CreateReadOnlySpanFromNullTerminated(node->NodeText.StringPtr));
        }
        catch (Exception exception)
        {
            // An exception must not cross into the game.
            SetTextFailure = exception.Message;
            _log.Error(exception, "No longer recording the texts each node is given.");
        }

        _setTextTicks += Stopwatch.GetTimestamp() - started;
    }

    /// <summary>Main thread only: gives the game back its own texts before the hooks go away.</summary>
    public void Dispose()
    {
        _setTextHook.Dispose();
        _macroHook?.Dispose();
        _storeTableHook.Dispose();
        _storeRingHook.Dispose();
        Rows.Abandon();
        _clearHook.Dispose();
    }
}
