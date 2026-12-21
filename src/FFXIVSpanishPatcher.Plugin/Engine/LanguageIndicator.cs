using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin.Services;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>«ES» or «EN» in the game's server info bar; a click flips the pinned language.</summary>
internal sealed class LanguageIndicator : IDisposable
{
    private readonly IDtrBarEntry _entry;
    private readonly OriginalSwitch _switch;
    private bool? _shownOriginal;

    public LanguageIndicator(IDtrBar dtr, OriginalSwitch originalSwitch)
    {
        _switch = originalSwitch;
        _entry = dtr.Get("FFXIV en Español");
        _entry.OnClick = _ => _switch.Click();
    }

    /// <summary>Once per frame; texts are only rebuilt when the language changes.</summary>
    public void Update(bool visible)
    {
        _entry.Shown = visible;
        if (!visible || _shownOriginal == _switch.ShowingOriginal)
        {
            return;
        }

        _shownOriginal = _switch.ShowingOriginal;
        _entry.Text = _switch.ShowingOriginal ? "EN" : "ES";
        _entry.Tooltip = _switch.ShowingOriginal ? "Clic para volver al castellano" : "Clic para ver el original";
    }

    public void Dispose() => _entry.Remove();
}
