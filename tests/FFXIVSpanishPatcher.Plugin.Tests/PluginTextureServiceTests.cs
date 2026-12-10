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
    private readonly string directory = Path.Combine(Path.GetTempPath(), "plugin-textures-" + Guid.NewGuid().ToString("N"));
    private readonly Server server = new();

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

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

    [Fact]
    public async Task ACancelledDownload_Throws_AndDoesNotStayWorking()
    {
        server.Publish(("ui/a.tex", "a"));
        using var service = Create();
        service.Initialize();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DownloadAsync(null, new CancellationToken(canceled: true)));

        Assert.Equal(TextureStatusKind.Problem, service.Status.Kind);
    }

    [Fact]
    public void ANewService_KnowsNothingAndHasNoCache()
    {
        using var service = Create();
        service.Initialize();

        Assert.Equal(TextureStatusKind.Idle, service.Status.Kind);
        Assert.Equal(string.Empty, service.SetId);
        Assert.Null(service.PublishedSetId);
        Assert.False(service.HasCache);
        Assert.False(service.ConsumeChanged());
    }

    [Fact]
    public async Task Check_ReadsTheManifestButDownloadsNoTexture()
    {
        server.Publish(("ui/a.tex", "a"), ("ui/b.tex", "b"));
        using var service = Create();
        service.Initialize();

        service.StartCheck();
        await service.Running;

        Assert.Equal(["manifest.json"], server.Requests);
        Assert.False(service.HasCache);
        Assert.Equal(TextureStatusKind.UpdateAvailable, service.Status.Kind);
        Assert.Contains("2", service.Status.Message);
        Assert.NotNull(service.PublishedSetId);
        Assert.True(service.ConsumeChanged());      // the installed mod is now behind what is published
        Assert.False(service.ConsumeChanged());
    }

    [Fact]
    public async Task Download_FillsTheCacheAndMatchesWhatIsPublished()
    {
        server.Publish(("ui/a.tex", "a"), ("ui/b.tex", "bb"));
        using var service = Create();
        service.Initialize();
        var reports = new List<string>();

        var complete = await service.DownloadAsync(reports.Add, None);

        Assert.True(complete);
        Assert.True(service.HasCache);
        Assert.Equal(3, service.CacheBytes);
        Assert.Equal(service.PublishedSetId, service.SetId);
        Assert.Equal(TextureStatusKind.Ready, service.Status.Kind);
        Assert.Contains(reports, line => line.StartsWith("Descargando texturas", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Check_APublishedEntryTheCacheRefuses_IsNotAPendingDownloadForever()
    {
        server.Publish(("ui/a.tex", "a"), ("exd/addon_0_en.exd", "b"));
        using var service = Create();
        service.Initialize();
        await service.DownloadAsync(null, None);

        service.StartCheck();
        await service.Running;

        Assert.Equal(TextureStatusKind.Ready, service.Status.Kind);
        Assert.Equal(service.PublishedSetId, service.SetId);
    }

    [Fact]
    public async Task Check_WithAnUpToDateCache_AnnouncesNothing()
    {
        server.Publish(("ui/a.tex", "a"));
        using (var first = Create())
        {
            first.Initialize();
            await first.DownloadAsync(null, None);
        }

        using var service = Create();
        service.Initialize();        // a new plugin load over the same cache
        service.StartCheck();
        await service.Running;

        Assert.Equal(TextureStatusKind.Ready, service.Status.Kind);
        Assert.Equal(service.PublishedSetId, service.SetId);
        Assert.False(service.ConsumeChanged());
    }

    [Fact]
    public async Task Check_AfterATextureChanges_AnnouncesIt()
    {
        server.Publish(("ui/a.tex", "old"));
        using var service = Create();
        service.Initialize();
        await service.DownloadAsync(null, None);
        var cached = service.SetId;

        server.Publish(("ui/a.tex", "new"));
        service.StartCheck();
        await service.Running;

        Assert.Equal(cached, service.SetId);                 // still the old textures on disk
        Assert.NotEqual(cached, service.PublishedSetId);
        Assert.True(service.ConsumeChanged());
    }

    [Fact]
    public async Task Check_AnUnreachableRepository_IsAProblemAndAnnouncesNothing()
    {
        using var service = Create();
        service.Initialize();

        service.StartCheck();
        await service.Running;

        Assert.Equal(TextureStatusKind.Problem, service.Status.Kind);
        Assert.Null(service.PublishedSetId);
        Assert.False(service.ConsumeChanged());
    }

    [Fact]
    public async Task Download_ThatCannotComplete_KeepsWhatItGot()
    {
        server.Publish(("ui/a.tex", "a"), ("ui/b.tex", "b"));
        server.Files.TryRemove("tex/ui/b.tex.zst", out _);
        using var service = Create();
        service.Initialize();

        var complete = await service.DownloadAsync(null, None);

        Assert.False(complete);
        Assert.True(service.HasCache);                        // a.tex is usable
        Assert.NotEqual(service.PublishedSetId, service.SetId);
        Assert.Equal(TextureStatusKind.Problem, service.Status.Kind);
    }

    [Fact]
    public async Task Purge_EmptiesTheCacheAndForgetsWhatWasPublished()
    {
        server.Publish(("ui/a.tex", "a"));
        using var service = Create();
        service.Initialize();
        await service.DownloadAsync(null, None);

        service.Purge();

        Assert.False(service.HasCache);
        Assert.Equal(0, service.CacheBytes);
        Assert.Null(service.PublishedSetId);
        Assert.Empty(new TextureCache(directory).Entries());
    }

    [Theory]
    // textures off: the mod carries none, whatever is cached or published
    [InlineData(false, false, "cached", "published", "")]
    // just ticked, nothing known: a value that differs from "no textures", so a regeneration is asked for
    [InlineData(true, false, "", null, TextureSetPlan.Pending)]
    // ticked with a cache and no news from the repository: carry the cache
    [InlineData(true, false, "cached", null, "cached")]
    // the repository has a newer set: ask for it
    [InlineData(true, false, "cached", "published", "published")]
    // a regeneration already tried: settle for what the cache has, even if it is behind
    [InlineData(true, true, "cached", "published", "cached")]
    [InlineData(true, true, "", "published", "")]
    public void DesiredSet(bool include, bool attempted, string cached, string? published, string expected)
        => Assert.Equal(expected, TextureSetPlan.Desired(include, attempted, cached, published));

    private static BuildFingerprint Fingerprint(string textureSetId) => new(
        SchemaVersion: 1,
        PluginAssemblyVersion: "0.7.0.0",
        CorpusSha256: "corpus",
        RecommendedGameVersion: "2026.11.03.0000.0000",
        InstalledGameVersion: "2026.11.03.0000.0000",
        CategorySchemaVersion: 1,
        PackageFormatVersion: 4,
        ModIdentity: "FFXIVSpanish",
        SuccessfulPayloadId: Guid.NewGuid().ToString("N"),
        CompletedAtUtc: DateTimeOffset.UtcNow)
    {
        TextureSetId = textureSetId,
    };

    [Fact]
    public void Fingerprint_ADifferentTextureSetRequiresRegeneration()
    {
        Assert.False(Fingerprint("set-1").RequiresRegenerationComparedTo(Fingerprint("set-1")));
        Assert.True(Fingerprint("set-2").RequiresRegenerationComparedTo(Fingerprint("set-1")));
        Assert.True(Fingerprint(string.Empty).RequiresRegenerationComparedTo(Fingerprint("set-1")));     // textures switched off
    }

    [Fact]
    public void Planner_TexturesAlreadyCachedAtLoad_RegenerateAutomatically()
    {
        var decision = RegenerationPlanner.Decide(
            Fingerprint("set-2"), Fingerprint("set-1"), autoRegenerationEnabled: true, installationMissing: false, texturesReady: true);

        Assert.Equal(RegenerationDecisionKind.RegenerationRequired, decision.Kind);
    }

    [Theory]
    [InlineData(true, false)]    // found or fetched with the game running: the next load applies them
    [InlineData(false, true)]    // automatic regeneration switched off
    [InlineData(false, false)]
    public void Planner_TexturesAlone_WaitForTheUser(bool autoRegenerationEnabled, bool texturesReady)
    {
        var decision = RegenerationPlanner.Decide(
            Fingerprint("set-2"), Fingerprint("set-1"), autoRegenerationEnabled, installationMissing: false, texturesReady);

        Assert.Equal(RegenerationDecisionKind.TexturesPending, decision.Kind);
        Assert.False(decision.RequiresBuild);
    }

    [Fact]
    public void Planner_TexturesAndCorpusChanged_StillRegeneratesAutomatically()
    {
        var desired = Fingerprint("set-2") with { CorpusSha256 = "new-corpus" };

        Assert.Equal(
            RegenerationDecisionKind.RegenerationRequired,
            RegenerationPlanner.Decide(desired, Fingerprint("set-1"), autoRegenerationEnabled: true, installationMissing: false).Kind);
    }

    [Fact]
    public void Fingerprint_SavedBeforeTexturesExisted_MatchesNoTextures()
    {
        var saved = Fingerprint(string.Empty) with { TextureSetId = null! };     // what an old config deserializes to

        Assert.False(Fingerprint(string.Empty).RequiresRegenerationComparedTo(saved));
    }

    [Fact]
    public void Configuration_TexturesAreOffByDefaultAndSurviveMigration()
    {
        Assert.False(new PluginConfiguration().IncludeTextures);
        Assert.True(PluginConfiguration.Migrate(new PluginConfiguration { Version = 1, IncludeTextures = true }).IncludeTextures);
    }
}
