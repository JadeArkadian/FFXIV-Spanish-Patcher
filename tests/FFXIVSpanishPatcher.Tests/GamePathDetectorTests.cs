using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class GamePathDetectorTests
{
    private const string GameVersion = "2026.06.18.0000.0000";

    [Fact]
    public void ParseSteamLibraryFolders_ExtractsAndUnescapesPaths()
    {
        const string vdf = """
        "libraryfolders"
        {
        	"0"
        	{
        		"path"		"C:\\Program Files (x86)\\Steam"
        		"apps" { "39210" "12345" }
        	}
        	"1"
        	{
        		"path"		"D:\\SteamLibrary"
        	}
        }
        """;

        var paths = GamePathDetector.ParseSteamLibraryFolders(vdf).ToArray();

        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], paths);
    }

    [Fact]
    public void ParseSteamLibraryFolders_NoPaths_ReturnsEmpty()
        => Assert.Empty(GamePathDetector.ParseSteamLibraryFolders("\"libraryfolders\" { }"));

    [Fact]
    public void ParseXlCoreGamePath_ExtractsGamePath()
    {
        const string ini = """
        AcceptLanguage=es-ES
        GamePath=/home/user/.xlcore/ffxiv
        GameConfigPath=/home/user/.xlcore/ffxivConfig
        """;

        Assert.Equal("/home/user/.xlcore/ffxiv", GamePathDetector.ParseXlCoreGamePath(ini));
    }

    [Fact]
    public void ParseXlCoreGamePath_ToleratesWhitespaceAndCase()
        => Assert.Equal(
            "/games/ffxiv",
            GamePathDetector.ParseXlCoreGamePath("  gamepath = /games/ffxiv  \r\nOther=1"));

    [Theory]
    [InlineData("")]
    [InlineData("GameConfigPath=/home/user/.xlcore/ffxivConfig")]
    [InlineData("GamePath=")]
    [InlineData("=GamePath")]
    public void ParseXlCoreGamePath_NoUsableValue_ReturnsNull(string ini)
        => Assert.Null(GamePathDetector.ParseXlCoreGamePath(ini));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\does\not\exist\anywhere")]
    public void IsValid_RejectsNonGamePaths(string? path)
        => Assert.False(GamePathDetector.IsValid(path));

    [Fact]
    public void IsValid_AFolderThatOnlyHasAnFfxivChildIsNotTheGame()
    {
        // The launcher's own directory looks like this: ~/.xlcore/ffxiv.
        var launcher = Path.Combine(Path.GetTempPath(), "ffxivsp-launcher-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(launcher, "ffxiv"));
        try
        {
            Assert.False(GamePathDetector.IsValid(launcher));
        }
        finally
        {
            Directory.Delete(launcher, recursive: true);
        }
    }

    [Fact]
    public void TryReadGameVersion_ReadsFromValidInstallRoot()
    {
        using var install = TempGameInstall();

        var version = GamePathDetector.TryReadGameVersion(install.Root);

        Assert.Equal(GameVersion, version);
    }

    [Fact]
    public void TryReadGameVersion_ReadsFromSqpackPath()
    {
        using var install = TempGameInstall();

        var version = GamePathDetector.TryReadGameVersion(install.Sqpack);

        Assert.Equal(GameVersion, version);
    }

    [Fact]
    public void TryReadGameVersion_WhenTheVersionFileCannotBeRead_ReturnsNull()
    {
        using var install = TempGameInstall();
        // Held exclusively, as another process might hold it: every read fails.
        using var locked = new FileStream(
            Path.Combine(install.Root, "game", "ffxivgame.ver"),
            FileMode.Open,
            FileAccess.Read,
            FileShare.None);

        Assert.Null(GamePathDetector.TryReadGameVersion(install.Root));
    }

    [Fact]
    public void TryReadGameVersion_InvalidPath_ReturnsNull()
        => Assert.Null(GamePathDetector.TryReadGameVersion(@"C:\does\not\exist\anywhere"));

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
