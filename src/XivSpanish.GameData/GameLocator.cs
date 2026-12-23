using System.Text.Json;
using LuminaGameData = Lumina.GameData;

namespace XivSpanish.GameData;

/// <summary>
/// Resolves the local FFXIV installation and opens a Lumina <see cref="LuminaGameData"/>.
/// </summary>
public static class GameLocator
{
    /// <summary>
    /// Resolves an sqpack directory from an explicit path or the XIVLauncher config,
    /// then opens game data. Throws if no valid sqpack directory can be found.
    /// </summary>
    public static LuminaGameData Open(string? gamePathOrSqpack = null)
    {
        var resolved = gamePathOrSqpack
            ?? TryFindGamePathFromXivLauncherConfig()
            ?? TryFindGamePathFromXlCore();
        var sqpack = ResolveSqpackPath(resolved)
            ?? throw new DirectoryNotFoundException(
                "Could not resolve sqpack path. Pass an explicit game path or sqpack directory.");

        return new LuminaGameData(sqpack);
    }

    public static string? TryFindGamePathFromXivLauncherConfig()
    {
        var configPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "XIVLauncher",
            "launcherConfigV3.json");

        if (!File.Exists(configPath))
        {
            return null;
        }

        // This is another program's file: unreadable, locked or malformed content means
        // "not detected", never a failure of the caller (which still offers a manual path).
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(configPath));
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("GamePath", out var gamePath)
                   && gamePath.ValueKind == JsonValueKind.String
                ? gamePath.GetString()
                : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Probes the XIVLauncher.Core (Linux) install: reads <c>GamePath</c> from
    /// <c>~/.xlcore/launcher.ini</c>, falling back to the default install directory
    /// <c>~/.xlcore/ffxiv/game</c> when it exists. Returns null when neither is present,
    /// which makes the probe a harmless no-op on Windows.
    /// </summary>
    /// <param name="homeDirectory">Override of the user home directory, for tests.</param>
    public static string? TryFindGamePathFromXlCore(string? homeDirectory = null)
    {
        var home = homeDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            return null;
        }

        var xlCoreDirectory = Path.Combine(home, ".xlcore");
        var iniPath = Path.Combine(xlCoreDirectory, "launcher.ini");
        if (File.Exists(iniPath))
        {
            var fromIni = TryParseGamePathFromLauncherIni(File.ReadLines(iniPath));
            if (fromIni is not null)
            {
                return fromIni;
            }
        }

        var defaultGamePath = Path.Combine(xlCoreDirectory, "ffxiv", "game");
        return Directory.Exists(defaultGamePath) ? defaultGamePath : null;
    }

    /// <summary>
    /// Extracts the <c>GamePath</c> value from XIVLauncher.Core's <c>launcher.ini</c> lines.
    /// Tolerates section headers, comments, and blank lines; returns null if the key is
    /// missing or empty.
    /// </summary>
    public static string? TryParseGamePathFromLauncherIni(IEnumerable<string> lines)
    {
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is '[' or ';' or '#')
            {
                continue;
            }

            var separatorIndex = line.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = line[..separatorIndex].Trim();
            if (!key.Equals("GamePath", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = line[(separatorIndex + 1)..].Trim();
            return value.Length > 0 ? value : null;
        }

        return null;
    }

    public static string? ResolveSqpackPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var candidates = new[]
        {
            path,
            Path.Combine(path, "sqpack"),
            Path.Combine(path, "game", "sqpack"),
        };

        return candidates.FirstOrDefault(candidate =>
            Directory.Exists(candidate)
            // The index, not just the folder: a launcher directory also has an "ffxiv" child.
            && File.Exists(Path.Combine(candidate, "ffxiv", "000000.win32.index")));
    }
}
