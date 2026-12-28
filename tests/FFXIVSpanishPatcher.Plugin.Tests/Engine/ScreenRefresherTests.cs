using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class ScreenRefresherTests
{
    [Theory]
    [InlineData("Que arde III", true)]
    [InlineData("マスクカーニバル：ランク3", true)]
    [InlineData("Ñu", true)]
    [InlineData("12/30", false)]
    [InlineData("：…", false)]
    public void A_text_has_letters_in_any_script(string text, bool expected)
        => Assert.Equal(expected, ScreenRefresher.HasLetters(System.Text.Encoding.UTF8.GetBytes(text)));
}
