using Lumina.Data;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Tests;
using XivSpanish.GameData;
using XivSpanish.Packager;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class TextCacheTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("textcache-").FullName;
    private readonly string _path;

    public TextCacheTests() => _path = TextCache.PathOf(_dir, "a");

    private sealed class OnePage(byte[] page, ExdLayout layout) : IBaseExdSource
    {
        public byte[]? ReadBaseExd(string exdPath) => exdPath == "exd/item_0_en.exd" ? page : null;

        public ExdLayout? ReadStringLayout(string sheet) => sheet == "item" ? layout : null;

        public IReadOnlyList<string> ResolveFieldNames(string sheet, int stringColumnCount) => [];
    }

    /// <summary>One Item page in English and its Spanish copy, as the pipeline's tree would hold them.</summary>
    private void BuildSynthetic(string path, string stamp)
    {
        var english = SyntheticExd.BuildExd([(1u, ["Potion", "Restores HP."]), (2u, ["Ether", "Restores MP."])], 8);
        var target = Path.Combine(_dir, "tree", "files", "exd", "item_0_en.exd");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, SyntheticExd.BuildExd([(1u, ["Poción", "Restaura PV."]), (2u, ["Éter", "Restores MP."])], 8));
        SpanishTextFile.Build(Path.Combine(_dir, "tree"), new OnePage(english, new ExdLayout(8, [0, 4])), stamp, path);
    }

    private static void Truncate(string path, bool half)
    {
        using var file = File.Open(path, FileMode.Open);
        file.SetLength(half ? file.Length / 2 : file.Length - 1);
    }

    [Fact]
    public void Missing_file_opens_null() => Assert.Null(TextCache.TryOpen(Path.Combine(_dir, "no"), "s"));

    [Fact]
    public void Other_stamp_opens_null()
    {
        BuildSynthetic(_path, "a");
        Assert.Null(TextCache.TryOpen(_path, "b"));
    }

    [Fact]
    public void Same_stamp_opens()
    {
        BuildSynthetic(_path, "a");
        using var f = TextCache.TryOpen(_path, "a");
        Assert.NotNull(f);
    }

    [Fact]
    public void Truncated_file_opens_null()
    {
        BuildSynthetic(_path, "a");
        Truncate(_path, half: true);
        Assert.Null(TextCache.TryOpen(_path, "a"));
    }

    [Fact]
    public void File_missing_its_last_byte_opens_null()
    {
        BuildSynthetic(_path, "a");
        Truncate(_path, half: false);
        Assert.Null(TextCache.TryOpen(_path, "a"));
    }

    [Fact]
    public void Empty_file_opens_null()
    {
        File.WriteAllBytes(_path, []);
        Assert.Null(TextCache.TryOpen(_path, "a"));
    }

    [Fact]
    public void Leftover_tmp_is_ignored_and_replaced()
    {
        File.WriteAllText(_path + ".tmp", "basura");
        BuildSynthetic(_path, "a");
        Assert.False(File.Exists(_path + ".tmp"));
    }

    [Fact]
    public void Sheets_carry_their_category()
    {
        BuildSynthetic(_path, "a");
        using var f = TextCache.TryOpen(_path, "a")!;
        Assert.Equal("items", f.Find("Item")!.Domain);
        Assert.Equal(new Dictionary<string, int> { ["items"] = 3 }, f.CountByDomain());
        Assert.Single(f.Sheets);
    }

    /// <summary>«No» is "No" in most cells and "Cancel" in a few: on screen it is nearly always already the original.</summary>
    [Fact]
    public void A_text_the_same_in_both_languages_more_often_than_not_is_known()
    {
        var english = SyntheticExd.BuildExd([(1u, ["No", "No"]), (2u, ["Cancel", "Sword"]), (3u, ["Indoor", "x"]), (4u, ["Interior", "x"]), (5u, ["Arion", "Arions"])], 8);
        var target = Path.Combine(_dir, "tree", "files", "exd", "item_0_en.exd");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, SyntheticExd.BuildExd([(1u, ["No", "No"]), (2u, ["No", "Espada"]), (3u, ["Interior", "x"]), (4u, ["Interior", "x"]), (5u, ["Arion", "Arion"])], 8));
        SpanishTextFile.Build(Path.Combine(_dir, "tree"), new OnePage(english, new ExdLayout(8, [0, 4])), "a", _path);

        using var f = TextCache.TryOpen(_path, "a")!;
        Assert.True(f.UsuallyUnchanged("No"u8));
        Assert.True(f.UsuallyUnchanged("Arion"u8)); // the plural of its own row does not count against it
        Assert.False(f.UsuallyUnchanged("Espada"u8)); // only ever a translation
        Assert.False(f.UsuallyUnchanged("Interior"u8)); // as often one as the other
        Assert.False(f.UsuallyUnchanged("Cancel"u8));
    }

    [Fact]
    public void Stamp_carries_format_plugin_game_and_corpus()
        => Assert.Equal("2|0.7.5|2026.11.25.0000.0000|ABC", TextCache.Stamp("0.7.5", "2026.11.25.0000.0000", "ABC"));

    /// <summary>
    /// Windows does not let an updated client replace the texts another one has open, so each stamp has
    /// its own file. What no client uses any more, half-written files included, goes with the next build.
    /// </summary>
    [Fact]
    public void Each_stamp_has_its_own_file_and_a_build_clears_the_others()
    {
        BuildSynthetic(_path, "a");
        string[] others = [TextCache.PathOf(_dir, "b"), TextCache.PathOf(_dir, "b") + ".tmp", Path.Combine(_dir, "texts.bin")];
        foreach (var other in others)
        {
            File.WriteAllText(other, "old");
        }

        TextCache.Build((Lumina.GameData)null!, _dir, "a", CancellationToken.None);

        Assert.All(others, other => Assert.False(File.Exists(other)));
        Assert.True(File.Exists(_path));
    }

    private sealed class UnreadableGame : IPatchBackendFactory
    {
        public IPatchBackend Open(PatchRequest request) => throw new IOException("The disk is full");
    }

    /// <summary>"GameDataError" alone does not tell a full disk from a broken install.</summary>
    [Fact]
    public void A_failed_run_says_why()
    {
        var pipeline = new PatchPipeline(new ListTranslationSource([]), new UnreadableGame());
        var request = new PatchRequest { TreeOutputPath = Path.Combine(_dir, "tree"), StagingPath = Path.Combine(_dir, "staging") };

        var failure = Assert.Throws<InvalidOperationException>(() => TextCache.Run(pipeline, request, null, CancellationToken.None));

        Assert.Equal("The pipeline ended with GameDataError: The disk is full", failure.Message);
    }

    /// <summary>With no game to read, building again would throw: the texts of the other client have to be used.</summary>
    [Fact]
    public async Task A_second_client_waits_for_the_first_and_uses_its_texts()
    {
        Task second;
        using (new FileStream(Path.Combine(_dir, "texts.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            second = Task.Run(() => TextCache.Build((Lumina.GameData)null!, _dir, "a", CancellationToken.None), TestContext.Current.CancellationToken);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.False(second.IsCompleted);
            BuildSynthetic(_path, "a");
        }

        await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(Directory.Exists(Path.Combine(_dir, "tree"))); // the work folder was not its own to delete
    }

    [Fact]
    public async Task Unloading_ends_the_wait_for_another_client()
    {
        using var other = new FileStream(Path.Combine(_dir, "texts.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var unloading = new CancellationTokenSource(300);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(
            () => TextCache.Build((Lumina.GameData)null!, _dir, "a", unloading.Token), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    /// <summary>Opt-in: needs a local game (FFXIV_GAME_DIR).</summary>
    [Fact]
    public async Task The_plugin_generates_its_own_texts_and_cleans_up()
    {
        var gamePath = Environment.GetEnvironmentVariable("FFXIV_GAME_DIR");
        Assert.SkipWhen(gamePath is null, "FFXIV_GAME_DIR is not set");

        // Two clients of the game that start together share the folder.
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(
            () => TextCache.Build(GameLocator.Open(gamePath), _dir, "real", CancellationToken.None))));

        var path = TextCache.PathOf(_dir, "real");
        Assert.Equal(new[] { path, Path.Combine(_dir, "texts.lock") }.Order(), Directory.EnumerateFileSystemEntries(_dir).Order());
        using var texts = TextCache.TryOpen(path, "real")!;
        Assert.True(texts.CellCount > 500_000);
        Assert.Equal(texts.CellCount, texts.CountByDomain().Values.Sum());
        Assert.Subset(TranslationCategoryCatalog.All.Select(category => category.Domain).ToHashSet(), texts.CountByDomain().Keys.ToHashSet());

        // A label in many sheets still finds the original of its window text, read from the data files.
        var game = new GameTexts(texts, GameLocator.Open(gamePath), Language.English);
        await game.Start();
        Assert.Equal("Cancel\0"u8, game.Original("Cancelar"u8)!);

        // Already the original nearly everywhere: never "Cancel" nor the plural "Fenrirs".
        Assert.Null(game.Original("No"u8));
        Assert.Null(game.Original("Fenrir"u8));
        Assert.Null(game.Original("Arion"u8));
        Assert.Equal("Limsa Lominsa Lower Decks\0"u8, game.Original("Muelles inferiores de Limsa Lominsa"u8)!);
        Assert.Equal("Limsa Lominsa Lower Decks\0"u8, game.OriginalStartingWith("Muelles inferiores de Li"u8)!);
        Assert.Equal("Limsa Lominsa Lower...\0"u8, Naming.Shorten(game.OriginalStartingWith("Muelles inferiores de Li"u8)!, 20));

        // With the game in French, the original is French: the same cache serves every client language.
        var french = new GameTexts(texts, GameLocator.Open(gamePath), Language.French);
        await french.Start();
        Assert.Equal("Annuler\0"u8, french.Original("Cancelar"u8)!);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
