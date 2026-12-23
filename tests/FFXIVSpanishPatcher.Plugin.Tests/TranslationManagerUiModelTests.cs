using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class TranslationManagerUiModelTests
{
    private const string Key = "Ctrl derecho";

    private static TranslationManagerUiSnapshot Ui(EngineState state, string? detail = null, double? progress = null,
        OriginalKeyMode mode = OriginalKeyMode.Hold, bool enabled = true)
        => TranslationManagerUiModel.Create(new EngineSnapshot(state, detail, progress, 0, 0, 0), enabled, Key, mode, "diagnostic");

    [Fact]
    public void Preparing_shows_progress_and_neutral_tone()
    {
        var ui = Ui(EngineState.Preparing, progress: 0.4);

        Assert.Equal("Preparando textos", ui.Title);
        Assert.Equal("El juego sigue sin traducir hasta que termine. Solo pasa al instalar o actualizar.", ui.Message);
        Assert.Equal(StatusTone.Neutral, ui.Tone);
        Assert.Equal(0.4, ui.Progress);
    }

    [Fact]
    public void Active_in_hold_mode_names_the_key()
    {
        var ui = Ui(EngineState.Active);

        Assert.Equal("Traducción activa", ui.Title);
        Assert.Equal("Mantén Ctrl derecho para ver el original.", ui.Message);
        Assert.Equal(StatusTone.Neutral, ui.Tone);
        Assert.Null(ui.Progress);
    }

    [Fact]
    public void Active_in_toggle_mode_names_the_key()
    {
        Assert.Equal("Pulsa Ctrl derecho para alternar con el original.", Ui(EngineState.Active, mode: OriginalKeyMode.Toggle).Message);
    }

    [Fact]
    public void Disabled_by_user()
    {
        var ui = Ui(EngineState.DisabledByUser, enabled: false);

        Assert.Equal("Traducción desactivada", ui.Title);
        Assert.Equal("El juego se muestra en su idioma original.", ui.Message);
        Assert.Equal(StatusTone.Neutral, ui.Tone);
        Assert.False(ui.TranslationEnabled);
    }

    [Fact]
    public void Restart_after_migration_warns()
    {
        var ui = Ui(EngineState.RestartAfterMigration);

        Assert.Equal("Reinicia el juego una vez", ui.Title);
        Assert.Equal("Hemos quitado el mod antiguo. Reinicia el juego una vez para que la tecla funcione en todo.", ui.Message);
        Assert.Equal(StatusTone.Warning, ui.Tone);
    }

    [Fact]
    public void Other_translation_loaded_warns()
    {
        var ui = Ui(EngineState.OtherTranslationLoaded);

        Assert.Equal("Hay otra traducción cargada", ui.Title);
        Assert.Equal("Hay un mod de traducción en Penumbra que no es de este plugin. La traducción funciona, pero la tecla no mostrará el original hasta que lo quites.", ui.Message);
        Assert.Equal(StatusTone.Warning, ui.Tone);
    }

    [Fact]
    public void Waiting_for_update_warns()
    {
        var ui = Ui(EngineState.WaitingForUpdate, detail: "No single match for SetText.");

        Assert.Equal("Esperando actualización", ui.Title);
        Assert.Equal("El juego se ha actualizado. Sigue sin traducir, sin riesgo. Actualiza el plugin desde /xlplugins cuando haya versión nueva.", ui.Message);
        Assert.Equal(StatusTone.Warning, ui.Tone);
        Assert.Equal(EngineState.WaitingForUpdate, ui.State);
    }

    [Fact]
    public void Disabled_by_guard_is_an_error()
    {
        var ui = Ui(EngineState.DisabledByGuard);

        Assert.Equal("Desactivada por precaución", ui.Title);
        Assert.Equal("El juego se ha cerrado dos veces seguidas al poco de arrancar. No sabemos la causa, así que esta vez no traduce para descartar que sea el plugin.", ui.Message);
        Assert.Equal(StatusTone.Error, ui.Tone);
    }

    [Fact]
    public void Build_failed_says_what_to_do_and_leaves_the_detail_to_the_diagnostic()
    {
        var ui = Ui(EngineState.BuildFailed, detail: "The disk is full");

        Assert.Equal("No se pudieron preparar los textos", ui.Title);
        Assert.Equal("El juego sigue sin traducir. Comprueba que queda espacio en el disco y pulsa «Reintentar». Si vuelve a fallar, envíanos el diagnóstico.", ui.Message);
        Assert.Equal(StatusTone.Error, ui.Tone);
    }

    [Fact]
    public void Every_status_text_comes_from_the_resources()
    {
        foreach (var state in Enum.GetValues<EngineState>())
        {
            var ui = Ui(state, detail: "x");
            Assert.False(string.IsNullOrWhiteSpace(ui.Title));
            Assert.False(string.IsNullOrWhiteSpace(ui.Message));
        }
    }

    [Fact]
    public void Texture_categories_without_published_content_are_hidden()
    {
        var published = new Dictionary<string, int> { ["rotulos"] = 3, ["otros"] = 1, ["videos"] = 0 };

        Assert.Equal(["rotulos", "otros"], TranslationManagerUiModel.VisibleTextureCategories(published).Select(category => category.Id));
        Assert.Equal(5, TranslationManagerUiModel.VisibleTextureCategories(new Dictionary<string, int>()).Count);      // nothing known yet
    }

    [Fact]
    public void Every_texture_category_has_a_name()
    {
        foreach (var category in FFXIVSpanishPatcher.Pipeline.TextureCategoryCatalog.All)
        {
            Assert.NotNull(FFXIVSpanishPatcher.Plugin.Resources.Loc.Find($"TextureCategoryName_{category.Id}"));
        }
    }

    [Fact]
    public void Every_category_has_a_name_and_a_description()
    {
        foreach (var category in FFXIVSpanishPatcher.Pipeline.TranslationCategoryCatalog.All)
        {
            Assert.NotNull(FFXIVSpanishPatcher.Plugin.Resources.Loc.Find($"CategoryName_{category.Domain}"));
            Assert.NotNull(FFXIVSpanishPatcher.Plugin.Resources.Loc.Find($"CategoryDescription_{category.Domain}"));
        }
    }
}
