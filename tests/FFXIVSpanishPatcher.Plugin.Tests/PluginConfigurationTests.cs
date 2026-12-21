using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using Newtonsoft.Json;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class PluginConfigurationTests
{
    private static readonly string[] TextureIds = [.. TextureCategoryCatalog.All.Select(category => category.Id)];

    [Fact]
    public void New_configuration_has_textures_off_and_text_on()
    {
        var configuration = PluginConfiguration.Migrate(null);

        Assert.Equal(PluginConfiguration.CurrentVersion, configuration.Version);
        Assert.Equal(3, PluginConfiguration.CurrentVersion);
        Assert.True(configuration.TranslationEnabled);
        Assert.Equal(0xA3, configuration.OriginalKey);
        Assert.Equal(OriginalKeyMode.Hold, configuration.OriginalKeyMode);
        Assert.True(configuration.ShowLanguageIndicator);
        Assert.Empty(configuration.DisabledTextCategories);
        Assert.Equal(TextureIds.Order(), configuration.DisabledTextureCategories.Order());
        Assert.Equal(5, configuration.DisabledTextureCategories.Count);
    }

    [Fact]
    public void Version2_with_textures_enables_every_texture_category()
    {
        var configuration = PluginConfiguration.Migrate(new PluginConfiguration { Version = 2, IncludeTextures = true });

        Assert.Equal(3, configuration.Version);
        Assert.Empty(configuration.DisabledTextureCategories);
        Assert.True(configuration.TranslationEnabled);
    }

    [Fact]
    public void Version2_without_textures_disables_every_texture_category()
    {
        var configuration = PluginConfiguration.Migrate(new PluginConfiguration { Version = 2 });

        Assert.Equal(TextureIds.Order(), configuration.DisabledTextureCategories.Order());
    }

    [Fact]
    public void Version2_with_mod_disabled_keeps_translation_off()
    {
        var configuration = PluginConfiguration.Migrate(new PluginConfiguration { Version = 2, ManagedModEnabled = false });

        Assert.False(configuration.TranslationEnabled);
    }

    [Fact]
    public void Future_version_is_left_untouched()
    {
        var saved = new PluginConfiguration { Version = 4, TranslationEnabled = false };

        var configuration = PluginConfiguration.Migrate(saved);

        Assert.Same(saved, configuration);
        Assert.Equal(4, configuration.Version);
        Assert.Empty(configuration.DisabledTextureCategories);
        Assert.False(configuration.TranslationEnabled);
    }

    [Fact]
    public void Empty_sets_survive_a_newtonsoft_round_trip()
    {
        var migrated = PluginConfiguration.Migrate(null);
        migrated.DisabledTextureCategories.Clear();
        migrated.DisabledTextCategories.Clear();

        var json = JsonConvert.SerializeObject(migrated);
        var loaded = PluginConfiguration.Migrate(JsonConvert.DeserializeObject<PluginConfiguration>(json));

        Assert.Empty(loaded.DisabledTextureCategories);
        Assert.Empty(loaded.DisabledTextCategories);
    }

    [Fact]
    public void Saved_sets_are_not_added_to_defaults_by_newtonsoft()
    {
        var migrated = PluginConfiguration.Migrate(null);
        migrated.DisabledTextureCategories = ["videos"];
        migrated.DisabledTextCategories = ["items"];

        var json = JsonConvert.SerializeObject(migrated);
        var loaded = PluginConfiguration.Migrate(JsonConvert.DeserializeObject<PluginConfiguration>(json));

        Assert.Equal(["videos"], loaded.DisabledTextureCategories);
        Assert.Equal(["items"], loaded.DisabledTextCategories);
    }

    [Fact]
    public void Negative_version_throws()
    {
        Assert.Throws<InvalidOperationException>(() => PluginConfiguration.Migrate(new PluginConfiguration { Version = -1 }));
    }
}
