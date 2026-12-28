namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>What a game path tells: whether it can become part of a file path on disk, and which size of a picture it is.</summary>
public static class GamePath
{
    /// <summary>
    /// True for a relative, forward-slash path with no empty, <c>.</c> or <c>..</c> segment, no drive
    /// and no backslash: joined to a directory it cannot leave it.
    /// </summary>
    public static bool IsSafe(string? gamePath) =>
        !string.IsNullOrWhiteSpace(gamePath)
        && !gamePath.StartsWith('/')
        && !gamePath.Contains(':')
        && !gamePath.Contains('\\')
        && !gamePath.Split('/').Any(segment => segment is "." or ".." or "");

    /// <summary>True for a single safe segment, as a dictionary name must be.</summary>
    public static bool IsSafeName(string? name) => IsSafe(name) && !name!.Contains('/');

    /// <summary><c>ui/icon/124000/en/124308_hr1.tex</c> -> <c>ui/icon/124000/en/124308.tex</c>; null when not an _hr1 path.</summary>
    public static string? LowResTwin(string gamePath) =>
        gamePath.EndsWith("_hr1.tex", StringComparison.Ordinal) ? gamePath[..^"_hr1.tex".Length] + ".tex" : null;
}
