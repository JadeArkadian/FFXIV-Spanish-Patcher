namespace FFXIVSpanishPatcher.Plugin;

/// <summary>
/// When to probe Penumbra again. It owns the attempt count and the due time, so the session only
/// reports what happened and cannot get a step of the schedule wrong.
/// </summary>
public sealed class PenumbraRetrySchedule
{
    public const int Limit = 8;

    private const int InitialMilliseconds = 250;

    private const int MaximumMilliseconds = 5000;

    private const int SlowMilliseconds = 30000;

    private int _attempt;
    private DateTime _dueUtc;
    private bool _pending;

    /// <summary>Probe on the next tick, with the whole budget.</summary>
    public void Now(DateTime nowUtc)
    {
        _attempt = 0;
        _dueUtc = nowUtc;
        _pending = true;
    }

    /// <summary>
    /// Probe after a growing wait. Once the budget is spent it stops: used where something else
    /// (Penumbra's availability event, a button) starts it again.
    /// </summary>
    public void Schedule(DateTime nowUtc, bool restartBudget)
    {
        if (restartBudget)
        {
            _attempt = 0;
        }

        _pending = _attempt < Limit;
        if (_pending)
        {
            _dueUtc = nowUtc.AddMilliseconds(Delay(_attempt));
        }
    }

    /// <summary>Penumbra answered and a reconciliation starts; whatever was pending is this one.</summary>
    public void Reconciling(bool restartBudget)
    {
        _pending = false;
        if (restartBudget)
        {
            _attempt = 0;
        }
    }

    /// <summary>
    /// The reconciliation ended. A failed one is retried with the same backoff, and then slowly
    /// for as long as it fails: Penumbra is up, so no event would look again (for instance after
    /// "Rediscover mods"). Only a success clears the count: clearing it on a failure would retry
    /// at the initial delay forever.
    /// </summary>
    public void Reconciled(DateTime nowUtc, bool succeeded)
    {
        if (succeeded)
        {
            _attempt = 0;
            _pending = false;
            return;
        }

        _dueUtc = nowUtc.AddMilliseconds(_attempt < Limit ? Delay(_attempt) : SlowMilliseconds);
        _pending = true;
    }

    /// <summary>True once for each due probe; taking it counts the attempt.</summary>
    public bool TryTake(DateTime nowUtc)
    {
        if (!_pending || nowUtc < _dueUtc)
        {
            return false;
        }

        _pending = false;
        _attempt++;
        return true;
    }

    private static int Delay(int attempt)
        => Math.Min(InitialMilliseconds * (1 << Math.Min(attempt, 5)), MaximumMilliseconds);
}
