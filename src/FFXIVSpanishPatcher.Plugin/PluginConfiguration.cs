using Dalamud.Configuration;
using Dalamud.Plugin;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>Persisted plugin settings.</summary>
[Serializable]
public sealed class PluginConfiguration : IPluginConfiguration
{
    public const int CurrentVersion = 3;

    public int Version { get; set; } = CurrentVersion;

    public bool TranslationEnabled { get; set; } = true;

    /// <summary>Virtual key that shows the original; right Ctrl by default.</summary>
    public int OriginalKey { get; set; } = 0xA3;

    public OriginalKeyMode OriginalKeyMode { get; set; } = OriginalKeyMode.Hold;

    public bool ShowLanguageIndicator { get; set; } = true;

    // Empty by default and seeded only in Migrate: Newtonsoft adds saved items on top of a filled default.
    public HashSet<string> DisabledTextCategories { get; set; } = [];

    public HashSet<string> DisabledTextureCategories { get; set; } = [];

    public bool PenumbraMigrationDone { get; set; }

    public bool CategoriesMigrated { get; set; }

    public bool WelcomeSeen { get; set; }

    /// <summary>Version 2 only: read once by the migration.</summary>
    public bool? ManagedModEnabled { get; set; }

    /// <summary>Version 2 only: read once by the migration.</summary>
    public bool IncludeTextures { get; set; }

    public static PluginConfiguration Migrate(PluginConfiguration? saved)
    {
        if (saved is null)
        {
            // Textures stay off until the user asks for them.
            return new PluginConfiguration { DisabledTextureCategories = AllTextureCategories() };
        }

        if (saved.Version > CurrentVersion)
        {
            return saved;
        }

        if (saved.Version < 0)
        {
            throw new InvalidOperationException($"The configuration has an invalid version {saved.Version}.");
        }

        if (saved.Version < 3)
        {
            saved.DisabledTextureCategories = saved.IncludeTextures ? [] : AllTextureCategories();
            if (saved.ManagedModEnabled == false)
            {
                // The user had switched the mod off: the translation stays off.
                saved.TranslationEnabled = false;
            }
        }

        saved.Version = CurrentVersion;
        return saved;
    }

    private static HashSet<string> AllTextureCategories() => [.. TextureCategoryCatalog.All.Select(category => category.Id)];
}

/// <summary>Storage boundary; unit tests use configuration instances without touching Dalamud storage.</summary>
public interface IPluginConfigurationStore
{
    bool IsReadOnly { get; }

    PluginConfiguration Load();

    void Save(PluginConfiguration configuration);
}

internal sealed class DalamudPluginConfigurationStore(IDalamudPluginInterface pluginInterface) : IPluginConfigurationStore
{
    private bool _isReadOnly;

    public bool IsReadOnly => _isReadOnly;

    public PluginConfiguration Load()
    {
        var savedConfiguration = pluginInterface.GetPluginConfig() as PluginConfiguration;
        _isReadOnly = savedConfiguration is not null
            && savedConfiguration.Version > PluginConfiguration.CurrentVersion;
        var configuration = PluginConfiguration.Migrate(savedConfiguration);
        if (!_isReadOnly)
        {
            pluginInterface.SavePluginConfig(configuration);
        }

        return configuration;
    }

    public void Save(PluginConfiguration configuration)
    {
        if (!_isReadOnly)
        {
            pluginInterface.SavePluginConfig(configuration);
        }
    }
}
