using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class OrdinalMacroTests
{
    [Fact]
    public void A_target_writes_an_ordinal_as_a_number_also_inside_a_branch()
    {
        byte[] ordinal = [0x02, 0x51, 0x03, 0xE8, 0x03, 0x03];
        byte[] number = [0x02, 0x20, 0x03, 0xE8, 0x03, 0x03];
        byte[] vanilla = [.. ordinal, .. " Ward "u8, 0x02, 0x08, 0x0D, 0xE8, 0x02, 0xFF, 0x07, .. ordinal, 0xFF, 0x01, 0x03];
        var source = SeStringTreeTokenizer.TokenizeRawText(vanilla);
        var target = source.Replace("<Ordinal> Ward", "Barrio <Ordinal>.º").Replace("<Ordinal#2>", "<Ordinal#2>.º");

        Assert.Contains("<Ordinal#2>", source);
        Assert.True(SeStringTree.TryTranslate(vanilla, source, target, out var result, out var reason), reason);
        Assert.Equal([.. "Barrio "u8, .. number, .. ".º "u8, 0x02, 0x08, 0x10, 0xE8, 0x02, 0xFF, 0x0A, .. number, .. ".º"u8, 0xFF, 0x01, 0x03], result);
    }
}
