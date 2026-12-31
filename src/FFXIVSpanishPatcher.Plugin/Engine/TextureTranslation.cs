using Dalamud.Game.Config;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The translated textures as a whole: the hooks that show them, which categories are on, and the
/// download that keeps the cache up to date in the background. A bonus over the texts: when it
/// fails, they go on. Framework thread, except <see cref="Start"/> during the load.
/// </summary>
internal sealed class TextureTranslation : IAsyncDisposable
{
    private readonly DalamudServices _dalamud;
    private readonly string _directory;
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(60),
        MaxResponseContentBufferSize = TextureCodec.MaxDownloadBytes,
    };

    // Everything off until the configuration says otherwise, so nothing is downloaded unasked.
    private IReadOnlySet<string> _inactive = TextureCategoryCatalog.All.Select(category => category.Id).ToHashSet();
    private bool _started;
    private bool _original;
    private SpanishTextures? _textures;
    private TextureHooks? _hooks;
    private CancellationTokenSource _work = new();
    private Task _running = Task.CompletedTask;
    private string? _failure;

    public TextureTranslation(DalamudServices dalamud, string directory)
    {
        _dalamud = dalamud;
        _directory = Path.Combine(directory, "TextureCache");
        Service = new PluginTextureService(_directory, _http, PluginTextureService.PublishedRepository);
    }

    public PluginTextureService Service { get; }

    public void Start()
    {
        _started = true;
        _original = false;
        Open();
    }

    /// <summary>Icons on screen go back to the original at once.</summary>
    public void Stop()
    {
        _started = false;
        _work.Cancel();
        _hooks?.Dispose();
        (_hooks, _textures) = (null, null);
    }

    public void Show(bool original)
    {
        _original = original;
        _hooks?.Show(original);
    }

    public void SetInactiveCategories(IReadOnlySet<string> inactive)
    {
        var enabled = _inactive.Except(inactive).Any();
        _inactive = inactive;
        if (!_started)
        {
            return;
        }

        if (_textures is null || _hooks is null)
        {
            Open();
            return;
        }

        _textures.SetInactiveCategories(inactive);
        _hooks.Show(_original);

        // A running download also stops fetching what was just turned off.
        if (enabled || !_running.IsCompleted)
        {
            Refresh(_textures);
        }
    }

    /// <summary>Back to the original at once; the cache is emptied and the active categories downloaded again.</summary>
    public void Purge()
    {
        var restart = _started;
        Stop();
        var previous = _running;
        _running = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                Service.Purge();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _dalamud.Log.Error(exception, "The texture cache could not be emptied.");
            }
        });
        if (restart)
        {
            // Nothing is read from the cache being deleted: it opens as empty.
            _started = true;
            Open(emptied: true);
        }
    }

    public string Report()
        => _failure is { } failure ? $"Textures: failed ({failure})"
            : _hooks is { } hooks && _textures is { } textures
                ? $"Textures: {textures.Count:N0} cached, {textures.Outdated:N0} outdated; replaced {hooks.ReplacedCount:N0}, skipped {hooks.SkippedCount:N0}, live pairs {hooks.PairCount:N0}; {Service.Status.Kind}"
                : "Textures: off";

    /// <summary>Not from the framework thread: waits for the background work, which runs the plugin's code.</summary>
    public async Task StopWorkAsync()
    {
        await _work.CancelAsync().ConfigureAwait(false);
        await _running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    public async ValueTask DisposeAsync()
    {
        await StopWorkAsync().ConfigureAwait(false);
        _http.Dispose();
    }

    private void Open(bool emptied = false)
    {
        try
        {
            _failure = null;

            // Lumina is not called from the game's loading threads at the same time.
            var lumina = new Lock();
            var textures = new SpanishTextures(_directory, path =>
            {
                lock (lumina)
                {
                    return _dalamud.DataManager.GetFile(path)?.Data;
                }
            }, emptied);
            if (textures.Count == 0 && TextureCategoryCatalog.All.All(category => _inactive.Contains(category.Id)))
            {
                // Nothing to show and nothing asked for: the game's textures are not even hooked.
                return;
            }

            textures.SetInactiveCategories(_inactive);
            _textures = textures;
            _hooks = new TextureHooks(_dalamud.SigScanner, _dalamud.Interop, _dalamud.Log, textures);
            _hooks.Enable();
            _hooks.Show(_original);
            Refresh(textures);
        }
        catch (Exception exception)
        {
            _hooks?.Dispose();
            (_hooks, _textures) = (null, null);
            _failure = exception.Message;
            _dalamud.Log.Error(exception, "Textures are not translated.");
        }
    }

    /// <summary>
    /// The game's interface resolution: which of the two sizes of each icon it loads. Null when it
    /// cannot be read. Never on the framework thread: Dalamud blocks the caller until a task of that
    /// thread has prepared the configuration, so asking there first would hang the game as it starts.
    /// </summary>
    private bool? HighResolution()
        => !_dalamud.GameConfig.TryGet(SystemConfigOption.UiAssetType, out uint type) ? null : type switch
        {
            0 => false,
            1 => true,
            _ => null,
        };

    /// <summary>
    /// Downloads what the active categories lack, in the background; each texture is used the next
    /// time the game loads it. Then checks which originals a patch changed.
    /// </summary>
    internal void Refresh(SpanishTextures textures)
    {
        _work.Cancel();
        var cancellation = (_work = new CancellationTokenSource()).Token;
        var previous = _running;
        var active = TextureCategoryCatalog.All.Select(category => category.Id).Where(id => !_inactive.Contains(id)).ToHashSet();
        _running = Task.Run(async () =>
        {
            // One at a time: two would write the same cache.
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                var highResolution = HighResolution();
                await Service.DownloadAsync(active, highResolution, textures.Add, cancellation).ConfigureAwait(false);
                textures.CheckAll(cancellation);
                _dalamud.Log.Information("Textures: {Status}; {Count:N0} cached, {Outdated:N0} changed by a patch; high resolution: {High}.",
                    Service.Status.Kind, textures.Count, textures.Outdated, highResolution?.ToString() ?? "unknown");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Unloaded, turned off or started again with other categories.
            }
            catch (Exception exception)
            {
                _dalamud.Log.Error(exception, "Updating the textures failed.");
            }
        });
    }
}
