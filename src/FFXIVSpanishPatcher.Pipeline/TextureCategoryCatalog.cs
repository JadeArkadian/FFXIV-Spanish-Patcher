namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>A texture category: the blocks of a thousand icons it groups (121 is 121000 to 121999).</summary>
public sealed record TextureCategoryDefinition(string Id, string DisplayName, int Order, IReadOnlyList<int> Blocks);

/// <summary>
/// The five texture categories. Their ids and order are persistence contracts of the plugin's
/// configuration: changing either requires an explicit settings migration. The game numbers its
/// icons by kind, so the number alone gives the category, with nothing to download.
/// </summary>
public static class TextureCategoryCatalog
{
    public const string Fallback = "otros";

    public static IReadOnlyList<TextureCategoryDefinition> All { get; } =
    [
        new("rotulos", "System signs", 0, [120, 128, 129]),
        new("lugares", "Places and duties", 1, [122, 123, 124]),
        new("titulos", "Boss titles", 2, [181]),
        new("videos", "Videos and verses", 3, [125, 127]),
        new(Fallback, "Other", 4, []),
    ];

    /// <summary>Category of a texture by its path; one outside every block is <see cref="Fallback"/>.</summary>
    public static string Of(string gamePath)
    {
        var block = IconId(gamePath) / 1000;
        return All.FirstOrDefault(category => category.Blocks.Contains(block))?.Id ?? Fallback;
    }

    /// <summary>The number of «ui/icon/NNN000/en/NNNNNN[_hr1].tex», or -1.</summary>
    public static int IconId(string gamePath)
    {
        var name = Path.GetFileNameWithoutExtension(gamePath.AsSpan());
        var end = name.IndexOf('_');
        return gamePath.StartsWith("ui/icon/", StringComparison.Ordinal) && int.TryParse(end < 0 ? name : name[..end], out var id) ? id : -1;
    }
}
