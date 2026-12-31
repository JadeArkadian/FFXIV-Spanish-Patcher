using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

public enum EngineState
{
    Preparing,
    Active,
    DisabledByUser,
    RestartAfterMigration,
    OtherTranslationLoaded,
    WaitingForUpdate,
    BuildFailed,
}

public sealed record EngineSnapshot(EngineState State, string? Detail, double? Progress);

/// <summary>
/// Translates in memory: opens or builds the Spanish texts, hooks the rows and switches the screen
/// with the key. Best effort: anything that does not look as expected leaves the game in its own language.
/// </summary>
internal sealed class TranslationEngine : IAsyncDisposable
{
    // Cells already Spanish when adopted: above this another translation mod is loaded.
    private const int OtherTranslationCells = 1000;

    private readonly DalamudServices _dalamud;
    private readonly string _directory;
    private readonly string _pluginVersion;
    private readonly TextureTranslation _textures;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private readonly List<ToggleReport> _toggles = [];
    private EngineState _state = EngineState.Preparing;
    private string? _detail;
    private double? _progress;
    private bool _enabled = true;
    private bool _loaded;
    private bool _migrationDeletedMods;
    private string? _stamp;
    private IReadOnlySet<string> _inactiveDomains = new HashSet<string>();
    private int _key = 0xA3;
    private SpanishTextFile? _texts;
    private GameHooks? _hooks;
    private ScreenRefresher? _screen;
    private LayoutHook? _layouts;
    private Task? _building;
    private Task? _warming;
    private Task? _warm;
    private Task? _releasing;
    private bool _adopted;
    private int _adoptedRows;
    private bool _switchPending;
    private bool _categoriesPending;
    private bool _showing;
    private bool _titlesWarned;
    private bool _tooltipsWarned;

    /// <summary>How long a "someone is typing" from ImGui counts, far longer than a frame.</summary>
    private const long TypingMs = 500;

    private long _typedAt = -TypingMs;

    public TranslationEngine(DalamudServices dalamud, string directory, string pluginVersion)
    {
        _dalamud = dalamud;
        _directory = directory;
        _pluginVersion = pluginVersion;
        _textures = new TextureTranslation(dalamud, directory);
        _dalamud.PluginInterface.UiBuilder.Draw += ReadKeyboardOwner;
    }

    private string CachePath => TextCache.PathOf(_directory, _stamp!);

    public OriginalSwitch Switch { get; } = new();

    /// <summary>The texture download, its progress and the size of the cache.</summary>
    public PluginTextureService Textures => _textures.Service;

    /// <summary>Translated cells per category; empty until the texts are open.</summary>
    public IReadOnlyDictionary<string, int> TextCountsByCategory { get; private set; } = new Dictionary<string, int>();

    public EngineSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                var state = _state;
                if (state == EngineState.Active && _hooks?.Rows.AlreadySpanish > OtherTranslationCells)
                {
                    state = _migrationDeletedMods ? EngineState.RestartAfterMigration : EngineState.OtherTranslationLoaded;
                }

                return new EngineSnapshot(state, _detail, _progress);
            }
        }
    }

    /// <summary>Opens or builds the texts and starts translating.</summary>
    public async Task LoadAsync(CancellationToken cancellation)
    {
#if DEBUG
        var faults = Path.Combine(_directory, "faults.txt");
        if (File.Exists(faults))
        {
            GameCode.Faults = File.ReadAllLines(faults).Select(line => line.Trim()).Where(line => line.Length > 0).ToHashSet();
        }
#endif
        Directory.CreateDirectory(_directory);
        var input = await new DalamudBuildInputProvider(typeof(TranslationEngine).Assembly, _dalamud.DataManager)
            .GetBuildInputAsync(cancellation).ConfigureAwait(false);
        _stamp = TextCache.Stamp(_pluginVersion, input.InstalledGameVersion, input.CorpusSha256);
        _loaded = true;

        // Never queued on the framework thread: a load before the game starts holds that thread
        // until this returns. Start leaves _screen for last, so Update ignores it until it is whole.
        OpenOrBuild();
    }

    /// <summary>Framework thread, every frame.</summary>
    public void Update()
    {
        // Memory known readable last frame may be freed by now.
        SafeMemory.Forget();
        if (_hooks is null || _screen is null)
        {
            return;
        }

        if (_hooks.Failure is { } failure)
        {
            // New rows are no longer translated: all in the original rather than half and half.
            Stop();
            SetState(EngineState.WaitingForUpdate, failure);
            return;
        }

        if (!_adopted)
        {
            // The game may have loaded rows before the hooks existed, even on an automatic start.
            var (adopted, done) = _hooks.AdoptLoadedRows(budgetMs: 4);
            _adoptedRows += adopted;
            if (done)
            {
                _adopted = true;
                _switchPending = true;
                _dalamud.Log.Information("Rows loaded before the hooks: {Adopted:N0} adopted; walk found {Report}", _adoptedRows, _hooks.AdoptionReport);
                // Afterwards, so its work does not add to those frames.
                var game = _hooks.Game;
                _warming = game.Start().ContinueWith(_ =>
                {
                    // Opens the window texts' sheet, the one most lookups read first.
                    game.Original("Cancelar"u8);
                }, TaskScheduler.Default);
            }
        }

        // Activated with the game running, after a deactivation left it in the original language:
        // what is on screen comes back as a release would, once the code is compiled. At a cold
        // start nothing changes. With the key held it waits for the release.
        // shortcut: a name the player chose that matches a game text in an open window turns Spanish too (no press tells them apart).
        if (_switchPending && !_showing && _warm?.IsCompleted != false)
        {
            _switchPending = false;

            // The names already on screen are found by the text the rows give now: back to the
            // original first, as what is on screen.
            _hooks.Rows.Show(original: true);
            _screen.Toggle(false);
        }

        if (_categoriesPending && !_showing)
        {
            // Changed while the original was shown: the release put back what the screen said before.
            SetInactiveTextCategories(_inactiveDomains);
        }

        // Never switched while typing, in the game or in a plugin's window. It counts as a lost
        // focus, so a key still down when the typing ends is no press.
        var typing = Environment.TickCount64 - _typedAt < TypingMs || KeyboardState.TypingInGame();
        var held = Switch.Update(KeyboardState.IsDown(_key), KeyboardState.GameFocused() && !typing);
        if (held == _showing)
        {
            if (held)
            {
                _screen.KeepOriginal();
            }

            return;
        }

        _showing = held;
        Keep(_screen.Toggle(held));
        _textures.Show(held);
        WarnOnce(_screen.TitlesFailure, ref _titlesWarned);
        WarnOnce(_screen.TooltipsFailure, ref _tooltipsWarned);
    }

    private void WarnOnce(string? failure, ref bool warned)
    {
        if (failure is not null && !warned)
        {
            warned = true;
            _dalamud.Log.Warning(failure);
        }
    }

    /// <summary>Framework thread. Takes effect at once: no restart.</summary>
    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        if (!_loaded)
        {
            return;
        }

        if (enabled)
        {
            OpenOrBuild();
        }
        else
        {
            Stop();
            SetState(EngineState.DisabledByUser);
        }
    }

    /// <summary>Framework thread. While the original is shown, it waits for the release.</summary>
    public void SetInactiveTextCategories(IReadOnlySet<string> domains)
    {
        _inactiveDomains = domains;
        _categoriesPending = _showing;
        if (_showing || _hooks is null || _texts is null)
        {
            return;
        }

        _hooks.ForgetPairs();
        _hooks.Rows.SetInactiveSheets(InactiveSheets(_texts));
        if (_adopted)
        {
            _screen?.Toggle(false);

            // Turning a category off pairs its texts the other way round.
            _hooks.ForgetPairs();
        }
    }

    /// <summary>Framework thread. Takes effect at once; what a category turned on lacks is downloaded.</summary>
    public void SetInactiveTextureCategories(IReadOnlySet<string> categories) => _textures.SetInactiveCategories(categories);

    /// <summary>Framework thread. The textures go back to the original and the active categories are downloaded again.</summary>
    public void PurgeTextures() => _textures.Purge();

    public void SetKey(int virtualKey, OriginalKeyMode mode)
    {
        _key = virtualKey;
        Switch.Mode = mode;
    }

    /// <summary>Framework thread: «Reintentar» after a failed build.</summary>
    public void RetryBuild()
    {
        if (State == EngineState.BuildFailed && _enabled)
        {
            Build();
        }
    }

    /// <summary>The migration removed the old mod in this session: its cells stay loaded until a restart.</summary>
    public void NoteMigrationDeletedMods()
    {
        lock (_gate)
        {
            _migrationDeletedMods = true;
        }
    }

    /// <summary>Diagnostic for the window and bug reports.</summary>
    public string Report()
    {
        var snapshot = Snapshot;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Engine: {snapshot.State}{(snapshot.Detail is { } detail ? $" ({detail})" : "")}");
        if (_hooks is { } hooks)
        {
            var rows = hooks.Rows;
            text.AppendLine(CultureInfo.InvariantCulture, $"Rows stored by the game: {hooks.StoredRows:N0} in {hooks.StoreTime.TotalMilliseconds:N0} ms (threads: {hooks.StoreThreads})");
            text.AppendLine(CultureInfo.InvariantCulture, $"Live translated rows: {rows.RowCount:N0}; cells: {rows.CellCount:N0}; added memory: {rows.ExtraBytes / 1048576.0:N1} MiB; adopted at start: {_adoptedRows:N0}");
            text.AppendLine(CultureInfo.InvariantCulture, $"Cells that arrived already in Spanish: {rows.AlreadySpanish:N0}");
            text.AppendLine(CultureInfo.InvariantCulture, $"SetText: recording took {hooks.SetTextTime.TotalMilliseconds:N1} ms; nodes recorded {hooks.Given.Count:N0}{(hooks.SetTextFailure is { } setTextFailure ? $"; failure: {setTextFailure}" : "")}; pairs from freed rows {rows.Retired.Count:N0}");
            text.AppendLine(CultureInfo.InvariantCulture, $"Composed in the other language: {hooks.ComposedCount:N0} in {hooks.ComposeTime.TotalMilliseconds:N0} ms; pairs kept {hooks.Composed.Count:N0}");
            if (hooks.Failure is { } rowsFailure)
            {
                text.AppendLine($"Failure: {rowsFailure}");
            }
        }

        text.AppendLine(_textures.Report());
        text.AppendLine(_layouts is { } layouts ? $"Layouts: adjusted {layouts.AppliedCount:N0}, skipped {layouts.SkippedCount:N0}" : "Layouts: off");
        lock (_toggles)
        {
            if (_toggles.Count > 0)
            {
                var times = _toggles.ConvertAll(toggle => toggle.TotalMs);
                times.Sort();
                text.AppendLine(CultureInfo.InvariantCulture, $"Press or release, ms (p50 / max): {times[times.Count / 2]:F1} / {times[^1]:F1} over {times.Count} times");
            }

            if (_toggles.LastOrDefault(toggle => toggle.ToOriginal) is { } last)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"Last press, visible texts: labels {last.Labels}, exact {last.Exact}, composed {last.Composed}, ambiguous {last.Ambiguous}, unknown {last.Unknown}, names {last.Names}");
            }
        }

        foreach (var failure in new[] { _screen?.TitlesFailure, _screen?.TooltipsFailure, _hooks?.ComposeFailure, _hooks?.NamesFailure })
        {
            if (failure is not null)
            {
                text.AppendLine($"Failure: {failure}");
            }
        }

        return text.ToString();
    }

    // ImGui is only certain to exist while it draws: a frame before it, its context may not.
    // With the interface hidden it does not draw, so what it last said expires.
    private void ReadKeyboardOwner() => _typedAt = ImGui.GetIO().WantTextInput ? Environment.TickCount64 : -TypingMs;

    private EngineState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    private void SetState(EngineState state, string? detail = null, double? progress = null)
    {
        lock (_gate)
        {
            (_state, _detail, _progress) = (state, detail, progress);
        }
    }

    private void Keep(ToggleReport report)
    {
        lock (_toggles)
        {
            if (_toggles.Count == 200)
            {
                _toggles.RemoveAt(0);
            }

            _toggles.Add(report);
        }
    }

    private HashSet<nint> InactiveSheets(SpanishTextFile texts)
        => texts.Sheets.Where(sheet => _inactiveDomains.Contains(sheet.Domain)).Select(sheet => sheet.Id).ToHashSet();

    /// <summary>Framework thread, or the load's own before the first frame.</summary>
    private void OpenOrBuild()
    {
        if (!_enabled)
        {
            SetState(EngineState.DisabledByUser);
            return;
        }

        if (_hooks is not null)
        {
            return;
        }

        if (_building is { IsCompleted: false })
        {
            // Switched off and on while building: the build still ends in Start.
            SetState(EngineState.Preparing);
            return;
        }

        if (TextCache.TryOpen(CachePath, _stamp!) is { } texts)
        {
            Start(texts);
        }
        else
        {
            // A patch changed the game, or a new version the corpus: the texts follow by themselves.
            Build();
        }
    }

    private void Build()
    {
        SetState(EngineState.Preparing, progress: 0);
        var stamp = _stamp!;
        _building = Task.Run(async () =>
        {
            try
            {
                TextCache.Build(_dalamud.DataManager, _directory, stamp, _stopping.Token, new Phases(this));
                if (_stopping.IsCancellationRequested)
                {
                    return;
                }

                // Awaited here so that unloading, which awaits the build, never runs before Start ends.
                await _dalamud.Framework.RunOnFrameworkThread(() =>
                {
                    if (TextCache.TryOpen(CachePath, stamp) is { } texts)
                    {
                        Start(texts);
                    }
                    else
                    {
                        // Building again would loop.
                        const string Reason = "The texts were built but cannot be opened.";
                        FailBuild(Reason);
                        _dalamud.Log.Error(Reason);
                    }
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                // Unloaded while building: nothing went wrong.
            }
            catch (Exception exception)
            {
                FailBuild(exception.Message);
                _dalamud.Log.Error(exception, "Building the texts failed.");
            }
        });
    }

    /// <summary>Turned off while building: nothing to retry, turning it on again builds.</summary>
    private void FailBuild(string reason)
    {
        if (_enabled)
        {
            SetState(EngineState.BuildFailed, reason);
        }
        else
        {
            SetState(EngineState.DisabledByUser);
        }
    }

    /// <summary>Framework thread. Never leaves anything half-hooked.</summary>
    private void Start(SpanishTextFile texts)
    {
        if (!_enabled)
        {
            texts.Dispose();
            SetState(EngineState.DisabledByUser);
            return;
        }

        TextCountsByCategory = texts.CountByDomain();
        try
        {
            (_adopted, _adoptedRows, _showing, _categoriesPending, _titlesWarned, _tooltipsWarned) = (false, 0, false, false, false, false);
            _texts = texts;
            _hooks = new GameHooks(_dalamud.SigScanner, _dalamud.Interop, _dalamud.Log, texts, new GameTexts(texts, _dalamud.DataManager.GameData, GameLanguage.Of(_dalamud.DataManager.Language)));
            _hooks.Rows.SetInactiveSheets(InactiveSheets(texts));
            _hooks.Enable();
            _textures.Start();
            _layouts = StartLayouts();

            // Compiles the plugin's code while the rows are adopted: the first switch of the screen
            // compiled it on the spot, about 50 ms in one frame.
            _warm ??= Task.Run(Warm);
            _screen = new ScreenRefresher(_hooks, _dalamud.NamePlates, _dalamud.Objects);
            SetState(EngineState.Active);
        }
        catch (Exception exception)
        {
            _textures.Stop();
            _layouts?.Dispose();
            _hooks?.Dispose();
            texts.Dispose();
            (_hooks, _texts, _screen, _layouts) = (null, null, null, null);
            SetState(EngineState.WaitingForUpdate, exception.Message);
            _dalamud.Log.Error(exception, "The plugin left the game untouched.");
        }
    }

    /// <summary>A bonus over the texts: without it some of them overlap, and they go on.</summary>
    private LayoutHook? StartLayouts()
    {
        try
        {
            return new LayoutHook(_dalamud.Interop, _dalamud.Log);
        }
        catch (Exception exception)
        {
            _dalamud.Log.Error(exception, "The layout of the windows is left as it is.");
            return null;
        }
    }

    /// <summary>
    /// Framework thread, at run time. Leaves the screen in the original language as a press would; the
    /// rows go back to it as the hooks leave. The texts file is unmapped once nothing reads it.
    /// </summary>
    private void Stop()
    {
        if (_hooks is null)
        {
            return;
        }

        ShowOriginal();
        _textures.Stop();
        _layouts?.Dispose();
        _hooks.Dispose();
        var (texts, warming) = (_texts, _warming);
        (_hooks, _texts, _screen, _layouts, _warming) = (null, null, null, null, null);
        _showing = false;

        // It reads the texts' file: unmapping it before it ends kills the game. Chained, so a
        // quick off-on-off leaves every release for DisposeAsync to await.
        var previous = _releasing ?? Task.CompletedTask;
        _releasing = Task.Run(async () =>
        {
            if (warming is not null)
            {
                await warming.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            texts?.Dispose();
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        });
    }

    /// <summary>Framework thread, before the hooks leave: the screen as a press would leave it.</summary>
    private void ShowOriginal()
    {
        if (_showing || _screen is null)
        {
            return;
        }

        try
        {
            _screen.Toggle(true);
        }
        catch (Exception exception)
        {
            _dalamud.Log.Error(exception, "Could not return the screen to the original language.");
        }
    }

    /// <summary>
    /// Compiles the plugin's code off the main thread, so the first press does not pay for it (it took
    /// some 60 ms against about 4 ms for the next ones).
    /// </summary>
    private static void Warm()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in typeof(TranslationEngine).Assembly.GetTypes())
        {
            if (type.ContainsGenericParameters)
            {
                continue;
            }

            foreach (var method in type.GetMethods(all).Concat<MethodBase>(type.GetConstructors(all)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() is null)
                {
                    continue;
                }

                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                }
                catch (Exception)
                {
                    // Best effort: a method that cannot be compiled ahead is compiled on first use.
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _dalamud.PluginInterface.UiBuilder.Draw -= ReadKeyboardOwner;
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_building is { } building)
        {
            await building.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await _textures.StopWorkAsync().ConfigureAwait(false);

        // It reads the texts' file, which is unmapped below: reading it afterwards kills the game.
        if (_warming is { } warming)
        {
            await warming.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        // Runs the plugin's own code, which must not be unloaded under it.
        if (_warm is { } warm)
        {
            await warm.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        if (_releasing is { } releasing)
        {
            await releasing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await _dalamud.Framework.RunOnFrameworkThread(() =>
        {
            // Unloaded with the game running: nothing is released afterwards, and the rows go back to
            // the original as the hooks leave.
            if (!_dalamud.Framework.IsFrameworkUnloading)
            {
                ShowOriginal();
            }

            _textures.Stop();
            _layouts?.Dispose();
            _hooks?.Dispose();
        }).ConfigureAwait(false);
        await _textures.DisposeAsync().ConfigureAwait(false);
        _texts?.Dispose();
        _stopping.Dispose();
    }

    /// <summary>
    /// The pipeline reports phases, not a fraction: each component maps to how far along it starts.
    /// shortcut: the page patching, most of the time, shows as one step; upgrade if the pipeline counts pages.
    /// </summary>
    private sealed class Phases(TranslationEngine engine) : IProgress<PipelineEvent>
    {
        public void Report(PipelineEvent value)
        {
            // The summaries of the whole run: what was left in the original and why. One line per page would flood the log.
            if (value is { Component: PipelineComponent.Pipeline, Level: PipelineLevel.Warning })
            {
                engine._dalamud.Log.Warning("Preparing the texts: {Message}", value.Message);
            }

            var at = value.Component switch
            {
                PipelineComponent.Pipeline => 0.05,
                PipelineComponent.Patcher => 0.1,
                PipelineComponent.Extractor => 0.2,
                PipelineComponent.Packager => 0.9,
                _ => 0,
            };
            lock (engine._gate)
            {
                if (engine._state == EngineState.Preparing && at > (engine._progress ?? 0))
                {
                    engine._progress = at;
                }
            }
        }
    }
}
