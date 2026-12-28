using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class IconPriorityTests
{
    [Theory]
    [InlineData("ui/icon/120000/en/120001.tex", 0)]
    [InlineData("ui/icon/120000/en/120199_hr1.tex", 0)]
    [InlineData("ui/icon/120000/en/120201.tex", 4)]
    [InlineData("ui/icon/120000/en/120958_hr1.tex", 4)]
    [InlineData("ui/icon/121000/en/121061_hr1.tex", 0)]
    [InlineData("ui/icon/128000/en/128346.tex", 0)]
    [InlineData("ui/icon/122000/en/122001.tex", 1)]
    [InlineData("ui/icon/124000/en/124959.tex", 1)]
    [InlineData("ui/icon/181000/en/181173_hr1.tex", 2)]
    [InlineData("ui/icon/121000/en/121696.tex", 3)]
    [InlineData("ui/icon/121000/en/121726_hr1.tex", 3)]
    [InlineData("ui/icon/121000/en/121451.tex", 4)]
    [InlineData("ui/icon/128000/en/128351.tex", 4)]
    [InlineData("ui/icon/130000/en/130001.tex", 4)]
    [InlineData("ui/uld/something.tex", 4)]
    public void Ranks_by_what_a_player_sees_first(string path, int rank) => Assert.Equal(rank, IconPriority.Rank(path));
}
