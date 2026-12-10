namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>The one test for a game path that is about to become part of a file path on disk.</summary>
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
}
