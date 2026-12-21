namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The «arrancando» marker: written when the engine starts, removed once the game has run for a
/// minute or the plugin unloads cleanly. Found on load, it means the game closed shortly after the
/// last start, so that session runs without translating, in case the plugin was the cause.
/// </summary>
internal sealed class CrashGuard(string directory, Func<long> nowMs)
{
    public const long WindowMs = 60_000;

    private readonly string _marker = Path.Combine(directory, "arrancando");
    private long? _deadline;

    /// <summary>True once per crash: the marker is removed as it is reported.</summary>
    public bool PreviousStartCrashed()
    {
        if (!File.Exists(_marker))
        {
            return false;
        }

        File.Delete(_marker);
        return true;
    }

    public void Arm()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(_marker, []);
        _deadline = nowMs() + WindowMs;
    }

    /// <summary>Once per frame: cheap until the deadline, then removes the marker once.</summary>
    public void Tick()
    {
        if (_deadline is { } deadline && nowMs() >= deadline)
        {
            Disarm();
        }
    }

    public void Disarm()
    {
        _deadline = null;
        File.Delete(_marker);
    }
}
