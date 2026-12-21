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

    public OriginalKeyMode Mode { get; set; }

    public bool ShowingOriginal { get; private set; }

    /// <summary>A click on the indicator flips the pinned language.</summary>
    public void Click() => _pinned = !_pinned;

    /// <summary>Once per frame. Holding the key always shows the other language; losing focus releases it.</summary>
    public bool Update(bool keyDown, bool gameFocused)
    {
        // The edge is measured on the raw key, so a key pressed outside the game is no press on return.
        var pressed = keyDown && !_wasDown;
        _wasDown = keyDown;
        if (Mode == OriginalKeyMode.Toggle)
        {
            if (pressed && gameFocused)
            {
                _pinned = !_pinned;
            }

            return ShowingOriginal = _pinned;
        }

        return ShowingOriginal = _pinned ^ (keyDown && gameFocused);
    }
}
