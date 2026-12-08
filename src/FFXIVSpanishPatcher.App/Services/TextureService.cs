using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.App.Services;

/// <summary>
/// The translated textures the patcher can add to the mod: a local cache kept in step with the
/// published texture repository.
/// </summary>
public interface ITextureService
{
    /// <summary>Directory handed to the pipeline as <see cref="PatchRequest.TextureCachePath"/>.</summary>
    string CachePath { get; }

    /// <summary>Downloads whatever the cache lacks; safe to cancel and to call again.</summary>
    Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation);

    /// <summary>Bytes the cache takes on disk.</summary>
    long CacheBytes();

    /// <summary>Deletes every cached texture.</summary>
    void Purge();
}

/// <summary>Texture cache under the user's local application data, fed from the GitHub repository.</summary>
public sealed class GitHubTextureService(AppBuildInfo buildInfo, string? cachePath = null) : ITextureService
{
    // Bodies are buffered whole before their size is checked against the manifest: cap them.
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(60),
        MaxResponseContentBufferSize = TextureCodec.MaxDecompressedBytes,
    };

    public string CachePath { get; } = cachePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FFXIVSpanish Patcher",
        "TextureCache");

    public Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation)
        => new TextureDownloader(Client, new Uri(buildInfo.TextureRepositoryUrl), new TextureCache(CachePath)).UpdateAsync(progress, cancellation);

    public long CacheBytes() => new TextureCache(CachePath).SizeBytes();

    public void Purge() => new TextureCache(CachePath).Purge();
}
