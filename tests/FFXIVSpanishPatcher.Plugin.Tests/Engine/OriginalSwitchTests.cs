using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class OriginalSwitchTests
{
    [Fact]
    public void Hold_shows_original_while_down()
    {
        var s = new OriginalSwitch();
        Assert.True(s.Update(true, true));
        Assert.False(s.Update(false, true));
    }

    [Fact]
    public void Hold_releases_when_focus_is_lost()
    {
        var s = new OriginalSwitch();
        s.Update(true, true);
        Assert.False(s.Update(true, false));
    }

    [Fact]
    public void Toggle_flips_once_per_press()
    {
        var s = new OriginalSwitch { Mode = OriginalKeyMode.Toggle };
        Assert.True(s.Update(true, true));
        Assert.True(s.Update(true, true));
        Assert.True(s.Update(false, true));
        Assert.False(s.Update(true, true));
    }

    [Fact]
    public void Click_pins_and_hold_shows_the_other_language()
    {
        var s = new OriginalSwitch();
        s.Click();
        Assert.True(s.Update(false, true));
        Assert.False(s.Update(true, true));
    }

    [Fact]
    public void Focus_loss_does_not_count_as_a_press_in_toggle_mode()
    {
        var s = new OriginalSwitch { Mode = OriginalKeyMode.Toggle };
        s.Update(true, false);
        Assert.False(s.Update(true, true));
    }

    /// <summary>Left pinned, the key would work the other way round: held, it would show the translation.</summary>
    [Fact]
    public void Changing_the_mode_lets_go_of_a_pinned_original()
    {
        var s = new OriginalSwitch { Mode = OriginalKeyMode.Toggle };
        s.Update(true, true);
        s.Mode = OriginalKeyMode.Toggle; // another key in the same mode: still pinned
        Assert.True(s.Update(false, true));

        s.Mode = OriginalKeyMode.Hold;

        Assert.False(s.Update(false, true));
    }

    [Fact]
    public void A_click_while_holding_never_leaves_the_original_stuck()
    {
        var s = new OriginalSwitch();
        Assert.True(s.Update(true, true));
        s.Click();
        Assert.False(s.Update(true, true));
        s.Click();
        Assert.False(s.Update(false, true));
        Assert.False(s.ShowingOriginal);
    }
}
