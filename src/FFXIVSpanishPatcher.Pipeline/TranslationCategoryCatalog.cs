using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Stable Penumbra option metadata shared by package generation and the desktop UI.</summary>
public sealed record TranslationCategoryDefinition(string Domain, string DisplayName, string Description, int Order);

/// <summary>
/// The nine stable options emitted into every categorized Penumbra package. Their domain and order
/// are persistence contracts: changing either requires an explicit settings migration.
/// </summary>
public static class TranslationCategoryCatalog
{
    public const string GroupName = "Categorías de traducción";

    /// <summary>Name of the option group that holds translated textures; present only when the mod has any.</summary>
    public const string TextureGroupName = "Texturas";

    public const string TextureOptionName = "Texturas traducidas";

    public static IReadOnlyList<TranslationCategoryDefinition> All { get; } =
    [
        new("misiones", "Misiones", "Texto de misiones, objetivos, diálogos, cinemáticas y contenido.", 0),
        new("lugares", "Lugares y duties", "Zonas, lugares, mazmorras, combates, ruletas y clima.", 1),
        new("pnj", "PNJ y enemigos", "Nombres de personajes, enemigos y objetos del mundo.", 2),
        new("clases", "Clases y jobs", "Nombres de clases, jobs y sus categorías.", 3),
        new("acciones", "Acciones", "Acciones, rasgos, estados, mascotas y habilidades de artesanía.", 4),
        new("items", "Objetos", "Objetos, objetos clave, inventario y recolección, con sus descripciones.", 5),
        new("monturas", "Monturas y colecciones", "Monturas, acompañantes, adornos, orquestrión y cartas.", 6),
        new("logros", "Logros", "Logros, descripciones y categorías relacionadas.", 7),
        new("interfaz", "Interfaz", "Menús, comandos, registro, títulos, emotes, ayuda y mensajes del sistema.", 8),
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
