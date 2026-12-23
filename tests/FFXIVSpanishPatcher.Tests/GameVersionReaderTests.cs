using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class GameVersionReaderTests
{
    private const string GameVersion = "2026.06.18.0000.0000";

    [Fact]
    public void ResolveSqpackPath_AFolderThatOnlyHasAnFfxivChildIsNotTheGame()
    {
        // The launcher's own directory looks like this: ~/.xlcore/ffxiv.
        var launcher = Path.Combine(Path.GetTempPath(), "ffxivsp-launcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(launcher, "ffxiv"));
        try
        {
            Assert.Null(GameLocator.ResolveSqpackPath(launcher));
        }
        finally
        {
            Directory.Delete(launcher, recursive: true);
        }
    }

    [Fact]
    public void TryRead_ReadsFromValidInstallRoot()
    {
        using var install = TempGameInstall();

        var version = GameVersionReader.TryRead(install.Root);

        Assert.Equal(GameVersion, version);
    }

    [Fact]
    public void TryRead_ReadsFromSqpackPath()
    {
        using var install = TempGameInstall();

        var version = GameVersionReader.TryRead(install.Sqpack);

        Assert.Equal(GameVersion, version);
    }

    [Fact]
    public void TryRead_WhenTheVersionFileCannotBeRead_ReturnsNull()
    {
        using var install = TempGameInstall();
        // Held exclusively, as another process might hold it: every read fails.
        using var locked = new FileStream(
            Path.Combine(install.Root, "game", "ffxivgame.ver"),
            FileMode.Open,
            FileAccess.Read,
            FileShare.None);

        Assert.Null(GameVersionReader.TryRead(install.Root));
    }

    [Fact]
    public void TryRead_InvalidPath_ReturnsNull()
        => Assert.Null(GameVersionReader.TryRead(@"C:\does\not\exist\anywhere"));

    private static TempInstall TempGameInstall()
    {
        var root = Path.Combine(Path.GetTempPath(), "ffxivsp-game-" + Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "game");
        var sqpack = Path.Combine(game, "sqpack");
        Directory.CreateDirectory(Path.Combine(sqpack, "ffxiv"));
        File.WriteAllBytes(Path.Combine(sqpack, "ffxiv", "000000.win32.index"), []);
        File.WriteAllText(Path.Combine(game, "ffxivgame.ver"), GameVersion + Environment.NewLine);
        return new TempInstall(root, sqpack);
    }

    private sealed class TempInstall(string root, string sqpack) : IDisposable
    {
        public string Root { get; } = root;

        public string Sqpack { get; } = sqpack;

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
