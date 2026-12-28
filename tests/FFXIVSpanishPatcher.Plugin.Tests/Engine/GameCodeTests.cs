using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

/// <summary>Opt-in: needs a local game (FFXIV_GAME_DIR). After a patch it names what to fix before the game is started.</summary>
public sealed class GameCodeTests
{
    [Fact]
    public void Everything_read_from_the_game_code_is_found_in_the_installed_game()
    {
        var gamePath = Environment.GetEnvironmentVariable("FFXIV_GAME_DIR");
        Assert.SkipWhen(gamePath is null, "FFXIV_GAME_DIR is not set");
        var code = File.ReadAllBytes(Path.Combine(gamePath!, "ffxiv_dx11.exe"));

        var missing = GameCode.Functions.Where(function => GameCode.FindOnce(code, function.Signature) is null).Select(function => function.Name).ToList();
        Assert.Empty(missing);

        Span<byte> At(string signature) => code.AsSpan(GameCode.FindOnce(code, signature)!.Value, GameCode.Window);

        // The offsets the plugin used by hand before reading them from the code.
        Assert.Equal(new GameCode.TableLayout(0x18, 0x10, 0x820, 0x10, 0x08, 0x10, 0x08), GameCode.ReadTableLayout(At(GameCode.StoreTable)));
        Assert.Equal(new GameCode.SheetListLayout(0xA0, 32, 0x38, 0x10, 0x30), GameCode.ReadSheetListLayout(At(GameCode.SheetList)));
        Assert.Equal(0x93, GameCode.ReadAllocatorLoad(At(GameCode.Clear)));

        // FFXIVClientStructs' signature for AtkUldManager.SetupText, which the plugin gets from Dalamud.
        var setupText = GameCode.FindOnce(code, "40 56 48 83 EC 20 48 8B 41 10")!.Value;
        var label = setupText + GameCode.ReadLabelCall(At("40 56 48 83 EC 20 48 8B 41 10"))!.Value;
        Assert.Equal((byte)0xCC, code[label - 1]); // the label lookup starts after the previous function's padding
    }
}
