using FFXIVSpanishPatcher.Plugin.Migration;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Migration;

public sealed class PenumbraMigrationTests
{
    private sealed class FakeIpc : IPenumbraMigrationIpc
    {
        public bool Available { get; set; } = true;

        public event Action? Initialized { add { } remove { } }

        public Dictionary<string, string> ModList { get; } = [];

        public Dictionary<string, CategoryOptions?> Options { get; } = [];

        public HashSet<string> FailingDeletes { get; } = [];

        public List<string> Calls { get; } = [];

        public string? ModDirectory() => "/mods";

        public IReadOnlyDictionary<string, string> Mods() => ModList;

        public CategoryOptions? Categories(string modDirectory)
        {
            Calls.Add($"categories {modDirectory}");
            return Options.GetValueOrDefault(modDirectory);
        }

        public bool DeleteMod(string modDirectory, string modName)
        {
            Calls.Add($"delete {modDirectory}");
            return !FailingDeletes.Contains(modDirectory);
        }
    }

    private static PenumbraMigration Migration(FakeIpc ipc, params string[] marked)
        => new(ipc, path => marked.Contains(Path.GetFileName(path)));

    [Fact]
    public void Reads_categories_before_deleting()
    {
        var ipc = new FakeIpc { ModList = { ["FFXIVSpanish"] = "FFXIV en Español" }, Options = { ["FFXIVSpanish"] = new(["Misiones"], []) } };

        Migration(ipc, "FFXIVSpanish").Run();

        Assert.True(ipc.Calls.IndexOf("categories FFXIVSpanish") < ipc.Calls.IndexOf("delete FFXIVSpanish"));
    }

    [Fact]
    public void Deletes_only_marked_mods()
    {
        var ipc = new FakeIpc { ModList = { ["A"] = "A", ["B"] = "B" } };

        var result = Migration(ipc, "A").Run();

        Assert.Contains("delete A", ipc.Calls);
        Assert.DoesNotContain("delete B", ipc.Calls);
        Assert.Equal(1, result!.Deleted);
    }

    [Fact]
    public void Prefers_the_plugin_mod_for_categories()
    {
        var ipc = new FakeIpc
        {
            ModList = { ["Alpha"] = "Alpha", ["FFXIVSpanish"] = "Zeta" },
            Options = { ["Alpha"] = new(["Logros"], []), ["FFXIVSpanish"] = new(["Acciones"], []) },
        };

        var result = Migration(ipc, "Alpha", "FFXIVSpanish").Run();

        Assert.Equal(["acciones"], result!.DisabledTextCategories!);
    }

    [Fact]
    public void Without_the_plugin_mod_the_first_by_name_gives_the_categories()
    {
        var ipc = new FakeIpc
        {
            ModList = { ["X"] = "Zeta", ["Y"] = "Alpha" },
            Options = { ["X"] = new(["Logros"], []), ["Y"] = new(["Acciones"], []) },
        };

        var result = Migration(ipc, "X", "Y").Run();

        Assert.Equal(["acciones"], result!.DisabledTextCategories!);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)] // a mod without textures says nothing about them
    public void Textures_turned_off_in_the_old_mod_stay_off(bool carried, bool enabled, bool off)
    {
        const string categories = "Categorías de traducción", textures = "Texturas", texturesOption = "Texturas traducidas";
        var available = new Dictionary<string, (string[] Options, int Type)> { [categories] = (["Misiones", "Logros"], 1) };
        var current = new Dictionary<string, List<string>> { [categories] = ["Misiones"] };
        if (carried)
        {
            available[textures] = ([texturesOption], 1);
            current[textures] = enabled ? [texturesOption] : [];
        }

        var ipc = new FakeIpc
        {
            ModList = { ["FFXIVSpanish"] = "FFXIV en Español" },
            Options = { ["FFXIVSpanish"] = DalamudPenumbraMigrationIpc.OptionsOf(available, current) },
        };

        var result = Migration(ipc, "FFXIVSpanish").Run()!;

        Assert.Equal(off, result.TexturesOff);
        Assert.Equal(["logros"], result.DisabledTextCategories!);
    }

    [Fact]
    public void A_mod_without_categories_has_no_options()
        => Assert.Null(DalamudPenumbraMigrationIpc.OptionsOf(
            new Dictionary<string, (string[] Options, int Type)>(), new Dictionary<string, List<string>>()));

    [Fact]
    public void No_marked_mods_means_done_with_no_categories()
    {
        var ipc = new FakeIpc { ModList = { ["B"] = "B" } };

        var result = Migration(ipc).Run();

        Assert.Equal(new PenumbraMigrationResult(null, 0, 0), result);
    }

    [Fact]
    public void Unavailable_penumbra_returns_null_and_touches_nothing()
    {
        var ipc = new FakeIpc { Available = false, ModList = { ["A"] = "A" } };

        Assert.Null(Migration(ipc, "A").Run());
        Assert.Empty(ipc.Calls);
    }

    [Fact]
    public void Failed_delete_is_counted_and_others_still_go()
    {
        var ipc = new FakeIpc { ModList = { ["A"] = "A", ["B"] = "B" }, FailingDeletes = { "A" } };

        var result = Migration(ipc, "A", "B").Run();

        Assert.Equal((1, 1), (result!.Deleted, result.Failed));
        Assert.Contains("delete B", ipc.Calls);
    }

    [Fact]
    public void Unreadable_categories_still_delete_the_mods()
    {
        var ipc = new FakeIpc { ModList = { ["FFXIVSpanish"] = "FFXIVSpanish" } };

        var result = Migration(ipc, "FFXIVSpanish").Run();

        Assert.Null(result!.DisabledTextCategories);
        Assert.Equal(1, result.Deleted);
    }
}
