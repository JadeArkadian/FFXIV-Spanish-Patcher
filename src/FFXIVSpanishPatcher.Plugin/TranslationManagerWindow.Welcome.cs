using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Utility;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Plugin.Resources;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>The welcome, shown once in a window of its own, built from the same pieces as the main one.</summary>
internal sealed partial class TranslationManagerWindow
{
    private const string GuideUrl = "https://github.com/JadeArkadian/FFXIV-Spanish-Patcher/blob/main/docs/PLUGIN.md";

    // Narrower than the main window: this one is read, not operated.
    private const float WelcomeWidth = 560f;

    private readonly WelcomeTiming _welcomeTiming = new();

    // Standing in the world: no fight, duty, conversation, cutscene or loading screen.
    private bool PlayerIsIdle => _dalamud.Condition.OnlyAny(
        ConditionFlag.NormalConditions,
        ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance);

    public void DrawWelcome()
    {
        // Not UiSnapshot: it builds the diagnostic report, too much for every frame.
        var state = _session.State;
        if (_session.Configuration.WelcomeSeen
            || state is not (EngineState.Preparing or EngineState.Active or EngineState.RestartAfterMigration)
            || !_welcomeTiming.MayShow(_dalamud.ClientState.IsLoggedIn, PlayerIsIdle, DateTime.UtcNow))
        {
            return;
        }

        _contentWidth = WelcomeWidth;
        PushVisualStyle();
        try
        {
            var viewport = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(viewport.WorkPos + (viewport.WorkSize / 2f), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
            ImGui.SetNextWindowSizeConstraints(Vector2.Zero, viewport.WorkSize);
            var open = true;
            if (ImGui.Begin(
                    $"{Strings.ProductName}###welcome",
                    ref open,
                    ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse))
            {
                DrawHeader();
                DrawWelcomeCards(state);
                open &= !DrawWelcomeButtons();
            }

            ImGui.End();
            if (!open)
            {
                _session.MarkWelcomeSeen();
            }
        }
        finally
        {
            ImGui.PopStyleVar(VisualStyleVarCount);
            ImGui.PopStyleColor(VisualStyleColorCount);
            _contentWidth = ContentWidth;
        }
    }

    private void DrawWelcomeCards(EngineState state)
    {
        BeginCard();
        using (_titleFont.Push())
        {
            ImGui.TextUnformatted(_session.MigratedOldMod ? Strings.WelcomeBackTitle : Strings.WelcomeTitle);
        }

        DrawWrapped(Text, _session.MigratedOldMod ? Strings.WelcomeBackMessage : Strings.WelcomeMessage);
        EndCard();

        if (state == EngineState.RestartAfterMigration)
        {
            BeginCard(accent: Gold);
            DrawIcon(FontAwesomeIcon.PowerOff, Gold);
            ImGui.SameLine(0f, 8f * Scale);
            ImGui.TextColored(Gold, Strings.WelcomeRestartTitle);
            DrawWrapped(Text, Strings.WelcomeRestartMessage);
            EndCard();
        }

        BeginCard();
        DrawCardTitle(FontAwesomeIcon.Eye, Strings.WelcomeKeyTitle);
        DrawWrapped(Muted, Loc.Format(_session.Configuration.OriginalKeyMode == OriginalKeyMode.Toggle
            ? Strings.WelcomeKeyToggleMessage
            : Strings.WelcomeKeyHoldMessage, _session.KeyName) + " " + Strings.WelcomeKeyChangeHint);
        ImGui.Spacing();
        DrawCardTitle(FontAwesomeIcon.Image, Strings.WelcomeTexturesTitle);
        DrawWrapped(Muted, Strings.WelcomeTexturesMessage);
        EndCard();
    }

    /// <summary>True when the user is done with the welcome.</summary>
    private bool DrawWelcomeButtons()
    {
        var width = (FullWidth - ImGui.GetStyle().ItemSpacing.X) / 2f;
        if (IconTextButton(FontAwesomeIcon.Book, Strings.WelcomeGuide, width))
        {
            Util.OpenLink(GuideUrl);
        }

        ImGui.SameLine();
        return IconTextButton(FontAwesomeIcon.Check, Strings.WelcomeUnderstood, width, primary: true);
    }
}
