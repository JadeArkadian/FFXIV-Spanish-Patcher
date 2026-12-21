namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>A texture category: the inventory lots (TEX-xx) whose textures it groups.</summary>
public sealed record TextureCategoryDefinition(string Id, string DisplayName, int Order, IReadOnlyList<string> Lots);

/// <summary>
/// The five texture categories. Their ids and order are persistence contracts of the plugin's
/// configuration: changing either requires an explicit settings migration.
/// </summary>
public static class TextureCategoryCatalog
{
    public const string Fallback = "otros";

    public static IReadOnlyList<TextureCategoryDefinition> All { get; } =
    [
        new("rotulos", "Rótulos de sistema", 0, ["TEX-01", "TEX-02"]),
        new("lugares", "Lugares y duties", 1, ["TEX-03", "TEX-04"]),
        new("titulos", "Títulos de jefe", 2, ["TEX-05"]),
        new("videos", "Vídeos y versos", 3, ["TEX-07"]),
        new("otros", "Otros", 4, ["TEX-06", "TEX-08", "TEX-09"]),
    ];

    /// <summary>Category of an inventory lot by prefix («TEX-01d» is rotulos); anything else is <see cref="Fallback"/>.</summary>
    public static string OfLot(string lot)
        => All.FirstOrDefault(category => category.Lots.Any(prefix => lot.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))?.Id
           ?? Fallback;
}
