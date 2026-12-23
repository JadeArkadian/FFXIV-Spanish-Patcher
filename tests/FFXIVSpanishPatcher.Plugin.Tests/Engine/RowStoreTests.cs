using System.Text;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Tests;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class RowStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("directo-").FullName;

    private sealed class OnePage(byte[] page, ExdLayout layout) : IBaseExdSource
    {
        public byte[]? ReadBaseExd(string exdPath) => exdPath == "exd/hoja_0_en.exd" ? page : null;

        public ExdLayout? ReadStringLayout(string sheet) => sheet == "hoja" ? layout : null;

        public IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount) => [];
    }

    private static readonly ExdLayout Layout = new(8, [0, 4]);

    private SpanishTextFile Build((uint, string[])[] english, (uint, string[])[] spanish, out byte[] page)
    {
        page = SyntheticExd.BuildExd(english, 8);
        var target = Path.Combine(_directory, "tree", "files", "exd", "hoja_0_en.exd");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, SyntheticExd.BuildExd(spanish, 8));
        var cache = Path.Combine(_directory, "texts.bin");
        SpanishTextFile.Build(Path.Combine(_directory, "tree"), new OnePage(page, Layout), "v1", cache);
        return new SpanishTextFile(cache);
    }

    private static (uint Id, uint Offset)[] Index(byte[] page)
        => [.. Enumerable.Range(0, ExdPage.ReadRowCount(page)).Select(i => ExdPage.ReadIndexEntry(page, i))];

    private static bool Adopt(RowStore rows, SpanishTextFile.Sheet sheet, uint id, nint row, bool preferred = false)
        => sheet.TryGet(id, out var cells) && rows.Adopt(row, Layout.FixedDataSize, [0, 4], sheet, cells, releaseOld: true, preferred);


    /// <summary>The game may still be storing a row on another thread when the translation is turned off.</summary>
    [Fact]
    public void The_file_stays_mapped_until_a_read_in_progress_ends()
    {
        var texts = Build([(1, ["Sword", "Keep"])], [(1, ["Espada", "Keep"])], out _);
        var sheet = texts.Find("hoja")!;
        Assert.True(texts.TryRead());

        // Dispose gives up after a second. Its own thread, and blocking here: on a busy computer a task can
        // resume later than that.
        var disposing = new Thread(texts.Dispose);
        disposing.Start();
        Assert.False(disposing.Join(100));
        Assert.True(sheet.TryGet(1, out var cells));
        Assert.Equal("Espada"u8, sheet.Text(cells[0]));

        texts.EndRead();
        disposing.Join();
        Assert.False(texts.TryRead());
    }

    [Fact]
    public void Switching_changes_only_translated_cells_and_never_dangles()
    {
        using var game = new FakeGame();
        using var texts = Build(
            [(1, ["Sword", "A sword."]), (2, ["Same", "Keep"]), (9, ["Yes", ""])],
            [(1, ["Espada", "Una espada."]), (2, ["Same", "Keep"]), (9, ["Sí", ""])],
            out var page);
        var sheet = texts.Find("hoja")!;
        Assert.Equal(3, texts.CellCount);
        Assert.Equal("v1", texts.Stamp);
        var rows = new RowStore(game);
        var loaded = Index(page).ToDictionary(entry => entry.Id, entry => game.Load(page, entry.Offset, Layout));
        Assert.True(Adopt(rows, sheet, 1, loaded[1]));
        Assert.False(Adopt(rows, sheet, 2, loaded[2]));
        Assert.True(Adopt(rows, sheet, 9, loaded[9]));

        string Text(uint id, int column) => Encoding.UTF8.GetString(FakeGame.Read(loaded[id], column));
        Assert.Equal(("Espada", "Una espada.", "Same", "Sí", ""), (Text(1, 0), Text(1, 4), Text(2, 0), Text(9, 0), Text(9, 4)));
        var kept = FakeGame.Pointer(loaded[1], 0);

        rows.Show(original: true);
        Assert.Equal(("Sword", "A sword.", "Same", "Yes", ""), (Text(1, 0), Text(1, 4), Text(2, 0), Text(9, 0), Text(9, 4)));
        unsafe
        {
            // A pointer taken before switching still reads its text.
            Assert.Equal("Espada", Encoding.UTF8.GetString(System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)kept)));
        }

        // A row loaded while the key is held shows its original, and the translation on release.
        game.Unload(loaded[1], rows);
        loaded[1] = game.Load(page, Index(page)[0].Offset, Layout);
        Assert.True(Adopt(rows, sheet, 1, loaded[1]));
        Assert.Equal("Sword", Text(1, 0));
        rows.Show(original: false);
        Assert.Equal("Espada", Text(1, 0));

        rows.Abandon();
        Assert.Equal("Sword", Text(1, 0));
        foreach (var row in loaded.Values)
        {
            game.Unload(row, rows);
        }

        Assert.Equal(0, game.LiveBlocks);
    }

    [Fact]
    public void Screen_texts_find_their_original_and_ambiguous_ones_need_the_pointer()
    {
        using var game = new FakeGame();
        using var texts = Build(
            [(1, ["Sprint", "x"]), (2, ["Race", "x"]), (3, ["Map", "x"])],
            [(1, ["Carrera", "x"]), (2, ["Carrera", "x"]), (3, ["Mapa", "x"])],
            out var page);
        var rows = new RowStore(game);
        var loaded = Index(page).Select(entry =>
        {
            var row = game.Load(page, entry.Offset, Layout);
            Adopt(rows, texts.Find("hoja")!, entry.Id, row);
            return row;
        }).ToArray();
        var query = new TextQuery();
        var exact = FakeGame.Pointer(loaded[1], 0);
        query.Ask("Carrera"u8, 1);
        query.Ask("Carrera"u8, exact);
        query.Ask("Mapa"u8, 1);
        query.Ask("Otra cosa"u8, 1);
        rows.Show(original: true, query);

        Assert.Equal("Map\0"u8, query.Find("Mapa"u8, 1, out _)!);
        Assert.Equal("Race\0"u8, query.Find("Carrera"u8, exact, out _)!);
        Assert.Null(query.Find("Carrera"u8, 1, out var ambiguous));
        Assert.True(ambiguous);
        Assert.Null(query.Find("Otra cosa"u8, 1, out ambiguous));
        Assert.False(ambiguous);
    }


    [Fact]
    public void A_text_usually_the_same_in_both_languages_stays_unless_the_pointer_tells_its_cell()
    {
        using var game = new FakeGame();
        using var texts = Build([(1, ["No", "No"]), (2, ["Cancel", "x"])], [(1, ["No", "No"]), (2, ["No", "x"])], out var page);
        var rows = new RowStore(game);
        var cancel = game.Load(page, Index(page)[1].Offset, Layout);
        Assert.True(Adopt(rows, texts.Find("hoja")!, 2, cancel));
        var query = new TextQuery();
        var exact = FakeGame.Pointer(cancel, 0);
        query.Ask("No"u8, 1, texts.UsuallyUnchanged("No"u8));
        query.Ask("No"u8, exact, texts.UsuallyUnchanged("No"u8));
        rows.Show(original: true, query);

        Assert.Null(query.Find("No"u8, 1, out var ambiguous));
        Assert.False(ambiguous);
        Assert.Equal("Cancel\0"u8, query.Find("No"u8, exact, out _)!);
    }

    [Fact]
    public void A_copy_of_a_cell_finds_its_counterpart_until_the_row_goes_away()
    {
        using var game = new FakeGame();
        using var texts = Build(
            [(1, ["Sword", "x"]), (2, ["Race", "x"]), (3, ["Sprint", "x"])],
            [(1, ["Espada", "x"]), (2, ["Carrera", "x"]), (3, ["Carrera", "x"])],
            out var page);
        var rows = new RowStore(game);
        var loaded = Index(page).Select(entry =>
        {
            var row = game.Load(page, entry.Offset, Layout);
            Adopt(rows, texts.Find("hoja")!, entry.Id, row);
            return row;
        }).ToArray();

        Assert.Equal("Sword\0"u8, rows.Counterpart("Espada"u8, out var isOriginal)!);
        Assert.False(isOriginal);
        Assert.Equal("Espada\0"u8, rows.Counterpart("Sword"u8, out isOriginal)!);
        Assert.True(isOriginal);
        Assert.Equal("Carrera\0"u8, rows.Counterpart("Race"u8, out _)!);
        Assert.Null(rows.Counterpart("Carrera"u8, out _));
        Assert.Null(rows.Counterpart("Espad"u8, out _));

        game.Unload(loaded[0], rows);
        Assert.Null(rows.Counterpart("Espada"u8, out _));

        // A copy shown after the row is gone still finds its counterpart among the retired cells.
        Assert.Equal("Sword\0"u8, rows.Retired.Find("Espada"u8, toOriginal: true)!);
        Assert.Null(rows.Retired.Find("Espada"u8, toOriginal: false));

        // The same Spanish text with different English is ambiguous, unless one is a window text.
        var preferredRows = new RowStore(game);
        var preferred = Index(page).Select(entry =>
        {
            var row = game.Load(page, entry.Offset, Layout);
            Adopt(preferredRows, texts.Find("hoja")!, entry.Id, row, preferred: entry.Id == 3);
            return row;
        }).ToArray();
        Assert.Equal("Sprint\0"u8, preferredRows.Counterpart("Carrera"u8, out _)!);
        foreach (var row in preferred)
        {
            game.Unload(row, preferredRows);
        }
        foreach (var row in loaded[1..])
        {
            game.Unload(row, rows);
        }
    }


    [Fact]
    public void A_wrapped_text_is_found_without_breaks_and_its_counterpart_wrapped_alike()
    {
        var wrapped = "Uno dos tres\u0002\u0010\u0001\u0003cuatro"u8;
        Assert.Equal("Uno dos trescuatro"u8, Wrapping.Unwrap(wrapped)!);
        Assert.Null(Wrapping.Unwrap("Uno dos"u8));

        var other = Wrapping.Wrap([.. "One two three four five six"u8, 0], "Uno dos tres \u0002\u0010\u0001\u0003cuatro"u8);
        Assert.Equal("One two three \u0002\u0010\u0001\u0003four five six\0"u8, other);

        // A duty description: the cell's own break shows as \r, the window's wrapping as a payload.
        var shown = "Uno dos \u0002\u0010\u0001\u0003tres.\r\rCuatro"u8;
        Assert.Equal("Uno dos tres.\u0002\u0010\u0001\u0003\u0002\u0010\u0001\u0003Cuatro"u8, Wrapping.UnwrapReturns(shown)!);
        var back = Wrapping.Wrap(ComposedTexts.Returns([.. "One two three.\u0002\u0010\u0001\u0003\u0002\u0010\u0001\u0003Four\0"u8]), shown);
        Assert.Equal("One two \u0002\u0010\u0001\u0003three.\r\rFour\0"u8, back);

        // A node that wraps by itself gets no break after a space, however many piled up; its own \r stay.
        var piled = "Uno dos \u0002\u0010\u0001\u0003\u0002\u0010\u0001\u0003tres.\r\rCuatro\u0002\u0010\u0001\u0003cinco\0"u8.ToArray();
        Assert.Equal("Uno dos tres.\r\rCuatro\u0002\u0010\u0001\u0003cinco\0"u8, Wrapping.WithoutSoftBreaks(piled));
    }

    [Fact]
    public void A_capitalized_name_is_found_through_its_lowercase_cell()
    {
        Assert.Equal("engarzador de materia"u8, Naming.Lower("Engarzador de Materia"u8)!);
        Assert.Null(Naming.Lower("engarzador"u8));
        Assert.Null(Naming.Lower("Nv.\u0002\u0010\u0001\u0003 100"u8));
        Assert.Equal("Materia Melder\0"u8, Naming.Capitalize([.. "materia melder"u8, 0]));
        Assert.Equal("Hall of Flames\0"u8, Naming.Capitalize([.. "hall of flames"u8, 0]));
        Assert.Equal("Materia Melder\0"u8, Naming.Capitalize([.. "Materia Melder"u8, 0]));
    }


    /// <summary>Two sheets, so a category can be switched off while the other stays in Spanish.</summary>
    private sealed class TwoSheets(SpanishTextFile texts, FakeGame game, byte[] page)
    {
        public RowStore Rows { get; } = new(game);

        public nint Item { get; } = game.Load(page, Index(page)[0].Offset, Layout);

        public nint Addon { get; } = game.Load(page, Index(page)[0].Offset, Layout);

        public SpanishTextFile.Sheet ItemSheet { get; } = texts.Find("item")!;

        public void AdoptBoth()
        {
            Assert.True(Adopt(Rows, ItemSheet, 1, Item));
            Assert.True(Adopt(Rows, texts.Find("addon")!, 1, Addon));
        }

        public (string Item, string Addon) Shown()
            => (Encoding.UTF8.GetString(FakeGame.Read(Item, 0)), Encoding.UTF8.GetString(FakeGame.Read(Addon, 0)));
    }

    private (SpanishTextFile Texts, byte[] Page) BuildTwoSheets()
    {
        var page = SyntheticExd.BuildExd([(1u, ["Sword", "A sword."])], 8);
        foreach (var sheet in new[] { "item", "addon" })
        {
            var target = Path.Combine(_directory, "tree", "files", "exd", $"{sheet}_0_en.exd");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, SyntheticExd.BuildExd([(1u, ["Espada", "Una espada."])], 8));
        }

        var cache = Path.Combine(_directory, "dos.bin");
        SpanishTextFile.Build(Path.Combine(_directory, "tree"), new Pages(page, Layout), "v1", cache);
        return (new SpanishTextFile(cache), page);
    }

    private sealed class Pages(byte[] page, ExdLayout layout) : IBaseExdSource
    {
        public byte[]? ReadBaseExd(string exdPath) => exdPath is "exd/item_0_en.exd" or "exd/addon_0_en.exd" ? page : null;

        public ExdLayout? ReadStringLayout(string sheet) => sheet is "item" or "addon" ? layout : null;

        public IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount) => [];
    }

    [Fact]
    public void An_inactive_category_stays_original()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.Rows.SetInactiveSheets(new HashSet<nint> { both.ItemSheet.Id });
        both.AdoptBoth();
        Assert.Equal(("Sword", "Espada"), both.Shown());

        both.Rows.Show(false);
        Assert.Equal(("Sword", "Espada"), both.Shown());
        both.Rows.Show(true);
        Assert.Equal(("Sword", "Sword"), both.Shown());
    }

    [Fact]
    public void A_category_changed_while_showing_the_original_applies_on_release()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.AdoptBoth();
        Assert.Equal(("Espada", "Espada"), both.Shown());

        both.Rows.Show(true);
        both.Rows.SetInactiveSheets(new HashSet<nint> { both.ItemSheet.Id });
        both.Rows.Show(false);
        Assert.Equal(("Sword", "Espada"), both.Shown());

        both.Rows.SetInactiveSheets(new HashSet<nint>());
        both.Rows.Show(false);
        Assert.Equal(("Espada", "Espada"), both.Shown());
    }

    [Fact]
    public void Switching_a_category_off_tells_the_screen_its_Spanish_goes_back_to_the_original()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.AdoptBoth();
        both.Rows.SetInactiveSheets(new HashSet<nint> { both.ItemSheet.Id });

        var query = new TextQuery();
        query.Ask("Espada"u8, 0);
        both.Rows.Show(false, query);
        Assert.Equal(("Sword", "Espada"), both.Shown());
        Assert.Equal("Sword\0"u8, query.Answers.Single().Other!);
    }

    [Fact]
    public unsafe void Rows_abandoned_by_a_previous_instance_are_adopted_again()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.AdoptBoth();
        both.Rows.Abandon();
        Assert.Equal(("Sword", "Sword"), both.Shown());

        // The new instance finds the rows in the blocks the old one left, never frees them.
        var again = new RowStore(game);
        Assert.True(again.Adopt(both.Item, Layout.FixedDataSize, [0, 4], both.ItemSheet, Cells(both.ItemSheet), releaseOld: false));
        Assert.True(again.Adopt(both.Addon, Layout.FixedDataSize, [0, 4], texts.Find("addon")!, Cells(texts.Find("addon")!), releaseOld: false));
        again.Show(false);
        Assert.Equal(("Espada", "Espada"), both.Shown());
        again.Show(true);
        Assert.Equal(("Sword", "Sword"), both.Shown());
        foreach (var row in new[] { both.Item, both.Addon })
        {
            foreach (var column in new[] { 0, 4 })
            {
                Assert.InRange(FakeGame.Pointer(row, column) - *(nint*)row, Layout.FixedDataSize, 4096);
            }
        }

        static ReadOnlySpan<SpanishCell> Cells(SpanishTextFile.Sheet sheet) => sheet.TryGet(1, out var cells) ? cells : throw new InvalidOperationException();
    }

    [Fact]
    public void An_inactive_category_never_pairs_its_original_with_the_Spanish()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.Rows.SetInactiveSheets(new HashSet<nint> { both.ItemSheet.Id });
        Assert.True(Adopt(both.Rows, both.ItemSheet, 1, both.Item));

        // Composed again in Spanish, the text would turn Spanish on the next release.
        Assert.Null(both.Rows.Counterpart("Sword"u8, out var _));
        game.Unload(both.Item, both.Rows);
        Assert.Null(both.Rows.Retired.Find("Sword"u8, toOriginal: false));
    }

    [Fact]
    public void An_inactive_original_on_screen_does_not_take_another_sheets_Spanish()
    {
        using var game = new FakeGame();
        var (texts, page) = BuildTwoSheets();
        using var _ = texts;
        var both = new TwoSheets(texts, game, page);
        both.Rows.SetInactiveSheets(new HashSet<nint> { both.ItemSheet.Id });
        both.AdoptBoth();
        var pointer = FakeGame.Pointer(both.Item, 0);
        var query = new TextQuery();
        query.Ask("Sword"u8, pointer);

        both.Rows.Show(original: false, query);

        // Both sheets say «Sword»; only the active one turns Spanish.
        Assert.Equal(("Sword", "Espada"), both.Shown());
        Assert.Equal("Sword\0"u8.ToArray(), query.Find("Sword"u8, pointer, out var ambiguous));
        Assert.False(ambiguous);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
