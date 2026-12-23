namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Stable metadata of a translation category, shared by the pipeline and the plugin.</summary>
public sealed record TranslationCategoryDefinition(string Domain);

/// <summary>
/// The nine categories a player can turn off, in the order the window shows them.
/// The domain ids are Spanish words because the translation corpus and saved settings use them as keys:
/// changing one requires an explicit settings migration.
/// The names and descriptions the player reads are in the plugin's Strings.resx.
/// </summary>
public static class TranslationCategoryCatalog
{
    public static IReadOnlyList<TranslationCategoryDefinition> All { get; } =
    [
        new("misiones"), // quests
        new("lugares"), // places and duties
        new("pnj"), // NPCs and enemies
        new("clases"), // classes and jobs
        new("acciones"), // actions
        new("items"), // items
        new("monturas"), // mounts and collections
        new("logros"), // achievements
        new("interfaz"), // interface
    ];

    private static readonly IReadOnlyDictionary<string, TranslationCategoryDefinition> ByDomain =
        All.ToDictionary(category => category.Domain, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string domain, out TranslationCategoryDefinition definition)
        => ByDomain.TryGetValue(domain, out definition!);

    /// <summary>The category of a sheet; anything unknown goes to Interfaz, so no text is left without a switch.</summary>
    public static string DomainOfSheet(string sheet)
        => TryGet(TranslationCategories.DomainOfSheet(sheet), out var definition) ? definition.Domain : "interfaz";
}
