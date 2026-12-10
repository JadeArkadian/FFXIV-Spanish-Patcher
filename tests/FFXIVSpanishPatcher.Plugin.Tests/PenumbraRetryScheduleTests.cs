using FFXIVSpanishPatcher.Plugin;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class PenumbraRetryScheduleTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void WhilePenumbraIsUnavailable_BacksOffAndThenStopsUntilRestarted()
    {
        var schedule = new PenumbraRetrySchedule();
        var now = Start;
        var waits = new List<double>();
        schedule.Schedule(now, restartBudget: true);
        while (NextWait(schedule, ref now) is { } wait)
        {
            waits.Add(wait);
            schedule.Schedule(now, restartBudget: false);
        }

        Assert.Equal([250, 500, 1000, 2000, 4000, 5000, 5000, 5000], waits);

        schedule.Schedule(now, restartBudget: true);
        Assert.Equal(250, NextWait(schedule, ref now));
    }

    [Fact]
    public void ReconciliationThatKeepsFailing_BacksOffAndThenKeepsASlowCheck()
    {
        var schedule = new PenumbraRetrySchedule();
        var now = Start;
        var waits = new List<double>();
        schedule.Reconciling(restartBudget: true);
        schedule.Reconciled(now, succeeded: false);
        for (var probe = 0; probe < 10; probe++)
        {
            waits.Add(NextWait(schedule, ref now)!.Value);
            schedule.Reconciling(restartBudget: false);
            schedule.Reconciled(now, succeeded: false);
        }

        Assert.Equal([250, 500, 1000, 2000, 4000, 5000, 5000, 5000, 30000, 30000], waits);
    }

    [Fact]
    public void AFreshAvailabilityEvent_RestoresTheBudgetEvenIfReconciliationFailsAgain()
    {
        var schedule = new PenumbraRetrySchedule();
        var now = Start;
        schedule.Reconciled(now, succeeded: false);
        for (var probe = 0; probe < 9; probe++)
        {
            NextWait(schedule, ref now);
            schedule.Reconciled(now, succeeded: false);
        }

        schedule.Reconciling(restartBudget: true);
        schedule.Reconciled(now, succeeded: false);

        Assert.Equal(250, NextWait(schedule, ref now));
    }

    [Fact]
    public void ASuccessfulReconciliation_StopsProbingAndRestoresTheBudget()
    {
        var schedule = new PenumbraRetrySchedule();
        var now = Start;
        schedule.Reconciled(now, succeeded: false);
        NextWait(schedule, ref now);
        schedule.Reconciled(now, succeeded: false);
        NextWait(schedule, ref now);

        schedule.Reconciled(now, succeeded: true);
        Assert.Null(NextWait(schedule, ref now));

        schedule.Reconciled(now, succeeded: false);
        Assert.Equal(250, NextWait(schedule, ref now));
    }

    // Advances the clock to the next due probe and takes it; null when none is pending.
    private static double? NextWait(PenumbraRetrySchedule schedule, ref DateTime now)
    {
        var from = now;
        for (var step = 0; step < 1000; step++)
        {
            if (schedule.TryTake(now))
            {
                return (now - from).TotalMilliseconds;
            }

            now = now.AddMilliseconds(50);
        }

        return null;
    }
}
