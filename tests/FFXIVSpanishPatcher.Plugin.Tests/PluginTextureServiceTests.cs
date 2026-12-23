using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class PluginTextureServiceTests : IDisposable
{
    private static readonly Uri Base = new("https://textures.test/main/");
    private readonly string root = Directory.CreateTempSubdirectory("plugin-textures-").FullName;
    private string directory => Path.Combine(root, "cache");
    private readonly Server server = new();

    public void Dispose() => Directory.Delete(root, recursive: true);

    private sealed class Server : HttpMessageHandler
    {
        public ConcurrentDictionary<string, byte[]> Files { get; } = new();
        public ConcurrentQueue<string> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = Base.MakeRelativeUri(request.RequestUri!).ToString();
            Requests.Enqueue(path);
            return Task.FromResult(Files.TryGetValue(path, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        public void Publish(params (string Path, string Content)[] textures)
        {
            var entries = new List<TextureManifestEntry>();
            foreach (var (path, content) in textures)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(content);
                Files["tex/" + path + ".zst"] = bytes;
                entries.Add(new TextureManifestEntry(path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, "vanilla", "source"));
            }

            Files["manifest.json"] = System.Text.Encoding.UTF8.GetBytes(new TextureManifest(TextureManifest.CurrentSchema, entries).ToJson());
        }
    }

    private PluginTextureService Create() => new(directory, new HttpClient(server), Base, _ => TimeSpan.Zero);

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly HashSet<string> Titles = ["titulos"];
    private const string Title = "ui/icon/181000/en/181001.tex";
    private const string OtherTitle = "ui/icon/181000/en/181002_hr1.tex";
    private const string Video = "ui/icon/125000/en/125001.tex";

    private static void Ignore(TextureManifestEntry entry)
    {
    }

    [Fact]
    public async Task ACancelledDownload_Throws_AndDoesNotStayWorking()
    {
        server.Publish((Title, "a"));
        var service = Create();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DownloadAsync(Titles, null, Ignore, new CancellationToken(canceled: true)));

        Assert.Equal(TextureStatusKind.Idle, service.Status.Kind);
    }

    [Fact]
    public async Task Download_FetchesOnlyTheActiveCategories()
    {
        server.Publish((Title, "aa"), (Video, "b"));
        var service = Create();
        var stored = new List<string>();

        await service.DownloadAsync(Titles, null, entry => stored.Add(entry.Path), None);

        Assert.Equal([Title], stored);
        Assert.DoesNotContain("tex/" + Video + ".zst", server.Requests);
        Assert.Equal(2, service.CacheBytes);
        Assert.Equal(TextureStatusKind.Ready, service.Status.Kind);
    }

    [Theory]
    [InlineData(true, new[] { "ui/icon/181000/en/181002_hr1.tex", "ui/icon/181000/en/181003.tex" })]
    [InlineData(false, new[] { "ui/icon/181000/en/181002.tex", "ui/icon/181000/en/181003.tex" })]
    [InlineData(null, new[] { "ui/icon/181000/en/181002.tex", "ui/icon/181000/en/181002_hr1.tex", "ui/icon/181000/en/181003.tex" })]
    public async Task Download_FetchesOnlyTheSizeTheGameLoads(bool? highResolution, string[] expected)
    {
        // 181003 is published in one size alone: it is wanted whatever the resolution.
        server.Publish((OtherTitle, "high"), ("ui/icon/181000/en/181002.tex", "low"), ("ui/icon/181000/en/181003.tex", "only"));
        var service = Create();
        var stored = new List<string>();

        await service.DownloadAsync(Titles, highResolution, entry => stored.Add(entry.Path), None);

        Assert.Equal(expected, stored.Order(StringComparer.Ordinal));
        Assert.Equal(TextureStatusKind.Ready, service.Status.Kind);
        Assert.Equal(expected.Length, service.PublishedByCategory["titulos"]);
    }

    [Fact]
    public async Task Download_WithNoActiveCategory_NeverTouchesTheNetwork()
    {
        server.Publish((Title, "a"));
        var service = Create();

        await service.DownloadAsync(new HashSet<string>(), null, Ignore, None);

        Assert.Empty(server.Requests);
        Assert.Equal(TextureStatusKind.Idle, service.Status.Kind);
    }

    [Fact]
    public async Task Published_counts_by_category()
    {
        server.Publish((Title, "a"), (OtherTitle, "b"), ("ui/c.tex", "c"));
        var service = Create();
        Assert.Empty(service.PublishedByCategory);

        await service.DownloadAsync(Titles, null, Ignore, None);

        Assert.Equal(2, service.PublishedByCategory["titulos"]);
        Assert.Equal(1, service.PublishedByCategory["otros"]);
        Assert.False(service.PublishedByCategory.ContainsKey("videos"));
    }

    [Fact]
    public async Task Download_AnUnreachableRepository_IsAProblem()
    {
        var service = Create();

        await service.DownloadAsync(Titles, null, Ignore, None);

        Assert.Equal(TextureStatusKind.Problem, service.Status.Kind);
        Assert.Empty(service.PublishedByCategory);
    }

    [Fact]
    public async Task Download_ThatCannotComplete_KeepsWhatItGot()
    {
        server.Publish((Title, "a"), (OtherTitle, "b"));
        server.Files.TryRemove("tex/" + OtherTitle + ".zst", out _);
        var service = Create();

        await service.DownloadAsync(Titles, null, Ignore, None);

        Assert.Equal(1, service.CacheBytes);
        Assert.Equal(TextureStatusKind.Problem, service.Status.Kind);
    }

    [Fact]
    public async Task Purge_EmptiesTheCache()
    {
        server.Publish((Title, "a"));
        var service = Create();
        await service.DownloadAsync(Titles, null, Ignore, None);

        service.Purge();

        Assert.Equal(0, service.CacheBytes);
        Assert.Empty(new TextureCache(directory).Entries());
    }

    /// <summary>The lock file another game client holds while it writes the cache.</summary>
    private FileStream OtherClient() => new(directory + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public async Task Download_WaitsForAnotherClient_AndUsesWhatItStored()
    {
        server.Publish((Title, "a"), (OtherTitle, "b"));
        var stored = new List<string>();
        Task second;
        using (OtherClient())
        {
            second = Task.Run(() => Create().DownloadAsync(Titles, null, entry => stored.Add(entry.Path), None), TestContext.Current.CancellationToken);
            await Task.Delay(500, TestContext.Current.CancellationToken);
            Assert.Empty(server.Requests);
            await new TextureDownloader(new HttpClient(server), Base, new TextureCache(directory), wanted: published => published.Textures.Where(entry => entry.Path == Title))
                .UpdateAsync(cancellation: TestContext.Current.CancellationToken);
        }

        await second.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal([Title, OtherTitle], stored);
        Assert.Single(server.Requests, "tex/" + Title + ".zst");
        Assert.Equal(2, new TextureCache(directory).Entries().Count);
    }

    [Fact]
    public async Task Unloading_EndsTheWaitForAnotherClient()
    {
        server.Publish((Title, "a"));
        var service = Create();
        using var other = OtherClient();
        using var unloading = new CancellationTokenSource(300);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(
            () => service.DownloadAsync(Titles, null, Ignore, unloading.Token), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Equal(TextureStatusKind.Idle, service.Status.Kind);
    }

    /// <summary>It would delete the folder another client is writing to. It does not wait: unloading waits for it.</summary>
    [Fact]
    public async Task Purge_WhileAnotherClientDownloads_LeavesTheCache()
    {
        server.Publish((Title, "a"));
        var service = Create();
        await service.DownloadAsync(Titles, null, Ignore, None);
        using var other = OtherClient();

        Assert.Throws<IOException>(service.Purge);

        Assert.Single(new TextureCache(directory).Entries());
    }

    [Fact]
    public async Task ANewService_KnowsTheSizeOfTheCache()
    {
        server.Publish((Title, "abc"));
        await Create().DownloadAsync(Titles, null, Ignore, None);

        Assert.Equal(3, Create().CacheBytes);
    }
}
