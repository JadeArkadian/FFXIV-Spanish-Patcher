using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class CrashGuardTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("crashguard-").FullName;
    private long _now = 1_000;

    private CrashGuard Guard() => new(_dir, () => _now);

    private void Crash() => Guard().Arm();

    [Fact]
    public void One_crash_is_ignored()
    {
        Crash();
        Assert.False(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void Two_crashes_in_a_row_are_reported()
    {
        Crash();
        Crash();
        Assert.True(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void A_start_that_outlives_the_window_clears_the_count()
    {
        Crash();
        var guard = Guard();
        guard.Arm();
        _now += CrashGuard.WindowMs;
        guard.Tick();
        Crash();
        Assert.False(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void Ticked_before_the_window_still_counts()
    {
        Crash();
        var guard = Guard();
        guard.Arm();
        _now += CrashGuard.WindowMs - 1;
        guard.Tick();
        Assert.True(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void A_clean_unload_clears_the_count()
    {
        Crash();
        var guard = Guard();
        guard.Arm();
        guard.Disarm();
        Crash();
        Assert.False(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void Reporting_clears_the_count()
    {
        Crash();
        Crash();
        Assert.True(Guard().PreviousStartsCrashed());
        Crash();
        Assert.False(Guard().PreviousStartsCrashed());
    }

    [Fact]
    public void Two_crashes_discard_the_texts_and_one_keeps_them()
    {
        var texts = Path.Combine(_dir, TextCache.FileName);
        File.WriteAllText(texts, "possibly damaged");
        Crash();
        Assert.False(Guard().PreviousStartsCrashed());
        Assert.True(File.Exists(texts));

        Crash();
        Assert.True(Guard().PreviousStartsCrashed());
        Assert.False(File.Exists(texts));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);
}
