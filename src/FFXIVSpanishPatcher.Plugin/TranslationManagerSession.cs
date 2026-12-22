using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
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
        [(Strings.KeyRightCtrl, 0xA3), (Strings.KeyScrollLock, 0x91), (Strings.KeyPause, 0x13), (Strings.KeyF12, 0x7B)];

    private readonly DalamudServices _dalamud;
    private readonly TranslationManagerNotifications _notifications;
    private readonly TranslationEngine _engine;
    private readonly LanguageIndicator _indicator;
    private readonly PluginEventQueue _events = new();
    private readonly CancellationTokenSource _pluginUpdateCheckCancellation = new();
    private Task? _pluginUpdateCheck;
    private volatile Version? _availablePluginUpdate;
    private int _pluginUpdateToastPending;
    private EngineState? _loggedState;
    private IPluginConfigurationStore? _store;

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

    public Version? PluginVersion { get; } = typeof(Plugin).Assembly.GetName().Version;

    public Version? AvailablePluginUpdate => _availablePluginUpdate;

    public string? InstalledGameVersion { get; private set; }

    public string? RecommendedGameVersion { get; private set; }

    public IReadOnlyDictionary<string, int> TextCountsByCategory => _engine.TextCountsByCategory;

    public string KeyName => Array.Find(Keys, key => key.Key == Configuration.OriginalKey).Name ?? $"0x{Configuration.OriginalKey:X2}";

    public TranslationManagerUiSnapshot UiSnapshot()
        => TranslationManagerUiModel.Create(_engine.Snapshot, Configuration.TranslationEnabled, KeyName,
            Configuration.OriginalKeyMode, Diagnostic());

    public IReadOnlyList<PluginEvent> DrainEvents() => _events.Drain();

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
        InstalledGameVersion = GamePathDetector.TryReadGameVersion(_dalamud.DataManager.GameData.DataPath.FullName);
        RecommendedGameVersion = DalamudBuildInputProvider.ReadRecommendedGameVersion(typeof(Plugin).Assembly);
        Milestones = ReadMilestones();
        StartPluginUpdateCheck();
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

    public void SetKey(int key, OriginalKeyMode mode)
        => Change(
            configuration => (configuration.OriginalKey, configuration.OriginalKeyMode) = (key, mode),
            () => _engine.SetKey(key, mode));

    public void SetShowLanguageIndicator(bool show)
        => Change(configuration => configuration.ShowLanguageIndicator = show, () => { });

    public void RetryBuild() => _dalamud.Framework.RunOnFrameworkThread(_engine.RetryBuild);

    public void EnableAfterGuard() => _dalamud.Framework.RunOnFrameworkThread(_engine.EnableAfterGuard);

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
            _events.Enqueue(new PluginEvent(DateTimeOffset.UtcNow, Guid.Empty,
                ui.Tone switch
                {
                    StatusTone.Error => PluginEventSeverity.Error,
                    StatusTone.Warning => PluginEventSeverity.Warning,
                    _ => PluginEventSeverity.Information,
                },
                $"{ui.Title}. {ui.Message}"));
            _dalamud.Log.Information("State: {State}", state);
        }

        if (Interlocked.Exchange(ref _pluginUpdateToastPending, 0) != 0
            && _availablePluginUpdate is { } newer
            && PluginVersion is { } installed)
        {
            _notifications.ShowPluginUpdate(installed, newer);
        }
    }

    private string Diagnostic()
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
