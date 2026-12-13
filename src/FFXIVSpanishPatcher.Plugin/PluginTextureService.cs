using System.Security.Cryptography;
using System.Text;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin;

public enum TextureStatusKind
{
    /// <summary>Nothing to say: textures are not asked for, or nothing has been checked yet.</summary>
    Idle,

    /// <summary>Checking the repository or downloading.</summary>
    Working,

    /// <summary>The cache holds everything that is published.</summary>
    Ready,

    /// <summary>Newer textures are published than the cache holds; the next regeneration fetches them.</summary>
    UpdateAvailable,

    /// <summary>The last check or download could not complete; what was downloaded is kept.</summary>
    Problem,
}

public sealed record TextureStatus(TextureStatusKind Kind, string Message);

/// <summary>Decides which texture set the installed mod should carry.</summary>
public static class TextureSetPlan
{
    /// <summary>Fingerprint value while textures are asked for but nothing is known about them yet.</summary>
    public const string Pending = "pendiente";

    /// <summary>
    /// Until a regeneration has tried to download in this session, the mod should carry what is
    /// published, so a newer set asks for a regeneration. After that it should carry whatever the
    /// cache ended up with, so a download that could not complete is not retried in a loop.
    /// </summary>
    public static string Desired(bool include, bool downloadAttempted, string cachedSetId, string? publishedSetId)
    {
        if (!include)
        {
            return string.Empty;
        }

        if (downloadAttempted)
        {
            return cachedSetId;
        }

        return publishedSetId ?? (cachedSetId.Length == 0 ? Pending : cachedSetId);
    }
}

/// <summary>
/// The plugin's texture cache and what is known about the published repository.
/// <see cref="StartCheck"/> only reads the manifest, beside the load; the files arrive in
/// <see cref="DownloadAsync"/>, which a regeneration awaits as its first step and the session also
/// runs in the background when newer textures are published.
/// </summary>
public sealed class PluginTextureService(string cacheDirectory, HttpClient http, Uri baseAddress, Func<int, TimeSpan>? retryDelay = null)
    : IDisposable
{
    /// <summary>Fewer than the desktop default: the plugin shares the network with the game.</summary>
    public const int Parallelism = 4;

    public static readonly Uri PublishedRepository = new("https://raw.githubusercontent.com/JadeArkadian/FFXIV-Spanish-Textures/main/");

    private static readonly TextureStatus IdleStatus = new(TextureStatusKind.Idle, "Se descargan al instalar o regenerar la traducción.");
    private CancellationTokenSource? _check;
    private volatile TextureStatus _status = IdleStatus;
    private volatile string _setId = string.Empty;
    private volatile string? _publishedSetId;
    private long _cacheBytes;
    private int _changed;

    /// <summary>Directory handed to the pipeline as <see cref="PatchRequest.TextureCachePath"/>.</summary>
    public string CachePath => cacheDirectory;

    public TextureStatus Status => _status;

    /// <summary>Identifies the cached textures a build would use; empty when there are none.</summary>
    public string SetId => _setId;

    /// <summary>Identifies the published textures; null until a check or a download has read the manifest.</summary>
    public string? PublishedSetId => _publishedSetId;

    /// <summary>True while there is something downloaded to delete.</summary>
    public bool HasCache => _setId.Length > 0;

    public long CacheBytes => Interlocked.Read(ref _cacheBytes);

    /// <summary>The check in flight, for callers that must wait for it (disposal, tests).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>True once after the published set turned out to differ from the cached one; the game thread polls it.</summary>
    public bool ConsumeChanged() => Interlocked.Exchange(ref _changed, 0) != 0;

    /// <summary>Reads what the cache already holds.</summary>
    public void Initialize() => ReadCache(new TextureCache(cacheDirectory));

    /// <summary>Reads the published manifest in the background. It downloads no texture.</summary>
    public void StartCheck()
    {
        Stop();
        var check = _check = new CancellationTokenSource();
        _status = new TextureStatus(TextureStatusKind.Working, "Comprobando texturas…");
        Running = Task.Run(() => CheckAsync(check.Token));
    }

    /// <summary>Stops a running check.</summary>
    public void Stop()
    {
        _check?.Cancel();
        _check = null;
        _status = IdleStatus;
    }

    /// <summary>
    /// Downloads whatever the cache lacks. True when the cache then holds everything published;
    /// false leaves it with what it could get, still usable.
    /// </summary>
    public async Task<bool> DownloadAsync(Action<string>? report, CancellationToken cancellation)
    {
        void Say(TextureStatusKind kind, string message)
        {
            _status = new TextureStatus(kind, message);
            report?.Invoke(message);
        }

        Say(TextureStatusKind.Working, "Comprobando texturas…");
        var cache = new TextureCache(cacheDirectory);
        try
        {
            var progress = new InlineProgress(update =>
            {
                if (update.Total > 0)
                {
                    Say(TextureStatusKind.Working,
                        $"Descargando texturas: {update.Done:N0} de {update.Total:N0} ({Megabytes(update.BytesDone)} de {Megabytes(update.BytesTotal)})");
                }
            });
            var result = await CreateDownloader(cache).UpdateAsync(progress, cancellation).ConfigureAwait(false);
            ReadCache(cache);
            if (result.Manifest is { IsSupported: true } manifest)
            {
                _publishedSetId = Identify(TextureCache.Storable(manifest));
            }

            if (result.Status == TextureUpdateStatus.Complete)
            {
                Say(TextureStatusKind.Ready, ReadyMessage(cache));
                return true;
            }

            Say(TextureStatusKind.Problem, result.Status switch
            {
                TextureUpdateStatus.UnsupportedManifest => "Las texturas publicadas necesitan una versión más nueva del plugin.",
                _ when result.Manifest is null => "No se pudo consultar el repositorio de texturas; se usan las ya descargadas.",
                _ => $"Faltan {result.Missing:N0} texturas por descargar; se usan las ya descargadas.",
            });
            return false;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Leave "Working" behind: nobody else resets the status of an abandoned download.
            ReadCache(cache);
            Say(TextureStatusKind.Problem, "Descarga de texturas cancelada; se conservan las ya descargadas.");
            throw;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            ReadCache(cache);
            Say(TextureStatusKind.Problem, $"La descarga de texturas falló: {exception.Message}");
            return false;
        }
    }

    /// <summary>Deletes every cached texture.</summary>
    public void Purge()
    {
        Stop();
        var cache = new TextureCache(cacheDirectory);
        cache.Purge();
        ReadCache(cache);
        _publishedSetId = null;
    }

    public void Dispose() => Stop();

    private async Task CheckAsync(CancellationToken cancellation)
    {
        try
        {
            var cache = new TextureCache(cacheDirectory);
            var manifest = await CreateDownloader(cache).FetchManifestAsync(cancellation).ConfigureAwait(false);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            if (manifest is null)
            {
                _status = new TextureStatus(TextureStatusKind.Problem, "No se pudo consultar el repositorio de texturas.");
                return;
            }

            if (!manifest.IsSupported)
            {
                _status = new TextureStatus(TextureStatusKind.Problem, "Las texturas publicadas necesitan una versión más nueva del plugin.");
                return;
            }

            var published = Identify(TextureCache.Storable(manifest));
            _publishedSetId = published;
            if (StringComparer.Ordinal.Equals(published, _setId))
            {
                _status = new TextureStatus(TextureStatusKind.Ready, ReadyMessage(cache));
                return;
            }

            var pending = cache.Diff(manifest);
            _status = new TextureStatus(
                TextureStatusKind.UpdateAvailable,
                $"Descarga pendiente: {pending.ToDownload.Count:N0} texturas ({Megabytes(pending.DownloadBytes)}). Se incluyen al regenerar la traducción.");
            Interlocked.Exchange(ref _changed, 1);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            _status = new TextureStatus(TextureStatusKind.Problem, $"No se pudo comprobar las texturas: {exception.Message}");
        }
    }

    private TextureDownloader CreateDownloader(TextureCache cache) => new(http, baseAddress, cache, retryDelay, Parallelism);

    private void ReadCache(TextureCache cache)
    {
        var entries = cache.Entries();
        _setId = Identify(entries);
        Interlocked.Exchange(ref _cacheBytes, entries.Sum(entry => entry.Size));
    }

    private string ReadyMessage(TextureCache cache)
        => $"Texturas al día: {cache.Entries().Count:N0} ({Megabytes(CacheBytes)}).";

    private static string Identify(IReadOnlyList<TextureManifestEntry> entries)
        => entries.Count == 0
            ? string.Empty
            : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join('\n', entries.OrderBy(entry => entry.Path, StringComparer.Ordinal).Select(entry => $"{entry.Path}:{entry.Sha256}")))));

    public static string Megabytes(long bytes) => $"{bytes / 1048576.0:N1} MB";

    /// <summary>Reports on the calling thread: there is no UI thread to marshal to here.</summary>
    private sealed class InlineProgress(Action<TextureDownloadProgress> report) : IProgress<TextureDownloadProgress>
    {
        public void Report(TextureDownloadProgress value) => report(value);
    }
}
