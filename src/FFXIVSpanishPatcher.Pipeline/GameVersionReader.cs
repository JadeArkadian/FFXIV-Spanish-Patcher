using XivSpanish.GameData;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Reads which version of the game an installation has.</summary>
public static class GameVersionReader
{
    /// <summary>Reads the installed game version from <c>ffxivgame.ver</c>, when the path is valid.</summary>
    public static string? TryRead(string? path)
    {
        var sqpack = GameLocator.ResolveSqpackPath(path);
        if (sqpack is null)
        {
            return null;
        }

        foreach (var candidate in GameVersionCandidates(path!, sqpack))
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            string version;
            try
            {
                version = File.ReadAllText(candidate).Trim();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Locked or unreadable: an unknown version, never a failure of the caller.
                continue;
            }

            if (!string.IsNullOrWhiteSpace(version))
            {
                return version;
            }
        }

        return null;
    }

    private static IEnumerable<string> GameVersionCandidates(string path, string sqpack)
    {
        yield return Path.Combine(path, "game", "ffxivgame.ver");
        yield return Path.Combine(path, "ffxivgame.ver");

        var gameDir = Directory.GetParent(sqpack)?.FullName;
        if (!string.IsNullOrWhiteSpace(gameDir))
        {
            yield return Path.Combine(gameDir, "ffxivgame.ver");
        }
    }
}
