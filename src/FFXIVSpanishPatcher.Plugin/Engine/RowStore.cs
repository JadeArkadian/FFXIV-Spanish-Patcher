using System.Numerics;
using System.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>The game's own allocator: a row block must come from it, because the game frees it.</summary>
internal interface IGameHeap
{
    nint Allocate(int size);

    void Free(nint block);
}

/// <summary>
/// Holds every loaded row that has a translation. A row's block is replaced by a larger one with both
/// texts, so switching language rewrites one 32-bit value per cell and no text pointer ever dangles.
/// </summary>
internal sealed unsafe class RowStore(IGameHeap heap)
{
    // A string cell holds its text's offset in the low bits and the game's hash of it in the top byte;
    // the row's block must fit the offsets. The game reads 24 bits, but the 8.0 benchmark only 23: no
    // row comes near 8 MB, so 23 are right for both.
    private const int TextOffsetMask = 0x7FFFFF;

    /// <summary>Kept at the end of the row's own block, next to the texts it points to.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Cell
    {
        public int Offset;
        public uint Original;
        public uint Spanish;
        public uint OriginalHash;
        public uint SpanishHash;
    }

    /// <param name="Preferred">From the Addon sheet: wins over other sheets with the same text.</param>
    /// <param name="Sheet">The translated sheet's <see cref="SpanishTextFile.Sheet.Id"/>.</param>
    private readonly record struct Entry(nint Row, nint Data, nint Cells, int Count, bool Preferred, nint Sheet);

    /// <summary>Where a text lives: the row, its cell, and whether the text is that cell's original.</summary>
    private readonly record struct Link(nint Row, int Cell, bool IsOriginal, bool Ambiguous, bool Preferred);

    private readonly Lock _lock = new();
    private HashSet<nint> _inactive = [];
    private readonly Dictionary<nint, int> _index = [];
    private Entry[] _entries = new Entry[1024];

    // Every loaded text, in both languages, by hash: lets a copy of a cell find its counterpart.
    private readonly Dictionary<uint, Link> _texts = [];
    private int _count;

    public bool ShowingOriginal { get; private set; }

    /// <summary>
    /// Both texts of the cells of rows the game freed. A window may keep showing a copy of one, such as
    /// a quest description or a line of dialogue, after the row is gone.
    /// </summary>
    public ComposedTexts Retired { get; } = new(32768);

    public int RowCount => _count;

    public int CellCount { get; private set; }

    /// <summary>Cells whose loaded text was already our translation: the Penumbra mod is active.</summary>
    public int AlreadySpanish { get; private set; }

    public long ExtraBytes { get; private set; }

    public bool Contains(nint row)
    {
        lock (_lock)
        {
            return _index.ContainsKey(row);
        }
    }

    /// <param name="row">The game's ExcelRow: its first field is the pointer to the row block.</param>
    /// <param name="stringColumns">Offset of every text cell of the sheet, translated or not.</param>
    /// <param name="releaseOld">
    /// Only for a row nobody has seen yet. Elsewhere the game may hold pointers into the old block,
    /// which is then left allocated.
    /// </param>
    /// <param name="preferred">
    /// The row is from the sheet of window texts. A short label such as «Diario» is in many sheets with
    /// different originals; on screen it is nearly always this one.
    /// </param>
    public bool Adopt(nint row, int fixedSize, ReadOnlySpan<ushort> stringColumns, SpanishTextFile.Sheet sheet, ReadOnlySpan<SpanishCell> spanish, bool releaseOld, bool preferred = false)
    {
        var data = *(byte**)row;
        var used = fixedSize;
        foreach (var column in stringColumns)
        {
            var text = TextAt(data + column);
            used = Math.Max(used, (int)(text - data) + Length(text) + 1);
        }

        var count = 0;
        var extra = 0;
        foreach (var cell in spanish)
        {
            if (cell.Column + 4 > fixedSize)
            {
                return false;
            }

            if (sheet.Text(cell).SequenceEqual(new ReadOnlySpan<byte>(TextAt(data + cell.Column), Length(TextAt(data + cell.Column)))))
            {
                AlreadySpanish++;
                continue;
            }

            count++;
            extra += cell.Length + 1;
        }

        if (count == 0)
        {
            return false;
        }

        var cellsAt = (used + extra + 3) & ~3;
        var size = cellsAt + (count * sizeof(Cell));
        if (size > TextOffsetMask || (byte*)heap.Allocate(size) is var block && block == null)
        {
            return false;
        }

        Buffer.MemoryCopy(data, block, size, used);
        var cells = (Cell*)(block + cellsAt);
        var position = used;
        lock (_lock)
        {
            var next = cells;
            foreach (var cell in spanish)
            {
                var text = sheet.Text(cell);
                var target = block + cell.Column;
                var original = new ReadOnlySpan<byte>(TextAt(target), Length(TextAt(target)));
                if (text.SequenceEqual(original))
                {
                    continue;
                }

                text.CopyTo(new Span<byte>(block + position, text.Length));
                block[position + text.Length] = 0;
                *next = new Cell
                {
                    Offset = cell.Column,
                    Original = *(uint*)target,
                    Spanish = (uint)(position - cell.Column) | ((uint)GameHash(text) << 24),
                    OriginalHash = Hash(original),
                    SpanishHash = Hash(text),
                };
                if (!ShowingOriginal && !_inactive.Contains(sheet.Id))
                {
                    *(uint*)target = next->Spanish;
                }

                position += text.Length + 1;
                next++;
            }

            if (_count == _entries.Length)
            {
                Array.Resize(ref _entries, _count * 2);
            }

            _entries[_count] = new Entry(row, (nint)block, (nint)cells, count, preferred, sheet.Id);
            _index[row] = _count++;
            for (var i = 0; i < count; i++)
            {
                Register(cells[i].OriginalHash, new Link(row, i, IsOriginal: true, Ambiguous: false, preferred));
                Register(cells[i].SpanishHash, new Link(row, i, IsOriginal: false, Ambiguous: false, preferred));
            }
            CellCount += count;
            ExtraBytes += size - used;
            *(byte**)row = block;
        }

        if (releaseOld)
        {
            heap.Free((nint)data);
        }

        return true;
    }

    /// <summary>Must run before the game frees the row's block.</summary>
    public void Forget(nint row)
    {
        lock (_lock)
        {
            if (!_index.Remove(row, out var position))
            {
                return;
            }

            // Out of the list first: whatever happens below, the store never points at a freed row.
            var entry = _entries[position];
            var last = _entries[--_count];
            if (position != _count)
            {
                _entries[position] = last;
                _index[last.Row] = position;
            }

            CellCount -= entry.Count;
            var forgotten = (Cell*)entry.Cells;
            for (var i = 0; i < entry.Count; i++)
            {
                Unlink(forgotten[i].OriginalHash, row);
                Unlink(forgotten[i].SpanishHash, row);
                if (_inactive.Contains(entry.Sheet))
                {
                    continue;
                }

                var target = (byte*)entry.Data + forgotten[i].Offset;
                Retired.Add(
                    MemoryMarshal.CreateReadOnlySpanFromNullTerminated(target + (forgotten[i].Original & TextOffsetMask)),
                    MemoryMarshal.CreateReadOnlySpanFromNullTerminated(target + (forgotten[i].Spanish & TextOffsetMask)),
                    composedIsOriginal: true);
            }
        }
    }

    /// <summary>
    /// Points every cell at the other language. On the way it answers <paramref name="query"/>: the
    /// texts on screen, in the language being left, and what each one says in the other.
    /// </summary>
    public void Show(bool original, TextQuery? query = null)
    {
        lock (_lock)
        {
            for (var i = 0; i < _count; i++)
            {
                if (Sse.IsSupported && i + 8 < _count)
                {
                    Sse.Prefetch0((void*)_entries[i + 8].Cells);
                }

                ref readonly var entry = ref _entries[i];
                var toOriginal = original || _inactive.Contains(entry.Sheet);
                var cell = (Cell*)entry.Cells;
                for (var end = cell + entry.Count; cell < end; cell++)
                {
                    var target = (byte*)entry.Data + cell->Offset;
                    if (!original && toOriginal && query is not null && query.MayContain(cell->OriginalHash))
                    {
                        // On screen in an inactive category: it stays, whatever an active one says for the same text.
                        var same = target + (cell->Original & TextOffsetMask);
                        query.Offer(cell->OriginalHash, same, same, cell->OriginalHash, entry.Preferred, entry.Sheet);
                    }

                    var (from, to) = toOriginal ? (cell->Spanish, cell->Original) : (cell->Original, cell->Spanish);
                    var (fromHash, toHash) = toOriginal ? (cell->SpanishHash, cell->OriginalHash) : (cell->OriginalHash, cell->SpanishHash);
                    if (query is not null && query.MayContain(fromHash))
                    {
                        query.Offer(fromHash, target + (from & TextOffsetMask), target + (to & TextOffsetMask), toHash, entry.Preferred, entry.Sheet);
                    }

                    *(uint*)target = to;
                }
            }

            ShowingOriginal = original;
        }
    }

    /// <summary>
    /// Sheets whose cells always show the original, also when adopted, until a later call. Takes effect
    /// on the next <see cref="Show"/>.
    /// </summary>
    public void SetInactiveSheets(IReadOnlySet<nint> sheetIds)
    {
        lock (_lock)
        {
            _inactive = [.. sheetIds];
        }
    }

    /// <summary>Leaves the game's rows as it loaded them; the blocks stay valid until the game frees them.</summary>
    public void Abandon()
    {
        Show(original: true);
        lock (_lock)
        {
            _index.Clear();
            _texts.Clear();
            _count = 0;
            CellCount = 0;
        }
    }

    /// <summary>
    /// The other language of a whole cell text, NUL-terminated, or null when the text is no loaded
    /// cell or several cells with it disagree. Works on copies too: it goes by content.
    /// </summary>
    public byte[]? Counterpart(ReadOnlySpan<byte> text, out bool textIsOriginal)
    {
        textIsOriginal = false;
        var hash = Hash(text);
        lock (_lock)
        {
            if (!_texts.TryGetValue(hash, out var link) || link.Ambiguous)
            {
                return null;
            }

            // The original of an inactive category stays: its Spanish is not to be shown.
            if (link.IsOriginal && _inactive.Contains(_entries[_index[link.Row]].Sheet))
            {
                return null;
            }

            Texts(link, out var from, out var to);
            textIsOriginal = link.IsOriginal;
            return MemoryMarshal.CreateReadOnlySpanFromNullTerminated(from).SequenceEqual(text)
                ? new ReadOnlySpan<byte>(to, Length(to) + 1).ToArray()
                : null;
        }
    }

    private void Texts(Link link, out byte* from, out byte* to)
    {
        ref readonly var entry = ref _entries[_index[link.Row]];
        var cell = (Cell*)entry.Cells + link.Cell;
        var target = (byte*)entry.Data + cell->Offset;
        var original = target + (cell->Original & TextOffsetMask);
        var spanish = target + (cell->Spanish & TextOffsetMask);
        from = link.IsOriginal ? original : spanish;
        to = link.IsOriginal ? spanish : original;
    }

    /// <summary>
    /// Same text with a different counterpart, or a hash collision: neither can be trusted, unless only
    /// one of them is from the Addon sheet.
    /// </summary>
    private void Register(uint hash, Link link)
    {
        if (!_texts.TryGetValue(hash, out var known) || (link.Preferred && !known.Preferred))
        {
            // shortcut: a collision with an Addon text also lets the Addon one win; the content check on lookup still guards it.
            _texts[hash] = link;
            return;
        }

        if (known.Ambiguous || (known.Preferred && !link.Preferred))
        {
            return;
        }

        Texts(known, out var knownFrom, out var knownTo);
        Texts(link, out var from, out var to);
        var same = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(knownFrom).SequenceEqual(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(from))
            && MemoryMarshal.CreateReadOnlySpanFromNullTerminated(knownTo).SequenceEqual(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(to));
        if (!same)
        {
            _texts[hash] = known with { Ambiguous = true };
        }
    }

    // shortcut: a text shared by several rows is lost when the row it points to goes away, until another row with it loads.
    private void Unlink(uint hash, nint row)
    {
        if (_texts.TryGetValue(hash, out var link) && link.Row == row)
        {
            _texts.Remove(hash);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte* TextAt(byte* cell) => cell + (*(uint*)cell & TextOffsetMask);

    private static int Length(byte* text) => MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text).Length;

    /// <summary>The 8-bit summary the game keeps in the top byte of a cell.</summary>
    internal static byte GameHash(ReadOnlySpan<byte> text)
    {
        byte hash = 0;
        foreach (var value in text)
        {
            hash = (byte)((hash << 1) ^ value);
        }

        return hash;
    }

    internal static uint Hash(ReadOnlySpan<byte> text)
    {
        var hash = (uint)text.Length;
        while (text.Length >= 8)
        {
            hash = BitOperations.Crc32C(hash, MemoryMarshal.Read<ulong>(text));
            text = text[8..];
        }

        foreach (var value in text)
        {
            hash = BitOperations.Crc32C(hash, value);
        }

        return hash;
    }
}

/// <summary>The distinct texts on screen when the language changes, and the answers found for them.</summary>
internal sealed unsafe class TextQuery
{
    internal sealed class Answer(byte[] text)
    {
        public byte[] Text { get; } = text;

        public byte[]? Other { get; set; }

        public uint OtherHash { get; set; }

        /// <summary>The same text has different counterparts; only a pointer can tell which is meant.</summary>
        public bool Ambiguous { get; set; }

        /// <summary>Taken as already in the other language, unless a pointer tells its cell.</summary>
        public bool Keep { get; init; }

        public Dictionary<nint, byte[]?> ByPointer { get; } = [];

        /// <summary>The counterpart is from the Addon sheet.</summary>
        public bool OtherPreferred { get; set; }

        /// <summary>The sheet of each pointer in <see cref="ByPointer"/> that was found.</summary>
        public Dictionary<nint, nint> SheetByPointer { get; } = [];

        /// <summary>Each different counterpart once per sheet.</summary>
        public List<(uint Hash, byte[] Text, nint Sheet, bool Preferred)> Candidates { get; } = [];
    }

    private readonly Dictionary<uint, Answer> _answers = [];
    private readonly ulong[] _filter = new ulong[1024];

    public int Count => _answers.Count;

    public IEnumerable<Answer> Answers => _answers.Values;

    /// <param name="keep">See <see cref="SpanishTextFile.UsuallyUnchanged"/>.</param>
    public void Ask(ReadOnlySpan<byte> text, nint pointer, bool keep = false)
    {
        var hash = RowStore.Hash(text);
        if (!_answers.TryGetValue(hash, out var answer))
        {
            _answers[hash] = answer = new Answer(text.ToArray()) { Keep = keep };
            _filter[(hash >> 6) & 1023] |= 1UL << (int)(hash & 63);
        }

        answer.ByPointer.TryAdd(pointer, null);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool MayContain(uint hash) => (_filter[(hash >> 6) & 1023] & (1UL << (int)(hash & 63))) != 0;

    public void Offer(uint hash, byte* from, byte* to, uint toHash, bool preferred = false, nint sheet = 0)
    {
        if (!_answers.TryGetValue(hash, out var answer)
            || !MemoryMarshal.CreateReadOnlySpanFromNullTerminated(from).SequenceEqual(answer.Text))
        {
            return;
        }

        if (answer.ByPointer.ContainsKey((nint)from))
        {
            answer.ByPointer[(nint)from] = Copy(to);
            answer.SheetByPointer[(nint)from] = sheet;
        }

        if (!answer.Candidates.Exists(c => c.Hash == toHash && c.Sheet == sheet))
        {
            answer.Candidates.Add((toHash, Copy(to), sheet, preferred));
        }

        if (answer.Other is null || (preferred && !answer.OtherPreferred))
        {
            (answer.Other, answer.OtherHash, answer.OtherPreferred, answer.Ambiguous) = (Copy(to), toHash, preferred, false);
        }
        else if (answer.OtherHash != toHash && preferred == answer.OtherPreferred)
        {
            answer.Ambiguous = true;
        }
    }

    /// <summary>The sheet of the cell the game showed at <paramref name="pointer"/>, or 0 when it is no cell.</summary>
    public nint SheetAt(ReadOnlySpan<byte> text, nint pointer)
        => _answers.TryGetValue(RowStore.Hash(text), out var answer) && text.SequenceEqual(answer.Text)
            && answer.SheetByPointer.TryGetValue(pointer, out var sheet) ? sheet : 0;

    /// <summary>
    /// The one sheet whose loaded cells have this text, or 0 when none or several do, or it is the
    /// Addon sheet: every window has texts of its own from it, so it tells nothing.
    /// </summary>
    public nint OnlySheet(ReadOnlySpan<byte> text)
        => _answers.TryGetValue(RowStore.Hash(text), out var answer) && text.SequenceEqual(answer.Text)
            && answer.Candidates.Count > 0 && !answer.Candidates[0].Preferred
            && answer.Candidates.TrueForAll(c => c.Sheet == answer.Candidates[0].Sheet)
            ? answer.Candidates[0].Sheet : 0;

    /// <summary>
    /// For a text whose cells disagree on its counterpart, the one from the sheet most of its window's
    /// other cells come from (<paramref name="sheetHits"/>: texts per sheet), if at least two do. Null
    /// when they agree, or no sheet of theirs leads.
    /// </summary>
    public byte[]? FindBySheet(ReadOnlySpan<byte> text, IReadOnlyDictionary<nint, int> sheetHits)
    {
        if (!_answers.TryGetValue(RowStore.Hash(text), out var answer) || !text.SequenceEqual(answer.Text)
            || answer.Candidates.TrueForAll(c => c.Hash == answer.Candidates[0].Hash))
        {
            return null;
        }

        (byte[]? Text, uint Hash, int Hits) best = (null, 0, 1);
        var tied = false;
        foreach (var candidate in answer.Candidates)
        {
            var hits = sheetHits.GetValueOrDefault(candidate.Sheet);
            if (hits > best.Hits)
            {
                (best, tied) = ((candidate.Text, candidate.Hash, hits), false);
            }
            else if (hits == best.Hits && best.Text is not null && candidate.Hash != best.Hash)
            {
                tied = true;
            }
        }

        return tied ? null : best.Text;
    }

    /// <summary>Among the counterparts of a text, the one written in capitals; null when none or several are.</summary>
    public byte[]? FindInCapitals(ReadOnlySpan<byte> text)
    {
        if (!_answers.TryGetValue(RowStore.Hash(text), out var answer) || !text.SequenceEqual(answer.Text))
        {
            return null;
        }

        var inCapitals = answer.Candidates
            .Where(candidate => !Encoding.UTF8.GetString(candidate.Text).Any(char.IsLower))
            .DistinctBy(candidate => candidate.Hash)
            .ToList();
        return inCapitals.Count == 1 ? inCapitals[0].Text : null;
    }

    /// <summary>The NUL-terminated counterpart of a text, or null when there is none or it cannot be told apart.</summary>
    public byte[]? Find(ReadOnlySpan<byte> text, nint pointer, out bool ambiguous)
    {
        ambiguous = false;
        if (!_answers.TryGetValue(RowStore.Hash(text), out var answer) || !text.SequenceEqual(answer.Text))
        {
            return null;
        }

        if (answer.ByPointer.GetValueOrDefault(pointer) is { } exact)
        {
            return exact;
        }

        if (answer.Keep)
        {
            return null;
        }

        ambiguous = answer.Ambiguous;
        return ambiguous ? null : answer.Other;
    }

    /// <summary>Keeps the terminator: the game's SetText needs it.</summary>
    private static byte[] Copy(byte* text) => new ReadOnlySpan<byte>(text, MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text).Length + 1).ToArray();
}
