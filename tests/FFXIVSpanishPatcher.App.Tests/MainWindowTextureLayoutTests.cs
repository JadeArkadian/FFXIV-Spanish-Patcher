using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FFXIVSpanishPatcher.App.Services;
using FFXIVSpanishPatcher.App.ViewModels;
using FFXIVSpanishPatcher.App.Views;
using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.App.Tests;

public sealed class MainWindowTextureLayoutTests
{
    private sealed class Shell : IShellServices
    {
        public Task<string?> PickGameFolderAsync() => Task.FromResult<string?>(null);
        public Task CopyToClipboardAsync(string text) => Task.CompletedTask;
        public void RevealInFileManager(string path)
        {
        }
    }

    private sealed class CachedTextures : ITextureService
    {
        public string CachePath => "texture-cache";
        public Task<TextureUpdateResult> UpdateAsync(IProgress<TextureDownloadProgress>? progress, CancellationToken cancellation)
            => Task.FromResult(new TextureUpdateResult(TextureUpdateStatus.Complete, TextureManifest.Empty, 0));
        public long CacheBytes() => 42 * 1048576;
        public void Purge()
        {
        }
    }

    private static (MainWindow Window, MainViewModel ViewModel) Show(double? width = null, double? height = null)
    {
        var viewModel = new MainViewModel(
            new Shell(),
            new ListTranslationSource([]),
            recommendedGameVersion: null,
            updateCheckService: NullUpdateCheckService.Instance,
            textureService: new CachedTextures())
        {
            TranslationsReady = true,
        };
        foreach (var category in CategoryCatalog.All)
        {
            viewModel.Categories.Add(new CategoryViewModel(category, count: 1234) { IsSelected = true });
        }

        var window = new MainWindow { DataContext = viewModel };
        if (width is { } w && height is { } h)
        {
            window.Width = w;
            window.Height = h;
        }

        window.Show();
        viewModel.Start();
        return (window, viewModel);
    }

    /// <summary>
    /// The whole "Contenido del mod" panel, texture option included, fits without scrolling. The one
    /// case left to the scroll bar is the advanced options open in the smallest window allowed.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ModContent_FitsWithoutScrolling(bool advancedOpen, bool smallestWindow)
    {
        var probe = new MainWindow();
        var (window, viewModel) = smallestWindow ? Show(probe.MinWidth, probe.MinHeight) : Show();
        viewModel.IsAdvancedOpen = advancedOpen;
        Dispatcher.UIThread.RunJobs();

        var scroll = window.FindControl<ScrollViewer>("ModContentScroll")!;
        Assert.True(
            scroll.Extent.Height <= scroll.Viewport.Height + 0.5,
            $"content {scroll.Extent.Height:F0} px in a {scroll.Viewport.Height:F0} px viewport");
        if (Environment.GetEnvironmentVariable("FFXIVSP_TEXTURE_SCREENSHOT") is { Length: > 0 } path)
        {
            window.CaptureRenderedFrame()!.Save(Path.Combine(path, (advancedOpen ? "open" : "closed") + (smallestWindow ? "-min" : string.Empty) + ".png"), PngBitmapEncoderOptions.Default);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void TextureOption_IsFlaggedAsNewAndOffersToPurgeOnlyWithACache()
    {
        var (window, viewModel) = Show();
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.FindControl<Border>("TextureNewBadge")!.IsVisible);
        Assert.False(window.FindControl<CheckBox>("IncludeTextures")!.IsChecked);
        var purge = window.FindControl<Button>("PurgeTextureCache")!;
        Assert.True(purge.IsVisible);
        Assert.Equal("Vaciar caché (42,0 MB)", purge.Content);

        viewModel.HasTextureCache = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(purge.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ModContent_IsLockedWhileGenerating()
    {
        var (window, viewModel) = Show();
        viewModel.IsAdvancedOpen = true;
        Dispatcher.UIThread.RunJobs();
        var categories = window.FindControl<StackPanel>("AdvancedPanel")!;
        var textures = window.FindControl<CheckBox>("IncludeTextures")!;
        Assert.True(categories.IsEffectivelyEnabled);
        Assert.True(textures.IsEffectivelyEnabled);

        viewModel.IsBusy = true;
        Dispatcher.UIThread.RunJobs();

        Assert.False(categories.IsEffectivelyEnabled);
        Assert.False(textures.IsEffectivelyEnabled);

        viewModel.IsBusy = false;
        Dispatcher.UIThread.RunJobs();

        Assert.True(categories.IsEffectivelyEnabled);
        Assert.True(textures.IsEffectivelyEnabled);
        window.Close();
    }
}
