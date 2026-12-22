using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class WelcomeTimingTests
{
    private static readonly DateTime Start = new(2026, 12, 22, 5, 0, 0, DateTimeKind.Utc);

    private readonly WelcomeTiming _timing = new();

    private bool MayShow(int second, bool loggedIn = true, bool idle = true)
        => _timing.MayShow(loggedIn, idle, Start.AddSeconds(second));

    [Fact]
    public void Title_screen_never_shows_it()
    {
        Assert.False(MayShow(0, loggedIn: false));
        Assert.False(MayShow(600, loggedIn: false));
    }

    [Fact]
    public void Shows_after_ten_quiet_seconds_in_the_world()
    {
        Assert.False(MayShow(0));
        Assert.False(MayShow(9));
        Assert.True(MayShow(10));
    }

    [Fact]
    public void Being_busy_starts_the_wait_again()
    {
        Assert.False(MayShow(0));
        Assert.False(MayShow(9, idle: false));
        Assert.False(MayShow(12));
        Assert.True(MayShow(22));
    }

    [Fact]
    public void Once_shown_it_stays_until_logging_out()
    {
        MayShow(0);
        Assert.True(MayShow(10));
        Assert.True(MayShow(11, idle: false));
        Assert.False(MayShow(12, loggedIn: false));
        Assert.False(MayShow(13));
    }
}
