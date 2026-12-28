namespace FFXIVSpanishPatcher.Plugin;

/// <summary>Holds the welcome back until the player is in the world and has been idle for a while.</summary>
internal sealed class WelcomeTiming
{
    private static readonly TimeSpan QuietTime = TimeSpan.FromSeconds(10);

    private DateTime? _quietSince;
    private bool _shown;

    public bool MayShow(bool loggedIn, bool idle, DateTime now)
    {
        if (!loggedIn || (!idle && !_shown))
        {
            _quietSince = null;
            _shown = false;
            return false;
        }

        _quietSince ??= now;
        return _shown |= now - _quietSince >= QuietTime;
    }
}
