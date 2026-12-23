using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class TextureDownloaderTests : IDisposable
{
    private static readonly Uri Base = new("https://textures.test/main/");
    private readonly string directory = Path.Combine(Path.GetTempPath(), "texture-download-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServer server = new();

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Serves files by relative path; a path can be made to fail a number of times first.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public ConcurrentDictionary<string, byte[]> Files { get; } = new();
        public ConcurrentDictionary<string, int> FailuresLeft { get; } = new();
        public ConcurrentBag<string> Requests { get; } = [];
        public Action<string>? OnRequest { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = Base.MakeRelativeUri(request.RequestUri!).ToString();
            Requests.Add(path);
            OnRequest?.Invoke(path);
            cancellationToken.ThrowIfCancellationRequested();
            if (FailuresLeft.TryGetValue(path, out var left) && left > 0)
            {
                FailuresLeft[path] = left - 1;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(Files.TryGetValue(path, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        public TextureManifestEntry Publish(string gamePath, string content)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            Files["tex/" + gamePath + ".zst"] = bytes;
            return new TextureManifestEntry(gamePath, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, "vanilla", "source");
        }

        public void PublishManifest(params TextureManifestEntry[] entries) =>
            Files["manifest.json"] = System.Text.Encoding.UTF8.GetBytes(new TextureManifest(TextureManifest.CurrentSchema, entries).ToJson());
    }

    private (TextureDownloader Downloader, TextureCache Cache) Create()
    {
        var cache = new TextureCache(directory);
        return (new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero), cache);
    }

    [Fact]
    public async Task Update_DownloadsEverythingThenNothing()
    {
        server.PublishManifest(server.Publish("ui/a.tex", "a"), server.Publish("ui/b.tex", "bb"));
        var (downloader, cache) = Create();
        var reports = new List<TextureDownloadProgress>();

        var first = await downloader.UpdateAsync(new SynchronousProgress(reports.Add), TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, first.Status);
        Assert.Equal(2, cache.Entries().Count);
        Assert.Equal(new TextureDownloadProgress(2, 2, 3, 3), reports[^1]);

        server.Requests.Clear();
        var second = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, second.Status);
        Assert.Equal(["manifest.json"], server.Requests);
    }

    [Fact]
    public async Task Update_TellsOfEachTextureAsItIsStored()
    {
        server.PublishManifest(server.Publish("ui/a.tex", "a"), server.Publish("ui/b.tex", "bb"));
        var cache = new TextureCache(directory);
        var stored = new List<string>();
        var downloader = new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero, stored: entry =>
        {
            // Usable the moment it is told: the file is already in place.
            Assert.True(File.Exists(cache.FilePath(entry.Path)));
            lock (stored)
            {
                stored.Add(entry.Path);
            }
        });

        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(["ui/a.tex", "ui/b.tex"], stored.Order());
    }

    [Fact]
    public async Task Update_AsksForTheMostWantedFirst()
    {
        server.PublishManifest(
            server.Publish("ui/a.tex", "a"), server.Publish("ui/b.tex", "b"), server.Publish("ui/c.tex", "c"), server.Publish("ui/d.tex", "d"));
        var downloader = new TextureDownloader(
            new HttpClient(server), Base, new TextureCache(directory), _ => TimeSpan.Zero, parallelism: 1,
            priority: path => path is "ui/c.tex" or "ui/d.tex" ? 0 : 1);
        var asked = new List<string>();
        server.OnRequest = asked.Add;

        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        // Same priority keeps path order.
        Assert.Equal(["manifest.json", "tex/ui/c.tex.zst", "tex/ui/d.tex.zst", "tex/ui/a.tex.zst", "tex/ui/b.tex.zst"], asked);
    }

    [Fact]
    public async Task Only_wanted_textures_are_downloaded()
    {
        var gone = server.Publish("ui/gone.tex", "g");
        server.PublishManifest(server.Publish("ui/a.tex", "a"), gone);
        var (all, cache) = Create();
        await all.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        // Turned off: what is cached stays, even when a newer one is published.
        server.PublishManifest(server.Publish("ui/a.tex", "newer"), server.Publish("ui/b.tex", "b"), server.Publish("ui/c.tex", "c"));
        var some = new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero, wanted: published => published.Textures.Where(entry => entry.Path == "ui/b.tex"));
        var result = await some.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, result.Status);
        Assert.Equal(["ui/a.tex", "ui/b.tex"], cache.Entries().Select(entry => entry.Path).Order());
        Assert.Equal(1, cache.Entries().Single(entry => entry.Path == "ui/a.tex").Size);
    }

    [Fact]
    public async Task Update_FetchesOnlyTheDeltaAndDropsWhatIsGone()
    {
        var kept = server.Publish("ui/kept.tex", "kept");
        server.PublishManifest(kept, server.Publish("ui/gone.tex", "gone"));
        var (downloader, cache) = Create();
        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        server.PublishManifest(kept, server.Publish("ui/added.tex", "added"));
        server.Requests.Clear();
        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, result.Status);
        Assert.Equal(["manifest.json", "tex/ui/added.tex.zst"], server.Requests.Order());
        Assert.Equal(["ui/added.tex", "ui/kept.tex"], cache.Entries().Select(t => t.Path).Order());
        Assert.False(File.Exists(cache.FilePath("ui/gone.tex")));
    }

    [Fact]
    public async Task Update_RetriesATransientFailure()
    {
        server.PublishManifest(server.Publish("ui/a.tex", "a"));
        server.FailuresLeft["tex/ui/a.tex.zst"] = 2;
        var (downloader, cache) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, result.Status);
        Assert.Single(cache.Entries());
    }

    [Fact]
    public async Task Update_ResumesAfterAnInterruptedRun()
    {
        var a = server.Publish("ui/a.tex", "a");
        var b = server.Publish("ui/b.tex", "b");
        server.PublishManifest(a, b);
        server.Files.TryRemove("tex/ui/b.tex.zst", out var bBytes);     // b is unreachable for now
        var (downloader, cache) = Create();

        var interrupted = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal((TextureUpdateStatus.Incomplete, 1), (interrupted.Status, interrupted.Missing));
        Assert.Equal([a], cache.Entries());

        server.Files["tex/ui/b.tex.zst"] = bBytes!;
        server.Requests.Clear();
        var resumed = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, resumed.Status);
        Assert.DoesNotContain("tex/ui/a.tex.zst", server.Requests);
    }

    [Fact]
    public async Task Update_AHashMismatchIsRetriedAgainstAFreshManifest()
    {
        // The manifest read first is stale: the file on the server already has newer content.
        var stale = server.Publish("ui/a.tex", "old");
        server.PublishManifest(stale);
        var fresh = server.Publish("ui/a.tex", "new");
        var manifestReads = 0;
        server.OnRequest = path =>
        {
            if (path == "manifest.json" && ++manifestReads == 2)
            {
                server.PublishManifest(fresh);
            }
        };
        var (downloader, cache) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, result.Status);
        Assert.Equal([fresh], cache.Entries());
    }

    [Fact]
    public async Task Update_NeverStoresCorruptBytes()
    {
        var entry = server.Publish("ui/a.tex", "right");
        server.PublishManifest(entry);
        server.Files["tex/ui/a.tex.zst"] = "wrong"u8.ToArray();
        var (downloader, cache) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal((TextureUpdateStatus.Incomplete, 1), (result.Status, result.Missing));
        Assert.Empty(cache.Entries());
    }

    private TextureDictionaryEntry PublishDictionary(string name, string content)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        server.Files["dict/" + name + ".zst"] = bytes;
        return new TextureDictionaryEntry(name, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length);
    }

    private void PublishManifest(TextureDictionaryEntry dictionary, params TextureManifestEntry[] entries) =>
        server.Files["manifest.json"] = System.Text.Encoding.UTF8.GetBytes(
            new TextureManifest(TextureManifest.CurrentSchema, entries, [dictionary]).ToJson());

    [Fact]
    public async Task Update_FetchesADictionaryOnceAndDropsItWithItsLastTexture()
    {
        var dictionary = PublishDictionary("zone-1", "dictionary");
        var a = server.Publish("ui/a.tex", "a") with { Dictionary = "zone-1" };
        var b = server.Publish("ui/b.tex", "bb") with { Dictionary = "zone-1" };
        var plain = server.Publish("ui/c.tex", "ccc");
        PublishManifest(dictionary, a, plain);
        var (downloader, cache) = Create();

        Assert.Equal(TextureUpdateStatus.Complete, (await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken)).Status);
        Assert.Equal(2, cache.Entries().Count);
        Assert.True(File.Exists(cache.DictionaryPath("zone-1")));
        Assert.Equal(1 + 3 + dictionary.Size, cache.SizeBytes());

        // A second texture of the same style does not fetch the dictionary again.
        server.Requests.Clear();
        PublishManifest(dictionary, a, b, plain);
        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);
        Assert.DoesNotContain("dict/zone-1.zst", server.Requests);
        Assert.Equal(3, new TextureCache(directory).Entries().Count);

        // With no texture left that uses it, the dictionary goes too.
        server.PublishManifest(plain);
        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);
        Assert.False(File.Exists(cache.DictionaryPath("zone-1")));
        Assert.Single(cache.Entries());
    }

    [Fact]
    public async Task Update_ADictionaryFetchedInARunThatStoredNothingIsNotFetchedAgain()
    {
        var dictionary = PublishDictionary("zone-1", "dictionary");
        var a = server.Publish("ui/a.tex", "a") with { Dictionary = "zone-1" };
        PublishManifest(dictionary, a);
        server.Files.TryRemove("tex/ui/a.tex.zst", out var texture);      // the texture cannot be had this time
        var (downloader, cache) = Create();

        Assert.Equal(TextureUpdateStatus.Incomplete, (await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken)).Status);
        Assert.True(File.Exists(cache.DictionaryPath("zone-1")));

        server.Files["tex/ui/a.tex.zst"] = texture!;
        server.Requests.Clear();
        Assert.Equal(TextureUpdateStatus.Complete, (await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken)).Status);
        Assert.DoesNotContain("dict/zone-1.zst", server.Requests);
        Assert.Single(cache.Entries());
    }

    [Fact]
    public async Task Update_ATextureWhoseDictionaryCannotBeHadIsNotStored()
    {
        var dictionary = PublishDictionary("zone-1", "dictionary");
        server.Files.TryRemove("dict/zone-1.zst", out _);
        var needs = server.Publish("ui/a.tex", "a") with { Dictionary = "zone-1" };
        var plain = server.Publish("ui/c.tex", "ccc");
        PublishManifest(dictionary, needs, plain);
        var (downloader, cache) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Incomplete, result.Status);
        Assert.Equal(["ui/c.tex"], cache.Entries().Select(t => t.Path));
        Assert.DoesNotContain("tex/ui/a.tex.zst", server.Requests);
    }

    [Fact]
    public async Task Update_ATextureWhoseDictionaryTheManifestDoesNotListIsNotStored()
    {
        var needs = server.Publish("ui/a.tex", "a") with { Dictionary = "zone-1" };
        var plain = server.Publish("ui/c.tex", "ccc");
        server.PublishManifest(needs, plain);
        var (downloader, cache) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Incomplete, result.Status);
        Assert.Equal(["ui/c.tex"], cache.Entries().Select(t => t.Path));
        Assert.DoesNotContain("tex/ui/a.tex.zst", server.Requests);
    }

    [Fact]
    public async Task Update_AnUnknownSchemaDownloadsNothing()
    {
        server.Files["manifest.json"] = """{"schema": 99, "textures": []}"""u8.ToArray();
        var (downloader, _) = Create();

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.UnsupportedManifest, result.Status);
        Assert.Equal(["manifest.json"], server.Requests);
    }

    [Fact]
    public async Task Update_NoManifestIsIncomplete()
    {
        var (downloader, _) = Create();

        Assert.Equal(TextureUpdateStatus.Incomplete, (await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Update_CancellingKeepsWhatWasAlreadyStored()
    {
        var a = server.Publish("ui/a.tex", "a");
        server.PublishManifest(a);
        var (downloader, cache) = Create();
        await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        server.PublishManifest(a, server.Publish("ui/b.tex", "b"));
        using var cancel = new CancellationTokenSource();
        server.OnRequest = path =>
        {
            if (path.StartsWith("tex/", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.UpdateAsync(cancellation: cancel.Token));

        Assert.Equal([a], cache.Entries());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Update_NeverRunsMoreDownloadsAtOnceThanAsked(int parallelism)
    {
        var entries = Enumerable.Range(0, 12).Select(i => server.Publish($"ui/{i}.tex", $"texture {i}")).ToArray();
        server.PublishManifest(entries);
        int inFlight = 0, peak = 0;
        var gate = new Lock();
        using var allBusy = new ManualResetEventSlim();
        server.OnRequest = path =>
        {
            if (!path.StartsWith("tex/", StringComparison.Ordinal))
            {
                return;
            }

            lock (gate)
            {
                peak = Math.Max(peak, ++inFlight);
                if (inFlight == parallelism)
                {
                    allBusy.Set();
                }
            }

            // Hold each download until every worker is busy: a sleep alone let one worker drain
            // the queue on a slow runner before the thread pool started the others.
            allBusy.Wait(TimeSpan.FromSeconds(10));
            Thread.Sleep(5);        // leave room for a worker beyond the limit to show up
            lock (gate)
            {
                inFlight--;
            }
        };
        var cache = new TextureCache(directory);
        var downloader = new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero, parallelism);

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Complete, result.Status);
        Assert.Equal(parallelism, peak);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public async Task Update_StopsAskingOnceTheNetworkIsGone(int parallelism)
    {
        var entries = Enumerable.Range(0, 100).Select(i => server.Publish($"ui/{i:D3}.tex", "t" + i)).ToArray();
        server.PublishManifest(entries);
        foreach (var entry in entries)
        {
            server.FailuresLeft["tex/" + entry.Path + ".zst"] = int.MaxValue;
        }

        var cache = new TextureCache(directory);
        var downloader = new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero, parallelism);

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(TextureUpdateStatus.Incomplete, result.Status);
        Assert.Equal(100, result.Missing);
        // Eight in a row, plus at most the downloads already in flight when the eighth came back.
        var asked = server.Requests.Where(path => path.StartsWith("tex/", StringComparison.Ordinal)).Distinct().Count();
        Assert.InRange(asked, 8, 8 + parallelism - 1);
        Assert.Single(server.Requests, path => path == "manifest.json");
    }

    [Fact]
    public async Task Update_ADownloadThatArrivesStartsTheCountAgain()
    {
        // Seven lost, one good, over and over: never eight in a row, so every file is asked for.
        var entries = Enumerable.Range(0, 32).Select(i => server.Publish($"ui/{i:D3}.tex", "t" + i)).ToArray();
        server.PublishManifest(entries);
        foreach (var entry in entries.Where((_, i) => i % 8 != 7))
        {
            server.Files.TryRemove("tex/" + entry.Path + ".zst", out _);
        }

        var cache = new TextureCache(directory);
        var downloader = new TextureDownloader(new HttpClient(server), Base, cache, _ => TimeSpan.Zero, parallelism: 1);

        var result = await downloader.UpdateAsync(cancellation: TestContext.Current.CancellationToken);

        Assert.Equal(28, result.Missing);
        Assert.Equal(4, cache.Entries().Count);
        Assert.Equal(32, server.Requests.Where(path => path.StartsWith("tex/", StringComparison.Ordinal)).Distinct().Count());
    }

    /// <summary>Progress&lt;T&gt; posts to the thread pool; tests need the reports in order, right away.</summary>
    private sealed class SynchronousProgress(Action<TextureDownloadProgress> report) : IProgress<TextureDownloadProgress>
    {
        public void Report(TextureDownloadProgress value) => report(value);
    }
}
