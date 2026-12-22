namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The «starting» marker: gains a byte when the engine starts, removed once the game has run for
/// fifteen seconds or the plugin unloads cleanly. Its length is how many starts in a row ended in a crash.
/// One may have any cause; after two, a session runs without translating, to break a possible loop,
/// and the texts are discarded in case a damaged file caused it.
/// </summary>
internal sealed class CrashGuard(string directory, Func<long> nowMs)
{
    public const long WindowMs = 15_000;

    private const int CrashesInARow = 2;

    private readonly string _marker = Path.Combine(directory, "starting");
    private long? _deadline;

    /// <summary>True once per loop: the marker is removed as it is reported.</summary>
    public bool PreviousStartsCrashed()
    {
        if (new FileInfo(_marker) is not { Exists: true, Length: >= CrashesInARow })
        {
            return false;
        }

        File.Delete(_marker);
        try
        {
            File.Delete(Path.Combine(directory, TextCache.FileName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another game client has it open: it is not damaged.
        }

        return true;
    }

    public void Arm()
    {
        Directory.CreateDirectory(directory);
        File.AppendAllBytes(_marker, [0]);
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
