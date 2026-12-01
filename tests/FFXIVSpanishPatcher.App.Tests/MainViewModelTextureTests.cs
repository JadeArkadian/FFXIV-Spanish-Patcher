using Avalonia.Headless.XUnit;
using FFXIVSpanishPatcher.App.Services;
using FFXIVSpanishPatcher.App.ViewModels;
using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.App.Tests;

public sealed class MainViewModelTextureTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ffxivsp-app-textures-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Texture service whose download finishes only when the test says so.</summary>
    private sealed class FakeTextureService : ITextureService
    {
        public TaskCompletionSource<TextureUpdateResult> Pending { get; private set; } = new();
        public int Updates { get; private set; }
        public int Purges { get; private set; }
        public CancellationToken LastCancellation { get; private set; }
        public string CachePath => "texture-cache";

        public Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation)
        {
            Updates++;
            LastCancellation = cancellation;
            Pending = new TaskCompletionSource<TextureUpdateResult>();
            return Pending.Task;
        }

        public long CacheBytes() => 2 * 1048576;

        public void Purge() => Purges++;

        public static TextureUpdateResult Complete() => new(
            TextureUpdateStatus.Complete,
            new TextureManifest(TextureManifest.CurrentSchema, [new TextureManifestEntry("ui/a.tex", "hash", 1, "vanilla", "source")]),
            0);
    }

    private sealed class NullShell : IShellServices
    {
        public Task<string?> PickGameFolderAsync() => Task.FromResult<string?>(null);
        public Task CopyToClipboardAsync(string text) => Task.CompletedTask;
        public void RevealInFileManager(string path)
        {
        }
    }

    /// <summary>A view model that could generate right now: valid game path, corpus loaded, one category on.</summary>
    private MainViewModel ReadyViewModel(FakeTextureService textures)
    {
        var game = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(game, "sqpack", "ffxiv"));
        File.WriteAllText(Path.Combine(game, "ffxivgame.ver"), "2026.11.03.0000.0000" + Environment.NewLine);
        var viewModel = new MainViewModel(
            new NullShell(),
            new ListTranslationSource([]),
            recommendedGameVersion: null,
            updateCheckService: NullUpdateCheckService.Instance,
            outputFolder: Path.Combine(root, "out"),
            textureService: textures)
        {
            TranslationsReady = true,
            GamePath = root,
        };
        viewModel.Categories.Add(new CategoryViewModel(new CategoryInfo("items", "Objetos", "Objetos"), count: 1) { IsSelected = true });
        return viewModel;
    }

    [AvaloniaFact]
    public void Textures_AreOffByDefaultAndNothingIsDownloaded()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        Assert.False(viewModel.IncludeTextures);
        Assert.Equal(0, textures.Updates);
        Assert.True(viewModel.GenerateModCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Textures_BlockGeneratingUntilTheDownloadCompletes()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        viewModel.IncludeTextures = true;

        Assert.Equal(1, textures.Updates);
        Assert.True(viewModel.IsTextureDownloadRunning);
        Assert.False(viewModel.GenerateModCommand.CanExecute(null));

        textures.Pending.SetResult(FakeTextureService.Complete());
        await Task.Yield();

        Assert.True(viewModel.TexturesReady);
        Assert.False(viewModel.IsTextureDownloadRunning);
        Assert.True(viewModel.GenerateModCommand.CanExecute(null));
        Assert.Contains("Texturas listas", viewModel.TextureStatusText);
    }

    [AvaloniaFact]
    public void Textures_UncheckingCancelsTheDownloadAndUnblocksGenerating()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        viewModel.IncludeTextures = false;

        Assert.True(textures.LastCancellation.IsCancellationRequested);
        Assert.True(viewModel.GenerateModCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Textures_AnIncompleteDownloadKeepsGeneratingBlockedAndSaysWhy()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        textures.Pending.SetResult(new TextureUpdateResult(TextureUpdateStatus.Incomplete, TextureManifest.Empty, Missing: 3));
        await Task.Yield();

        Assert.False(viewModel.TexturesReady);
        Assert.False(viewModel.GenerateModCommand.CanExecute(null));
        Assert.Contains("3", viewModel.TextureStatusText);
    }

    [AvaloniaFact]
    public async Task Textures_AnUnsupportedManifestAsksToUpdateThePatcher()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        textures.Pending.SetResult(new TextureUpdateResult(TextureUpdateStatus.UnsupportedManifest, new TextureManifest(2, []), 0));
        await Task.Yield();

        Assert.False(viewModel.TexturesReady);
        Assert.Contains("versión más nueva", viewModel.TextureStatusText);
    }

    [AvaloniaFact]
    public async Task PurgeTextureCache_EmptiesTheCacheAndUnchecksTheBox()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;
        textures.Pending.SetResult(FakeTextureService.Complete());
        await Task.Yield();

        viewModel.PurgeTextureCacheCommand.Execute(null);

        Assert.Equal(1, textures.Purges);
        Assert.False(viewModel.IncludeTextures);
        Assert.False(viewModel.TexturesReady);
    }

    [AvaloniaFact]
    public void PurgeTextureCache_IsUnavailableWhileDownloading()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        viewModel.IncludeTextures = true;

        Assert.False(viewModel.PurgeTextureCacheCommand.CanExecute(null));
    }
}
