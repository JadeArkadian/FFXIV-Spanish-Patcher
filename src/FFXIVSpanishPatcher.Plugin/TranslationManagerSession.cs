using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Plugin.Migration;
using FFXIVSpanishPatcher.Plugin.Resources;
using Markdig.Syntax;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>
/// Everything the manager does that is not drawing: it loads the configuration, runs the
/// translation engine and the language indicator, and checks for a newer plugin. The ImGui window
/// reads its state and calls its actions; it holds no UI.
/// </summary>
internal sealed class TranslationManagerSession : IAsyncDisposable
{
    /// <summary>Keys offered to show the original, with their virtual key codes.</summary>
    public static readonly (string Name, int Key)[] Keys =
    [
        (Strings.KeyRightCtrl, 0xA3), (Strings.KeyLeftCtrl, 0xA2),
        (Strings.KeyRightShift, 0xA1), (Strings.KeyLeftShift, 0xA0),
        (Strings.KeyRightAlt, 0xA5), (Strings.KeyLeftAlt, 0xA4),
        (Strings.KeyInsert, 0x2D), (Strings.KeyDelete, 0x2E), (Strings.KeyHome, 0x24), (Strings.KeyEnd, 0x23),
        (Strings.KeyPageUp, 0x21), (Strings.KeyPageDown, 0x22),
        (Strings.KeyScrollLock, 0x91), (Strings.KeyPause, 0x13),
        .. Enumerable.Range(1, 12).Select(number => ($"F{number}", 0x6F + number)),
    ];

    private readonly DalamudServices _dalamud;
    private readonly TranslationManagerNotifications _notifications;
    private readonly TranslationEngine _engine;
    private readonly LanguageIndicator _indicator;
    private readonly List<string> _history = [];
    private readonly CancellationTokenSource _pluginUpdateCheckCancellation = new();
    private Task? _pluginUpdateCheck;
    private volatile Version? _availablePluginUpdate;
    private int _pluginUpdateToastPending;
    private EngineState? _loggedState;
    private DalamudPluginConfigurationStore? _store;
    private DalamudPenumbraMigrationIpc? _penumbra;

    public TranslationManagerSession(DalamudServices dalamud, TranslationManagerNotifications notifications)
    {
        _dalamud = dalamud;
        _notifications = notifications;
        _engine = new TranslationEngine(dalamud, dalamud.PluginInterface.ConfigDirectory.FullName, PluginVersion?.ToString() ?? "0.0.0");
        _indicator = new LanguageIndicator(dalamud.DtrBar, _engine.Switch, dalamud.DataManager.Language);
    }

    public PluginConfiguration Configuration { get; private set; } = PluginConfiguration.Migrate(null);

    public bool IsConfigurationReadOnly => _store?.IsReadOnly == true;

    public MarkdownDocument? Milestones { get; private set; }

    /// <summary>The migration deleted the old Penumbra mod in this session.</summary>
    public bool MigratedOldMod { get; private set; }

    public Version? PluginVersion { get; } = typeof(Plugin).Assembly.GetName().Version;

    public Version? AvailablePluginUpdate => _availablePluginUpdate;

    public string? InstalledGameVersion { get; private set; }

    public string? RecommendedGameVersion { get; private set; }

    public IReadOnlyDictionary<string, int> TextCountsByCategory => _engine.TextCountsByCategory;

    public PluginTextureService Textures => _engine.Textures;

    public string KeyName => Array.Find(Keys, key => key.Key == Configuration.OriginalKey).Name ?? $"0x{Configuration.OriginalKey:X2}";

    public EngineState State => _engine.Snapshot.State;

    public TranslationManagerUiSnapshot UiSnapshot()
        => TranslationManagerUiModel.Create(_engine.Snapshot, Configuration.TranslationEnabled, KeyName,
            Configuration.OriginalKeyMode);

    /// <summary>The last state changes, oldest first, with the player's local time. Main thread, as the window that draws it.</summary>
    public IReadOnlyList<string> History => _history;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        _store = new DalamudPluginConfigurationStore(_dalamud.PluginInterface);
        Configuration = _store.Load();
        if (_store.IsReadOnly)
        {
            _dalamud.Log.Warning(
                "Configuration version {ConfigurationVersion} is newer than this plugin: known settings are used and changes are not saved.",
                Configuration.Version);
        }

        _engine.SetEnabled(Configuration.TranslationEnabled);
        _engine.SetKey(Configuration.OriginalKey, Configuration.OriginalKeyMode);
        _engine.SetInactiveTextCategories(Configuration.DisabledTextCategories);
        _engine.SetInactiveTextureCategories(new HashSet<string>(Configuration.DisabledTextureCategories));
        InstalledGameVersion = GameVersionReader.TryRead(_dalamud.DataManager.GameData.DataPath.FullName);
        RecommendedGameVersion = DalamudBuildInputProvider.ReadRecommendedGameVersion(typeof(Plugin).Assembly);
        Milestones = ReadMilestones();
        StartPluginUpdateCheck();
        StartPenumbraMigration();
        _dalamud.Framework.Update += OnFrameworkUpdate;
        await _engine.LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    public void SetTranslationEnabled(bool enabled)
        => Change(configuration => configuration.TranslationEnabled = enabled, () => _engine.SetEnabled(enabled));

    public void SetTextCategory(string domain, bool enabled)
        => Change(
            configuration =>
            {
                if (enabled)
                {
                    configuration.DisabledTextCategories.Remove(domain);
                }
                else
                {
                    configuration.DisabledTextCategories.Add(domain);
                }
            },
            () => _engine.SetInactiveTextCategories(new HashSet<string>(Configuration.DisabledTextCategories)));

    public void SetTextureCategory(string id, bool enabled)
        => Change(
            configuration =>
            {
                if (enabled)
                {
                    configuration.DisabledTextureCategories.Remove(id);
                }
                else
                {
                    configuration.DisabledTextureCategories.Add(id);
                }
            },
            () => _engine.SetInactiveTextureCategories(new HashSet<string>(Configuration.DisabledTextureCategories)));

    public void PurgeTextures() => _dalamud.Framework.RunOnFrameworkThread(_engine.PurgeTextures);

    public void SetKey(int key, OriginalKeyMode mode)
        => Change(
            configuration => (configuration.OriginalKey, configuration.OriginalKeyMode) = (key, mode),
            () => _engine.SetKey(key, mode));

    public void MarkWelcomeSeen() => Change(configuration => configuration.WelcomeSeen = true, () => { });

    public void SetShowLanguageIndicator(bool show)
        => Change(configuration => configuration.ShowLanguageIndicator = show, () => { });

    public void RetryBuild() => _dalamud.Framework.RunOnFrameworkThread(_engine.RetryBuild);

    public async ValueTask DisposeAsync()
    {
        _dalamud.Framework.Update -= OnFrameworkUpdate;
        await _pluginUpdateCheckCancellation.CancelAsync().ConfigureAwait(false);
        if (_pluginUpdateCheck is { } updateCheck)
        {
            // The task handles its own failures; only a cancellation before it started surfaces.
            await updateCheck.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        _pluginUpdateCheckCancellation.Dispose();
        StopPenumbraMigration();
        _notifications.DismissPluginUpdate();
        _indicator.Dispose();
        await _engine.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Saves the setting, then applies it on the framework thread, where the engine lives.</summary>
    private void Change(Action<PluginConfiguration> edit, Action apply)
    {
        edit(Configuration);
        _store?.Save(Configuration);
        _dalamud.Framework.RunOnFrameworkThread(apply);
    }

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        _engine.Update();
        var state = _engine.Snapshot.State;
        _indicator.Update(Configuration.ShowLanguageIndicator
            && state is EngineState.Active or EngineState.RestartAfterMigration or EngineState.OtherTranslationLoaded);
        if (state != _loggedState)
        {
            _loggedState = state;
            var ui = UiSnapshot();
            if (_history.Count == 40)
            {
                _history.RemoveAt(0);
            }

            _history.Add($"{DateTime.Now:HH:mm:ss} {ui.Title}. {ui.Message}");
            _dalamud.Log.Information("State: {State}", state);
        }

        if (Interlocked.Exchange(ref _pluginUpdateToastPending, 0) != 0
            && _availablePluginUpdate is { } newer
            && PluginVersion is { } installed)
        {
            _notifications.ShowPluginUpdate(installed, newer);
        }
    }

    /// <summary>
    /// Until it is done, moves the user off the old Penumbra mod: at load, when Penumbra initializes
    /// and when plugins change, since Penumbra may load after this plugin.
    /// </summary>
    private void StartPenumbraMigration()
    {
        if (Configuration.PenumbraMigrationDone)
        {
            return;
        }

        // Never concludes that Penumbra is not installed: Dalamud loads plugins one by one and it may
        // not be on the list yet. Without Penumbra, this only waits.
        _penumbra = new DalamudPenumbraMigrationIpc(_dalamud.PluginInterface);
        _penumbra.Initialized += QueuePenumbraMigration;
        _dalamud.PluginInterface.ActivePluginsChanged += OnActivePluginsChanged;
        QueuePenumbraMigration();
    }

    private void OnActivePluginsChanged(Dalamud.Plugin.IActivePluginsChangedEventArgs _) => QueuePenumbraMigration();

    private void QueuePenumbraMigration() => _dalamud.Framework.RunOnFrameworkThread(RunPenumbraMigration);

    /// <summary>Framework thread. An IPC failure leaves the migration for the next try; it never stops the engine.</summary>
    private void RunPenumbraMigration()
    {
        if (_penumbra is not { } penumbra || Configuration.PenumbraMigrationDone)
        {
            return;
        }

        PenumbraMigrationResult? result;
        try
        {
            result = new PenumbraMigration(penumbra, TranslationModIdentity.HasValidMarker).Run();
        }
        catch (Exception exception)
        {
            _dalamud.Log.Warning(exception, "Penumbra migration failed; it is tried again later.");
            return;
        }

        if (result is null)
        {
            return;
        }

        if (result.DisabledTextCategories is { } disabled && !Configuration.CategoriesMigrated)
        {
            Configuration.DisabledTextCategories.UnionWith(disabled);
            Configuration.CategoriesMigrated = true;
            _engine.SetInactiveTextCategories(new HashSet<string>(Configuration.DisabledTextCategories));
            if (result.TexturesOff)
            {
                Configuration.DisabledTextureCategories = PluginConfiguration.AllTextureCategories();
                _engine.SetInactiveTextureCategories(PluginConfiguration.AllTextureCategories());
            }
        }

        if (result.Deleted > 0)
        {
            MigratedOldMod = true;
            _engine.NoteMigrationDeletedMods();
        }

        _dalamud.Log.Information("Penumbra migration: {Deleted} old mods deleted, {Failed} failed.", result.Deleted, result.Failed);
        if (result.Failed == 0)
        {
            Configuration.PenumbraMigrationDone = true;
            StopPenumbraMigration();
        }

        _store?.Save(Configuration);
    }

    private void StopPenumbraMigration()
    {
        if (_penumbra is { } penumbra)
        {
            _penumbra = null;
            penumbra.Initialized -= QueuePenumbraMigration;
            _dalamud.PluginInterface.ActivePluginsChanged -= OnActivePluginsChanged;
            penumbra.Dispose();
        }
    }

    /// <summary>Technical summary for a bug report. Walks every texture: not for every frame.</summary>
    public string Diagnostic()
        => $"Plugin {PluginVersion?.ToString() ?? "unknown"} · FFXIV {InstalledGameVersion ?? "unknown"} · recommended {RecommendedGameVersion ?? "unknown"}\n"
            + $"Configuration v{Configuration.Version}; translation {(Configuration.TranslationEnabled ? "on" : "off")}; key 0x{Configuration.OriginalKey:X2} ({Configuration.OriginalKeyMode}); categories off: {string.Join(", ", Configuration.DisabledTextCategories.Order())}\n"
            + _engine.Report();

    /// <summary>
    /// Asks the plugin repository, once per load, whether a newer version exists. It runs beside
    /// the load and is never awaited by it: Dalamud holds the game until loading returns, and a
    /// slow network must not hold the game with it.
    /// </summary>
    private void StartPluginUpdateCheck()
    {
        if (!PluginUpdateCheck.AppliesTo(_dalamud.PluginInterface.IsDev, PluginVersion) || PluginVersion is not { } installed)
        {
            _dalamud.Log.Information("Development build: not checking for a newer plugin version.");
            return;
        }

        var cancellationToken = _pluginUpdateCheckCancellation.Token;
        _pluginUpdateCheck = Task.Run(async () =>
        {
            try
            {
                using var client = new HttpClient { MaxResponseContentBufferSize = 1024 * 1024 };
                var newer = await PluginUpdateCheck.FindNewerVersionAsync(client, installed, cancellationToken)
                    .ConfigureAwait(false);
                if (newer is null)
                {
                    return;
                }

                _dalamud.Log.Information(
                    "A newer plugin version is published: {Published} (installed {Installed}).",
                    PluginUpdateCheck.Display(newer),
                    PluginUpdateCheck.Display(installed));
                _availablePluginUpdate = newer;
                // Shown from the framework tick: by then the game is drawing and the toast is seen.
                Interlocked.Exchange(ref _pluginUpdateToastPending, 1);
            }
            catch (Exception exception)
            {
                _dalamud.Log.Warning(exception, "Could not check for a newer plugin version.");
            }
        }, cancellationToken);
    }

    private MarkdownDocument ReadMilestones()
    {
        var parser = new SafeMarkdownParser();
        try
        {
            using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("FFXIVSpanishTranslationManager.translation-milestones.md");
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                return parser.Parse(reader.ReadToEnd());
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            _dalamud.Log.Warning(exception, "The embedded milestones Markdown is not supported.");
        }

        return parser.Parse(Strings.MilestonesMissing);
    }
}
