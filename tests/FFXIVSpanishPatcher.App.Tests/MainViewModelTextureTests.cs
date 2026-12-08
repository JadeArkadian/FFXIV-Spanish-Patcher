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

    /// <summary>Texture service that answers at once with whatever the test set up.</summary>
    private sealed class FakeTextureService : ITextureService
    {
        public TextureUpdateResult Result { get; set; } = Complete();
        public long Bytes { get; set; }
        public int Updates { get; private set; }
        public int Purges { get; private set; }
        public string CachePath => "texture-cache";

        public Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation)
        {
            Updates++;
            if (Result.Status == TextureUpdateStatus.Complete)
            {
                Bytes = 2 * 1048576;
            }

            return Task.FromResult(Result);
        }

        public long CacheBytes() => Bytes;

        public void Purge()
        {
            Purges++;
            Bytes = 0;
        }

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
        File.WriteAllBytes(Path.Combine(game, "sqpack", "ffxiv", "000000.win32.index"), []);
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
    public void Textures_AreOffByDefault()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        Assert.False(viewModel.IncludeTextures);
        Assert.True(viewModel.GenerateModCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Textures_TickingTheBoxDownloadsNothingAndKeepsGeneratingAvailable()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        viewModel.IncludeTextures = true;

        Assert.Equal(0, textures.Updates);
        Assert.True(viewModel.GenerateModCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Generate_WithTheBoxTicked_DownloadsTexturesFirst()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        await viewModel.GenerateModCommand.ExecuteAsync(null);

        Assert.Equal(1, textures.Updates);
        Assert.Contains(viewModel.Console, line => line.MessageText.Contains("Texturas traducidas listas", StringComparison.Ordinal));
        Assert.True(viewModel.HasTextureCache);
        Assert.Contains("2,0 MB", viewModel.TextureCacheLabel);
    }

    [AvaloniaFact]
    public async Task Generate_WithTheBoxClear_DownloadsNothing()
    {
        var textures = new FakeTextureService();
        var viewModel = ReadyViewModel(textures);

        await viewModel.GenerateModCommand.ExecuteAsync(null);

        Assert.Equal(0, textures.Updates);
    }

    [AvaloniaFact]
    public async Task Generate_WhenTexturesCannotAllBeHad_FailsInsteadOfBuildingWithoutThem()
    {
        var textures = new FakeTextureService { Result = new TextureUpdateResult(TextureUpdateStatus.Incomplete, TextureManifest.Empty, Missing: 3) };
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        await viewModel.GenerateModCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsResultError);
        Assert.Contains(viewModel.Console, line => line.MessageText.Contains("Faltan 3 texturas", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Generate_AnUnsupportedManifestAsksToUpdateThePatcher()
    {
        var textures = new FakeTextureService { Result = new TextureUpdateResult(TextureUpdateStatus.UnsupportedManifest, new TextureManifest(2, []), 0) };
        var viewModel = ReadyViewModel(textures);
        viewModel.IncludeTextures = true;

        await viewModel.GenerateModCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsResultError);
        Assert.Contains(viewModel.Console, line => line.MessageText.Contains("versión más nueva", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void PurgeButton_IsHiddenWhileTheCacheIsEmpty()
    {
        var viewModel = ReadyViewModel(new FakeTextureService());
        viewModel.Start();

        Assert.False(viewModel.HasTextureCache);
        Assert.False(viewModel.PurgeTextureCacheCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void PurgeButton_ShowsTheCacheSizeAndHidesAgainAfterPurging()
    {
        var textures = new FakeTextureService { Bytes = 5 * 1048576 };
        var viewModel = ReadyViewModel(textures);
        viewModel.Start();

        Assert.True(viewModel.HasTextureCache);
        Assert.Equal("Vaciar caché (5,0 MB)", viewModel.TextureCacheLabel);

        viewModel.PurgeTextureCacheCommand.Execute(null);

        Assert.Equal(1, textures.Purges);
        Assert.False(viewModel.HasTextureCache);
    }
}
