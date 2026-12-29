namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>A texture category: the blocks of a thousand icons it groups (121 is 121000 to 121999).</summary>
public sealed record TextureCategoryDefinition(string Id, IReadOnlyList<int> Blocks);

/// <summary>
/// The five texture categories, in the order the window shows them. Their ids are saved in the
/// plugin's configuration: changing one requires an explicit settings migration. The game numbers its
/// icons by kind, so the number alone gives the category, with nothing to download.
/// </summary>
public static class TextureCategoryCatalog
{
    public const string Fallback = "otros";

    public static IReadOnlyList<TextureCategoryDefinition> All { get; } =
    [
        new("rotulos", [120, 128, 129]), // system signs
        new("lugares", [122, 123, 124]), // places and duties
        new("titulos", [181]), // boss titles
        new("videos", [125, 127]), // videos and verses
        new(Fallback, []),
    ];

    /// <summary>Category of a texture by its path; one outside every block is <see cref="Fallback"/>.</summary>
    public static string Of(string gamePath)
    {
        // The game keeps a second copy of the video subtitles outside the icons.
        if (gamePath.StartsWith("ui/uld/moviesubtitle_", StringComparison.Ordinal))
        {
            return "videos";
        }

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
