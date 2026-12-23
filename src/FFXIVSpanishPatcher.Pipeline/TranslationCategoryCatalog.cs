namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Stable metadata of a translation category, shared by the pipeline and the plugin.</summary>
public sealed record TranslationCategoryDefinition(string Domain, string DisplayName, string Description);

/// <summary>
/// The nine categories a player can turn off, in the order the window shows them.
/// The domain ids are Spanish words because the translation corpus and saved settings use them as keys:
/// changing one requires an explicit settings migration.
/// Names and descriptions here are English defaults; each host shows its own localized text.
/// </summary>
public static class TranslationCategoryCatalog
{
    public static IReadOnlyList<TranslationCategoryDefinition> All { get; } =
    [
        new("misiones", "Quests", "Quest text, objectives, dialogue, cutscenes and content."),
        new("lugares", "Places and duties", "Zones, places, dungeons, fights, roulettes and weather."),
        new("pnj", "NPCs and enemies", "Names of characters, enemies and world objects."),
        new("clases", "Classes and jobs", "Names of classes, jobs and their categories."),
        new("acciones", "Actions", "Actions, traits, statuses, pets and crafting actions."),
        new("items", "Items", "Items, key items, inventory and gathering, with their descriptions."),
        new("monturas", "Mounts and collections", "Mounts, minions, fashion accessories, orchestrion and cards."),
        new("logros", "Achievements", "Achievements, descriptions and related categories."),
        new("interfaz", "Interface", "Menus, commands, log, titles, emotes, help and system messages."),
    ];

    private static readonly IReadOnlyDictionary<string, TranslationCategoryDefinition> ByDomain =
        All.ToDictionary(category => category.Domain, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string domain, out TranslationCategoryDefinition definition)
        => ByDomain.TryGetValue(domain, out definition!);

    /// <summary>The category of a sheet; anything unknown goes to Interfaz, so no text is left without a switch.</summary>
    public static string DomainOfSheet(string sheet)
        => TryGet(TranslationCategories.DomainOfSheet(sheet), out var definition) ? definition.Domain : "interfaz";
}
