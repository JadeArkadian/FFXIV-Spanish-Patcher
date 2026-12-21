using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class CrashGuardTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("crashguard-").FullName;
    private long _now = 1_000;

    private CrashGuard Guard() => new(_dir, () => _now);

    [Fact]
    public void Armed_and_not_ticked_reports_a_crash()
    {
        Guard().Arm();
        Assert.True(Guard().PreviousStartCrashed());
    }

    [Fact]
    public void Ticked_after_the_window_reports_none()
    {
        var guard = Guard();
        guard.Arm();
        _now += CrashGuard.WindowMs;
        guard.Tick();
        Assert.False(Guard().PreviousStartCrashed());
    }

    [Fact]
    public void Ticked_before_the_window_still_reports_a_crash()
    {
        var guard = Guard();
        guard.Arm();
        _now += CrashGuard.WindowMs - 1;
        guard.Tick();
        Assert.True(Guard().PreviousStartCrashed());
    }

    [Fact]
    public void Disarmed_reports_none()
    {
        var guard = Guard();
        guard.Arm();
        guard.Disarm();
        Assert.False(Guard().PreviousStartCrashed());
    }

    [Fact]
    public void Reporting_a_crash_removes_the_marker()
    {
        Guard().Arm();
        Assert.True(Guard().PreviousStartCrashed());
        Assert.False(Guard().PreviousStartCrashed());
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
