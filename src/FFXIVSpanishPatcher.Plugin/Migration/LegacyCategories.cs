namespace FFXIVSpanishPatcher.Plugin.Migration;

/// <summary>The category options of the old Penumbra mod, mapped to the plugin's text categories.</summary>
internal static class LegacyCategories
{
    /// <summary>The single option all the textures of the old mod hung from.</summary>
    public const string Textures = "Texturas traducidas";

    // Keys are the option names old mods carry (Spanish data); values are category domain ids.
    private static readonly Dictionary<string, string[]> NewCategories = new(StringComparer.Ordinal)
    {
        ["Misiones"] = ["misiones", "lugares"],
        ["Nombres y lugares"] = ["lugares", "pnj"],
        ["Clases y jobs"] = ["clases"],
        ["Objetos"] = ["items"],
        ["Objetos de evento"] = ["items"],
        ["Coleccionables"] = ["monturas"],
        ["Acciones"] = ["acciones"],
        ["Logros"] = ["logros"],
        ["Registro"] = ["interfaz"],
        ["Interfaz"] = ["interfaz"],
    };

    /// <summary>The new categories to turn off for the old options turned off; unknown options count for nothing.</summary>
    public static IReadOnlySet<string> DisabledFrom(IEnumerable<string> disabledOptions)
        => disabledOptions.SelectMany(option => NewCategories.GetValueOrDefault(option) ?? []).ToHashSet(StringComparer.Ordinal);
}
