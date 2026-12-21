using FFXIVSpanishPatcher.Plugin.Engine;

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
    public static TranslationManagerUiSnapshot Create(EngineSnapshot engine, bool enabled, string keyName, OriginalKeyMode mode, string diagnostic)
    {
        var (title, message, tone) = engine.State switch
        {
            EngineState.Preparing => ("Preparando textos", "El juego sigue en inglés hasta que termine. Solo pasa al instalar o actualizar.", StatusTone.Neutral),
            EngineState.Active => ("Traducción activa", mode == OriginalKeyMode.Toggle
                ? $"Pulsa {keyName} para alternar con el original."
                : $"Mantén {keyName} para ver el original.", StatusTone.Neutral),
            EngineState.DisabledByUser => ("Traducción desactivada", "El juego está en inglés.", StatusTone.Neutral),
            EngineState.RestartAfterMigration => ("Reinicia el juego una vez",
                "Hemos quitado el mod antiguo. Reinicia el juego una vez para que la tecla funcione en todo.", StatusTone.Warning),
            EngineState.OtherTranslationLoaded => ("Hay otra traducción cargada",
                "Hay un mod de traducción en Penumbra que no es de este plugin. La traducción funciona, pero la tecla no mostrará el original hasta que lo quites.", StatusTone.Warning),
            EngineState.WaitingForUpdate => ("Esperando actualización",
                "El juego se ha actualizado. Sigue en inglés, sin riesgo; el plugin se actualizará solo.", StatusTone.Warning),
            EngineState.DisabledByGuard => ("Desactivada por precaución",
                "El juego se cerró al poco de arrancar la última vez. Por si fue el plugin, hoy no traduce.", StatusTone.Error),
            EngineState.BuildFailed => ("No se pudieron preparar los textos", $"{engine.Detail?.TrimEnd('.')}.", StatusTone.Error),
            _ => (engine.State.ToString(), string.Empty, StatusTone.Neutral),
        };
        return new TranslationManagerUiSnapshot(engine.State, title, message, tone,
            engine.State == EngineState.Preparing ? engine.Progress : null, enabled, diagnostic);
    }
}
