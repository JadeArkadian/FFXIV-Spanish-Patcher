using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Plugin.Resources;

namespace FFXIVSpanishPatcher.Plugin;

public enum StatusTone
{
    Neutral,
    Warning,
    Error,
}

/// <summary>Pure projection consumed by the ImGui layer; it owns no Dalamud or filesystem work.</summary>
public sealed record TranslationManagerUiSnapshot(EngineState State, string Title, string Message,
    StatusTone Tone, double? Progress, bool TranslationEnabled, string Diagnostic);

public static class TranslationManagerUiModel
{
    /// <summary>The texture categories with something published; all of them until that is known.</summary>
    public static IReadOnlyList<TextureCategoryDefinition> VisibleTextureCategories(IReadOnlyDictionary<string, int> published)
        => published.Count == 0
            ? TextureCategoryCatalog.All
            : [.. TextureCategoryCatalog.All.Where(category => published.GetValueOrDefault(category.Id) > 0)];

    public static TranslationManagerUiSnapshot Create(EngineSnapshot engine, bool enabled, string keyName, OriginalKeyMode mode, string diagnostic)
    {
        var (title, message, tone) = engine.State switch
        {
            EngineState.Preparing => (Strings.StatusPreparingTitle, Strings.StatusPreparingMessage, StatusTone.Neutral),
            EngineState.Active => (Strings.StatusActiveTitle, Loc.Format(mode == OriginalKeyMode.Toggle
                ? Strings.StatusActiveToggleMessage
                : Strings.StatusActiveHoldMessage, keyName), StatusTone.Neutral),
            EngineState.DisabledByUser => (Strings.StatusDisabledTitle, Strings.StatusDisabledMessage, StatusTone.Neutral),
            EngineState.RestartAfterMigration => (Strings.StatusRestartAfterMigrationTitle, Strings.StatusRestartAfterMigrationMessage, StatusTone.Warning),
            EngineState.OtherTranslationLoaded => (Strings.StatusOtherTranslationTitle, Strings.StatusOtherTranslationMessage, StatusTone.Warning),
            EngineState.WaitingForUpdate => (Strings.StatusWaitingForUpdateTitle, Strings.StatusWaitingForUpdateMessage, StatusTone.Warning),
            EngineState.DisabledByGuard => (Strings.StatusGuardTitle, Strings.StatusGuardMessage, StatusTone.Error),
            EngineState.BuildFailed => (Strings.StatusBuildFailedTitle, Loc.Format(Strings.StatusBuildFailedMessage, engine.Detail?.TrimEnd('.')), StatusTone.Error),
            _ => (engine.State.ToString(), string.Empty, StatusTone.Neutral),
        };
        return new TranslationManagerUiSnapshot(engine.State, title, message, tone,
            engine.State == EngineState.Preparing ? engine.Progress : null, enabled, diagnostic);
    }
}
