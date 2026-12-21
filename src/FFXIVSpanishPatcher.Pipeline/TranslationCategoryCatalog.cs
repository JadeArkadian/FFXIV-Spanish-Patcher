using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Stable Penumbra option metadata shared by package generation and the desktop UI.</summary>
public sealed record TranslationCategoryDefinition(string Domain, string DisplayName, string Description, int Order);

/// <summary>
/// The nine stable options emitted into every categorized Penumbra package. Their domain and order
/// are persistence contracts: changing either requires an explicit settings migration.
/// The domain ids are Spanish words because the translation corpus and saved settings use them as keys.
/// Names and descriptions here are English defaults; each host shows its own localized text.
/// </summary>
public static class TranslationCategoryCatalog
{
    public const string GroupName = "Translation categories";

    /// <summary>Name of the option group that holds translated textures; present only when the mod has any.</summary>
    public const string TextureGroupName = "Textures";

    public const string TextureOptionName = "Translated textures";

    public static IReadOnlyList<TranslationCategoryDefinition> All { get; } =
    [
        new("misiones", "Quests", "Quest text, objectives, dialogue, cutscenes and content.", 0),
        new("lugares", "Places and duties", "Zones, places, dungeons, fights, roulettes and weather.", 1),
        new("pnj", "NPCs and enemies", "Names of characters, enemies and world objects.", 2),
        new("clases", "Classes and jobs", "Names of classes, jobs and their categories.", 3),
        new("acciones", "Actions", "Actions, traits, statuses, pets and crafting actions.", 4),
        new("items", "Items", "Items, key items, inventory and gathering, with their descriptions.", 5),
        new("monturas", "Mounts and collections", "Mounts, minions, fashion accessories, orchestrion and cards.", 6),
        new("logros", "Achievements", "Achievements, descriptions and related categories.", 7),
        new("interfaz", "Interface", "Menus, commands, log, titles, emotes, help and system messages.", 8),
    ];

    private static readonly IReadOnlyDictionary<string, TranslationCategoryDefinition> ByDomain =
        All.ToDictionary(category => category.Domain, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string domain, out TranslationCategoryDefinition definition)
        => ByDomain.TryGetValue(domain, out definition!);

    /// <summary>
    /// Resolves an entry to one of the nine emitted options. Unmapped sheets remain packageable and
    /// fall into Interfaz instead of disappearing into an unselectable private category.
    /// </summary>
    public static string DomainOf(TranslationEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return DomainOfSheet(entry.SourceKey?.Sheet ?? string.Empty);
    }

    /// <summary>Like <see cref="DomainOf"/> for a sheet name; anything unknown goes to Interfaz.</summary>
    public static string DomainOfSheet(string sheet)
        => TryGet(TranslationCategories.DomainOfSheet(sheet), out var definition) ? definition.Domain : "interfaz";

    /// <summary>Builds the Multi-group bitfield. A null selection means all categories enabled.</summary>
    public static int BuildDefaultSettings(IReadOnlyCollection<string>? selectedDomains)
    {
        var selected = selectedDomains is null
            ? null
            : new HashSet<string>(selectedDomains, StringComparer.OrdinalIgnoreCase);
        var settings = 0;
        foreach (var category in All)
        {
            if (selected is null || selected.Contains(category.Domain))
            {
                settings |= 1 << category.Order;
            }
        }

        return settings;
    }
}
