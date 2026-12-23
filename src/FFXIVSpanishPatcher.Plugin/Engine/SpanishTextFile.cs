using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;
using XivSpanish.Packager;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>One translated cell: where it sits in the row's fixed data and where its text is.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct SpanishCell(uint TextOffset, ushort Column, ushort Length);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct SpanishRow(uint RowId, uint FirstCell);

/// <summary>
/// Cache with only the cells our translation changes, keyed by sheet and row. Memory-mapped, so a
/// page of it occupies memory only once the game loads the rows it holds.
/// </summary>
internal sealed unsafe partial class SpanishTextFile : IDisposable
{
    private const uint Magic = 0x32505345; // "ESP2"

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly byte* _base;
    private readonly Dictionary<string, Sheet> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<uint> _usuallyUnchanged = [];

    // A read takes microseconds; this only bounds how long a stuck one can hold back the unload.
    private const int ReadersWaitMs = 1000;

    // One for the file itself, until it is disposed, and one for each read in progress.
    private readonly CountdownEvent _readers = new(1);

    /// <summary>Rows are sorted by id and followed by a sentinel, so a row's cells end where the next one's start.</summary>
    internal sealed class Sheet(nint rows, int rowCount, nint cells, nint texts, string domain)
    {
        /// <summary>Tells sheets apart without holding a reference to them.</summary>
        public nint Id => rows;

        /// <summary>Translation category, from the catalog when the file is opened: not stored in it.</summary>
        public string Domain => domain;

        public int CellCount
        {
            get
            {
                var all = new ReadOnlySpan<SpanishRow>((void*)rows, rowCount + 1);
                return (int)(all[rowCount].FirstCell - all[0].FirstCell);
            }
        }

        // The game stores a page's rows in order: the next row is nearly always the one asked for.
        private int _next;

        public bool TryGet(uint rowId, out ReadOnlySpan<SpanishCell> found)
        {
            var all = new ReadOnlySpan<SpanishRow>((void*)rows, rowCount + 1);
            var index = _next;
            if (index >= rowCount || all[index].RowId != rowId)
            {
                int low = 0, high = rowCount - 1;
                while (low <= high)
                {
                    var middle = (low + high) >>> 1;
                    if (all[middle].RowId < rowId) low = middle + 1; else high = middle - 1;
                }

                index = low;
            }

            if (index >= rowCount || all[index].RowId != rowId)
            {
                found = default;
                return false;
            }

            _next = index + 1;
            found = new((SpanishCell*)cells + all[index].FirstCell, (int)(all[index + 1].FirstCell - all[index].FirstCell));
            return true;
        }

        public ReadOnlySpan<byte> Text(SpanishCell cell) => new((byte*)texts + cell.TextOffset, cell.Length);

        /// <summary>Every translated cell of the sheet, with its row id.</summary>
        public void ForEachCell(Action<uint, SpanishCell> visit)
        {
            for (var i = 0; i < rowCount; i++)
            {
                var all = new ReadOnlySpan<SpanishRow>((void*)rows, rowCount + 1);
                var (row, first, end) = (all[i].RowId, all[i].FirstCell, all[i + 1].FirstCell);
                for (var cell = first; cell < end; cell++)
                {
                    visit(row, ((SpanishCell*)cells)[cell]);
                }
            }
        }
    }

    public SpanishTextFile(string path)
    {
        var length = new FileInfo(path).Length;
        _file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _base);
        try
        {
            using var reader = new BinaryReader(new UnmanagedMemoryStream(_base, length));
            if (reader.ReadUInt32() != Magic)
            {
                throw new InvalidDataException("The text cache is not in the expected format.");
            }

            Stamp = reader.ReadString();
            var sheets = reader.ReadInt32();
            CellCount = reader.ReadInt32();
            var rows = _base + reader.ReadInt64();
            var cells = _base + reader.ReadInt64();
            var texts = _base + reader.ReadInt64();
            // A file cut short by a crash or a full disk is never mapped half-way.
            if (reader.ReadInt64() != length)
            {
                throw new InvalidDataException("The text cache is incomplete.");
            }

            for (var i = 0; i < sheets; i++)
            {
                var name = reader.ReadString();
                var first = reader.ReadInt32();
                var count = reader.ReadInt32();
                _sheets.Add(name, new Sheet((nint)(rows + ((long)first * sizeof(SpanishRow))), count, (nint)cells, (nint)texts,
                    TranslationCategoryCatalog.DomainOfSheet(name)));
            }

            for (var left = reader.ReadInt32(); left > 0; left--)
            {
                _usuallyUnchanged.Add(reader.ReadUInt32());
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Game version and corpus the cache was built for.</summary>
    public string Stamp { get; }

    public int CellCount { get; }

    /// <summary>
    /// The Spanish of some cell, but more often a text both languages share: «No» is "Cancel" in a few
    /// cells and "No" in hundreds, «Fenrir» is "Fenrirs" only in the plural. On screen it is taken as
    /// already the original.
    /// </summary>
    public bool UsuallyUnchanged(ReadOnlySpan<byte> text) => _usuallyUnchanged.Contains(RowStore.Hash(text));

    /// <summary>
    /// Asked by the hooks before reading: the game may call them on any thread while the file is being
    /// disposed. When true, the file stays mapped until <see cref="EndRead"/>.
    /// </summary>
    public bool TryRead() => _readers.TryAddCount();

    public void EndRead() => _readers.Signal();

    public Sheet? Find(string sheet) => _sheets.GetValueOrDefault(sheet);

    public IEnumerable<Sheet> Sheets => _sheets.Values;

    /// <summary>Translated cells per category, for the window's counters.</summary>
    public IReadOnlyDictionary<string, int> CountByDomain()
        => _sheets.Values.GroupBy(sheet => sheet.Domain).ToDictionary(group => group.Key, group => group.Sum(sheet => sheet.CellCount));

    /// <summary>Every translated cell of every sheet.</summary>
    public void ForEachCell(Action<string, Sheet, uint, SpanishCell> visit)
    {
        foreach (var (name, sheet) in _sheets)
        {
            sheet.ForEachCell((row, cell) => visit(name, sheet, row, cell));
        }
    }

    /// <summary>Compares every page the pipeline wrote with the game's own page and keeps the changed cells.</summary>
    public static void Build(string treePath, IBaseExdSource game, string stamp, string outputPath)
    {
        var pages = Directory.EnumerateFiles(treePath, "*.exd", SearchOption.AllDirectories)
            .Select(path => (Path: path, Match: PagePattern().Match(path.Replace('\\', '/'))))
            .Where(page => page.Match.Success)
            .GroupBy(page => page.Match.Groups["sheet"].Value.ToLowerInvariant(), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal);
        var sheets = new List<(string Name, int First, int Count)>();
        var rows = new List<SpanishRow>();
        var cells = new List<SpanishCell>();
        var uses = new Dictionary<string, (int Unchanged, int Translated)>(StringComparer.Ordinal);
        var textsPath = outputPath + ".texts";
        try
        {
            using (var texts = new BufferedStream(File.Create(textsPath), 1 << 20))
            {
                foreach (var sheet in pages)
                {
                    var layout = game.ReadStringLayout(sheet.Key)
                        ?? throw new InvalidDataException($"Sheet without a header: {sheet.Key}");
                    var first = rows.Count;
                    foreach (var page in sheet.OrderBy(page => uint.Parse(page.Match.Groups["start"].Value)))
                    {
                        var original = game.ReadBaseExd(page.Match.Groups["game"].Value)
                            ?? throw new InvalidDataException($"Page without an original: {page.Path}");
                        AddPage(original, File.ReadAllBytes(page.Path), layout, rows, cells, texts, uses);
                    }

                    sheets.Add((sheet.Key, first, rows.Count - first));
                    rows.Add(new SpanishRow(uint.MaxValue, (uint)cells.Count));
                }
            }

            uint[] usuallyUnchanged = [.. uses.Where(use => use.Value.Translated > 0 && use.Value.Unchanged > use.Value.Translated)
                .Select(use => RowStore.Hash(Encoding.Latin1.GetBytes(use.Key))).Order()];
            var temporary = outputPath + ".tmp";
            using (var output = File.Create(temporary))
            {
                // The header holds three absolute offsets, so its size is measured with zeros first.
                var header = Header(stamp, sheets, usuallyUnchanged, cells.Count, 0, 0, 0, 0).Length;
                long rowsAt = (header + 15) & ~15;
                var cellsAt = rowsAt + ((long)rows.Count * sizeof(SpanishRow));
                var textsAt = cellsAt + ((long)cells.Count * sizeof(SpanishCell));
                output.Write(Header(stamp, sheets, usuallyUnchanged, cells.Count, rowsAt, cellsAt, textsAt, textsAt + new FileInfo(textsPath).Length));
                output.Position = rowsAt;
                output.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(rows)));
                output.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(cells)));
                using var texts = File.OpenRead(textsPath);
                texts.CopyTo(output);

                // On disk before the rename: after a power cut the file would have its full length and zeros inside.
                output.Flush(flushToDisk: true);
            }

            File.Move(temporary, outputPath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(textsPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Held by an antivirus: the next build deletes it.
            }
        }
    }

    private static byte[] Header(string stamp, List<(string Name, int First, int Count)> sheets, uint[] usuallyUnchanged, int cells, long rowsAt, long cellsAt, long textsAt, long length)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory, Encoding.UTF8);
        writer.Write(Magic);
        writer.Write(stamp);
        writer.Write(sheets.Count);
        writer.Write(cells);
        writer.Write(rowsAt);
        writer.Write(cellsAt);
        writer.Write(textsAt);
        writer.Write(length);
        foreach (var (name, first, count) in sheets)
        {
            writer.Write(name);
            writer.Write(first);
            writer.Write(count);
        }

        writer.Write(usuallyUnchanged.Length);
        foreach (var hash in usuallyUnchanged)
        {
            writer.Write(hash);
        }

        writer.Flush();
        return memory.ToArray();
    }

    private static void AddPage(byte[] original, byte[] spanish, ExdLayout layout, List<SpanishRow> rows, List<SpanishCell> cells, Stream texts,
        Dictionary<string, (int Unchanged, int Translated)> uses)
    {
        var translated = new Dictionary<uint, uint>();
        for (var i = ExdPage.ReadRowCount(spanish) - 1; i >= 0; i--)
        {
            var (id, offset) = ExdPage.ReadIndexEntry(spanish, i);
            translated[id] = offset;
        }

        // Rows of one page may be listed in any order; lookups need them sorted.
        foreach (var (rowId, offset) in Enumerable.Range(0, ExdPage.ReadRowCount(original))
                     .Select(i => ExdPage.ReadIndexEntry(original, i)).OrderBy(entry => entry.RowId))
        {
            if (!translated.TryGetValue(rowId, out var spanishOffset)
                || ExdPage.TryReadRow(original, layout.FixedDataSize, rowId, offset) is not { IsSupported: true } from
                || ExdPage.TryReadRow(spanish, layout.FixedDataSize, rowId, spanishOffset) is not { IsSupported: true } to)
            {
                continue;
            }

            var first = cells.Count;
            foreach (var column in layout.StringColumnOffsets)
            {
                var text = Text(spanish, to, column);
                var unchanged = text.SequenceEqual(Text(original, from, column));

                // Names and labels only: no longer text is shared by both languages and also translates another.
                if (text.Length is > 0 and <= 64)
                {
                    ref var use = ref CollectionsMarshal.GetValueRefOrAddDefault(uses, Encoding.Latin1.GetString(text), out _);
                    use.Translated += unchanged ? 0 : 1;

                    // A plural that becomes the unchanged singular of its row («Arion», "Arions") does not
                    // count against it: the screen shows the singular.
                    use.Unchanged += unchanged || RowKeeps(original, from, spanish, to, layout, text) ? 1 : 0;
                }

                if (unchanged)
                {
                    continue;
                }

                cells.Add(new SpanishCell(checked((uint)texts.Position), checked((ushort)column), checked((ushort)text.Length)));
                texts.Write(text);
            }

            if (cells.Count > first)
            {
                rows.Add(new SpanishRow(rowId, (uint)first));
            }
        }
    }

    /// <summary>Whether a cell of the row has this text in both languages.</summary>
    private static bool RowKeeps(byte[] original, ExdRowInfo from, byte[] spanish, ExdRowInfo to, ExdLayout layout, ReadOnlySpan<byte> text)
    {
        foreach (var column in layout.StringColumnOffsets)
        {
            if (text.SequenceEqual(Text(original, from, column)) && text.SequenceEqual(Text(spanish, to, column)))
            {
                return true;
            }
        }

        return false;
    }

    private static ReadOnlySpan<byte> Text(byte[] page, ExdRowInfo row, int column)
        => ExdPage.NulTerminatedSpan(
            page.AsSpan(row.StringStart, row.StringLength),
            (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(row.FixedStart + column, 4)));

    [GeneratedRegex(@"/(?<game>exd/(?<sheet>.+)_(?<start>\d+)(?:_en)?\.exd)$", RegexOptions.IgnoreCase)]
    private static partial Regex PagePattern();

    /// <summary>Waits for the reads in progress: unmapping the file under one of them kills the game.</summary>
    public void Dispose()
    {
        _readers.Signal();
        if (!_readers.Wait(ReadersWaitMs))
        {
            // Left mapped, the file only takes up address space until the game closes.
            return;
        }

        if (_base != null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
        }

        _view.Dispose();
        _file.Dispose();
    }
}
