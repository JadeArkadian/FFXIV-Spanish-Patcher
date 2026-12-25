namespace FFXIVSpanishPatcher.Plugin.Engine;

public enum OriginalKeyMode
{
    Hold,
    Toggle,
}

/// <summary>Whether the game shows the original: the key, in its mode, and the language indicator's click.</summary>
internal sealed class OriginalSwitch
{
    private bool _pinned;
    private bool _wasDown;

    /// <summary>Changing it lets go of a pinned original: the key would work the other way round.</summary>
    public OriginalKeyMode Mode
    {
        get;
        set
        {
            _pinned &= value == field;
            field = value;
        }
    }

    public bool ShowingOriginal { get; private set; }

    /// <summary>A click on the indicator flips the pinned language.</summary>
    public void Click() => _pinned = !_pinned;

    /// <summary>
    /// Once per frame. Holding the key always shows the other language. <paramref name="listening"/> is
    /// false with the game in the background or the player typing, and releases it.
    /// </summary>
    public bool Update(bool keyDown, bool listening)
    {
        // The edge is measured on the raw key, so a key pressed while not listening is no press later.
        var pressed = keyDown && !_wasDown;
        _wasDown = keyDown;
        if (Mode == OriginalKeyMode.Toggle)
        {
            if (pressed && listening)
            {
                _pinned = !_pinned;
            }

            return ShowingOriginal = _pinned;
        }

        return ShowingOriginal = _pinned ^ (keyDown && listening);
    }
}
