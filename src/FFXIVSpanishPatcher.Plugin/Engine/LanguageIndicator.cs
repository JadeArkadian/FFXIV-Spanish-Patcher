using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin.Services;
using FFXIVSpanishPatcher.Plugin.Resources;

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
        _entry = dtr.Get(Strings.IndicatorEntryTitle);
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
        _entry.Text = _switch.ShowingOriginal ? Strings.IndicatorOriginal : Strings.IndicatorSpanish;
        _entry.Tooltip = _switch.ShowingOriginal ? Strings.IndicatorShowSpanishTooltip : Strings.IndicatorShowOriginalTooltip;
    }

    public void Dispose() => _entry.Remove();
}
