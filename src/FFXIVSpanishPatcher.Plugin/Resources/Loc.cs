using System.Globalization;

namespace FFXIVSpanishPatcher.Plugin.Resources;

/// <summary>Formats a <see cref="Strings"/> entry with the culture of its language, not the system's.</summary>
internal static class Loc
{
    // shortcut: Strings.Culture is never set, so text is always the neutral Spanish; when a second
    // language is added, set Strings.Culture from Dalamud's UI language and this follows.
    private static readonly CultureInfo NeutralCulture = CultureInfo.GetCultureInfo("es-ES");

    public static CultureInfo Culture => Strings.Culture ?? NeutralCulture;

    public static string Format(string format, params object?[] arguments) => string.Format(Culture, format, arguments);

    /// <summary>An entry chosen at run time, such as a category's name; null when there is none.</summary>
    public static string? Find(string key) => Strings.ResourceManager.GetString(key, Strings.Culture);
}
