using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Plugin.Resources;

namespace FFXIVSpanishPatcher.Plugin;

public enum TextureStatusKind
{
    /// <summary>Nothing to say: no category is on, or nothing has been checked yet.</summary>
    Idle,

    /// <summary>Checking the repository or downloading.</summary>
    Working,

    /// <summary>The cache holds everything published in the active categories.</summary>
    Ready,

    /// <summary>The last download could not complete; what was downloaded is kept.</summary>
    Problem,
}

/// <param name="Fraction">How much of a running download is done; null when there is no download.</param>
public sealed record TextureStatus(TextureStatusKind Kind, string Message, float? Fraction = null);

/// <summary>The plugin's texture cache, kept up to date with the published repository.</summary>
public sealed class PluginTextureService
{
    public static readonly Uri PublishedRepository = new("https://raw.githubusercontent.com/JadeArkadian/FFXIV-Spanish-Textures/main/");

    /// <summary>Another game client may be downloading everything over a slow network.</summary>
    private static readonly TimeSpan OtherClientWait = TimeSpan.FromHours(1);

    private static readonly TextureStatus Idle = new(TextureStatusKind.Idle, Strings.TexturesIdle);
    private readonly string _cacheDirectory;
    private readonly HttpClient _http;
    private readonly Uri _baseAddress;
    private readonly Func<int, TimeSpan>? _retryDelay;
    private volatile TextureStatus _status = Idle;
    private volatile IReadOnlyDictionary<string, int> _publishedByCategory = new Dictionary<string, int>();
    private long _cacheBytes;

    public PluginTextureService(string cacheDirectory, HttpClient http, Uri baseAddress, Func<int, TimeSpan>? retryDelay = null)
    {
        (_cacheDirectory, _http, _baseAddress, _retryDelay) = (cacheDirectory, http, baseAddress, retryDelay);
        try
        {
            Measure(new TextureCache(cacheDirectory));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Unreadable: the size stays unknown, as if empty.
        }
    }

    public TextureStatus Status => _status;

    /// <summary>Published textures per category, in the size the game loads; empty until a download has read the manifest.</summary>
    public IReadOnlyDictionary<string, int> PublishedByCategory => _publishedByCategory;

    /// <summary>Next to the cache, not inside: <see cref="Purge"/> deletes that folder.</summary>
    private string LockPath => _cacheDirectory + ".lock";

    public long CacheBytes => Interlocked.Read(ref _cacheBytes);

    /// <summary>
    /// Downloads what the cache lacks of the active categories, telling of each texture as it can be
    /// used. Whatever happens ends in <see cref="Status"/>. With no active category it does nothing.
    /// Blocks while another game client downloads into the same cache.
    /// </summary>
    /// <param name="highResolution">Which size of each picture the game loads; null, both, when that is not known.</param>
    public async Task DownloadAsync(
        IReadOnlySet<string> activeCategories, bool? highResolution, Action<TextureManifestEntry> stored, CancellationToken cancellation)
    {
        if (activeCategories.Count == 0)
        {
            _status = Idle;
            return;
        }

        _status = new TextureStatus(TextureStatusKind.Working, Strings.TexturesChecking);
        var cache = new TextureCache(_cacheDirectory);
        try
        {
            using var writing = ClientLock.Take(LockPath, OtherClientWait, cancellation);

            // What another client stored since the caller read the cache is not downloaded again, so nothing else would tell of it.
            foreach (var entry in cache.Entries())
            {
                stored(entry);
            }

            var progress = new InlineProgress(update =>
            {
                if (update.Total > 0)
                {
                    _status = new TextureStatus(TextureStatusKind.Working,
                        Loc.Format(Strings.TexturesDownloading, update.Done, update.Total, Megabytes(update.BytesDone), Megabytes(update.BytesTotal)),
                        (float)update.Done / update.Total);
                }
            });
            var result = await new TextureDownloader(_http, _baseAddress, cache, _retryDelay, stored: stored, priority: IconPriority.Rank,
                    wanted: published => published.ForResolution(highResolution).Where(entry => activeCategories.Contains(TextureCategoryCatalog.Of(entry.Path))))
                .UpdateAsync(progress, cancellation).ConfigureAwait(false);
            if (result.Manifest is { IsSupported: true } manifest)
            {
                _publishedByCategory = TextureCache.Storable(manifest with { Textures = manifest.ForResolution(highResolution) }).CountBy(entry => TextureCategoryCatalog.Of(entry.Path)).ToDictionary();
            }

            Measure(cache);
            _status = result switch
            {
                { Status: TextureUpdateStatus.Complete } => new(TextureStatusKind.Ready, Strings.TexturesUpToDate),
                { Status: TextureUpdateStatus.UnsupportedManifest } => new(TextureStatusKind.Problem, Strings.TexturesNeedNewerPlugin),
                { Manifest: null } => new(TextureStatusKind.Problem, Strings.TexturesRepositoryUnreachable),
                _ => new(TextureStatusKind.Problem, Loc.Format(Strings.TexturesMissing, result.Missing)),
            };
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Leave "Working" behind: nobody else resets the status of an abandoned download.
            Measure(cache);
            _status = Idle;
            throw;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            _status = new TextureStatus(TextureStatusKind.Problem, Loc.Format(Strings.TexturesDownloadFailed, exception.Message));
        }
    }

    /// <summary>
    /// Deletes every cached texture. Never while a download runs: if it is another game client's, it
    /// throws an <see cref="IOException"/> and deletes nothing.
    /// </summary>
    public void Purge()
    {
        using var writing = ClientLock.Take(LockPath, TimeSpan.Zero, CancellationToken.None);
        var cache = new TextureCache(_cacheDirectory);
        cache.Purge();
        Measure(cache);
        _status = Idle;
    }

    public static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("N1", Loc.Culture) + " MB";

    private void Measure(TextureCache cache) => Interlocked.Exchange(ref _cacheBytes, cache.SizeBytes());

    /// <summary>Reports on the calling thread: there is no UI thread to marshal to here.</summary>
    private sealed class InlineProgress(Action<TextureDownloadProgress> report) : IProgress<TextureDownloadProgress>
    {
        public void Report(TextureDownloadProgress value) => report(value);
    }
}
