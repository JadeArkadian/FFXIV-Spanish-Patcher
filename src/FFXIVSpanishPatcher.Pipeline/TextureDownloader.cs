namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>How a texture update ended.</summary>
public enum TextureUpdateStatus
{
    /// <summary>The cache holds everything asked for of what is published.</summary>
    Complete,

    /// <summary>The manifest could not be fetched, or some textures could not be downloaded.</summary>
    Incomplete,

    /// <summary>The published manifest is newer than this client understands.</summary>
    UnsupportedManifest,
}

/// <param name="Manifest">What is published; null when it could not be read.</param>
/// <param name="Missing">Textures still not in the cache.</param>
public sealed record TextureUpdateResult(TextureUpdateStatus Status, TextureManifest? Manifest, int Missing);

/// <param name="Done">Textures downloaded so far in this run.</param>
/// <param name="Total">Textures this run has to download.</param>
public sealed record TextureDownloadProgress(int Done, int Total, long BytesDone, long BytesTotal);

/// <summary>
/// Brings a <see cref="TextureCache"/> up to date with the distribution repository: fetches the
/// manifest, downloads only what the cache lacks and drops what is no longer published. Stopping
/// at any point is safe; the next run picks up where this one left off.
/// </summary>
/// <param name="baseAddress">Root of the published tree, e.g. the raw URL of the repository's main branch.</param>
/// <param name="retryDelay">Wait before the n-th retry of a failed request; defaults to 1 s, 2 s, 4 s.</param>
/// <param name="parallelism">
/// Downloads in flight at once. The files are small, so on a high-latency link the wait per request
/// dominates and more of them at once is what helps; a host that shares the network with the game
/// asks for fewer.
/// </param>
/// <param name="stored">
/// Told of each texture the moment its file is in the cache, before the cache's index is written,
/// for a reader that uses textures as they arrive. Called under a lock: it must be quick.
/// </param>
/// <param name="priority">
/// Rank of a texture's path, lowest first, so what a player is likeliest to see arrives first; ties
/// keep path order. Without it textures come in path order.
/// </param>
/// <param name="include">Which published textures to download; without it, all of them.</param>
public sealed class TextureDownloader(
    HttpClient http,
    Uri baseAddress,
    TextureCache cache,
    Func<int, TimeSpan>? retryDelay = null,
    int parallelism = TextureDownloader.DefaultParallelism,
    Action<TextureManifestEntry>? stored = null,
    Func<string, int>? priority = null,
    Func<TextureManifestEntry, bool>? include = null)
{
    public const int DefaultParallelism = 8;
    private const int Attempts = 4;

    // This many files in a row that could not be had is an outage, not a missing file: asking for
    // the hundreds that remain would only keep the caller waiting.
    private const int OutageAfter = 8;
    private readonly Func<int, TimeSpan> retryDelay = retryDelay ?? (attempt => TimeSpan.FromSeconds(1 << (attempt - 1)));
    private readonly Lock storeGate = new();

    public async Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress = null, CancellationToken cancellation = default)
    {
        // A push can land between reading the manifest and fetching a file, so a hash that does not
        // match is retried once against a fresh manifest before giving up.
        TextureManifest? manifest = null;
        var missing = 0;
        for (var round = 0; round < 2; round++)
        {
            manifest = await FetchManifestAsync(cancellation).ConfigureAwait(false);
            if (manifest is null)
            {
                return new TextureUpdateResult(TextureUpdateStatus.Incomplete, null, 0);
            }

            if (!manifest.IsSupported)
            {
                return new TextureUpdateResult(TextureUpdateStatus.UnsupportedManifest, manifest, 0);
            }

            (missing, var outage) = await SyncAsync(manifest, progress, cancellation).ConfigureAwait(false);
            if (missing == 0)
            {
                return new TextureUpdateResult(TextureUpdateStatus.Complete, manifest, 0);
            }

            if (outage)
            {
                break;      // a fresh manifest does not bring the network back
            }
        }

        return new TextureUpdateResult(TextureUpdateStatus.Incomplete, manifest, missing);
    }

    /// <summary>Reads the published manifest alone; null when it cannot be had or parsed.</summary>
    public async Task<TextureManifest?> FetchManifestAsync(CancellationToken cancellation)
    {
        var bytes = await GetAsync("manifest.json", cancellation).ConfigureAwait(false);
        try
        {
            return bytes is null ? null : TextureManifest.Parse(System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Returns how many textures are still missing afterwards, and whether it gave up on the network.</summary>
    private async Task<(int Missing, bool Outage)> SyncAsync(TextureManifest manifest, IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation)
    {
        var delta = cache.Diff(manifest, include);
        cache.Remove(delta.ToDelete);
        cache.KeepDictionaries(manifest);
        int done = 0, failed = 0, unansweredInARow = 0;
        long bytesDone = 0;

        // Dictionaries first: a texture compressed against one is useless without it.
        var unavailable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dictionary in delta.Dictionaries)
        {
            var bytes = await GetAsync("dict/" + dictionary.Name + ".zst", cancellation).ConfigureAwait(false);
            if (bytes is null || !cache.StoreDictionary(dictionary, bytes))
            {
                unavailable.Add(dictionary.Name);
            }
            else
            {
                bytesDone += dictionary.Size;
            }
        }

        // A texture naming a dictionary the manifest does not list could never be read: count it
        // as failed instead of storing a file the cache would then hide.
        unavailable.UnionWith(delta.ToDownload
            .Where(texture => texture.Dictionary is not null && manifest.DictionaryOf(texture) is null)
            .Select(texture => texture.Dictionary!));

        cache.Flush();
        progress?.Report(new TextureDownloadProgress(0, delta.ToDownload.Count, 0, delta.DownloadBytes));
        const int FlushEvery = 128;
        try
        {
            await Parallel.ForEachAsync<TextureManifestEntry>(
            priority is null ? delta.ToDownload : delta.ToDownload.OrderBy(entry => priority(entry.Path)).ThenBy(entry => entry.Path, StringComparer.Ordinal),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = cancellation },
            async (entry, token) =>
            {
                lock (storeGate)
                {
                    if (unansweredInARow >= OutageAfter)
                    {
                        failed++;
                        return;
                    }
                }

                var asked = entry.Dictionary is null || !unavailable.Contains(entry.Dictionary);
                var bytes = asked ? await GetAsync("tex/" + entry.Path + ".zst", token).ConfigureAwait(false) : null;
                lock (storeGate)
                {
                    // In order of completion: downloads already in flight when the count is reached
                    // still finish, and any one that arrives resumes the rest.
                    unansweredInARow = bytes is not null ? 0 : asked ? unansweredInARow + 1 : unansweredInARow;
                    if (bytes is not null && cache.Store(entry, bytes))
                    {
                        done++;
                        bytesDone += entry.Size;
                        stored?.Invoke(entry);
                        if (done % FlushEvery == 0)
                        {
                            cache.Flush();
                        }

                        progress?.Report(new TextureDownloadProgress(done, delta.ToDownload.Count, bytesDone, delta.DownloadBytes));
                    }
                    else
                    {
                        failed++;
                    }
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            // Also on cancellation: what was stored stays stored.
            lock (storeGate)
            {
                cache.Flush();
            }
        }

        return (failed, unansweredInARow >= OutageAfter);
    }

    /// <summary>GET with retries; null when the file cannot be had.</summary>
    private async Task<byte[]?> GetAsync(string relativePath, CancellationToken cancellation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Plain HTTP/1.1 on purpose: against GitHub's raw host HTTP/2 measured 10-20 % slower.
                using var response = await http.GetAsync(new Uri(baseAddress, relativePath), cancellation).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
                }

                // 4xx other than throttling will not get better by asking again.
                if ((int)response.StatusCode is >= 400 and < 500 and not 408 and not 429)
                {
                    return null;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // a request timeout, not the caller cancelling
            }

            if (attempt == Attempts)
            {
                return null;
            }

            await Task.Delay(retryDelay(attempt), cancellation).ConfigureAwait(false);
        }
    }
}
