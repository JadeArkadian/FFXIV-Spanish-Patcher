using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Download order of the translated icons: what a player is likeliest to see right after turning the
/// plugin on, in a city or at home, comes first. A texture outside every group, such as a range added
/// by a later patch, still downloads, only last.
/// </summary>
internal static class IconPriority
{
    // «Quest Accepted» and «Quest Complete» in the styles of events and special quests.
    private static readonly HashSet<int> QuestBanners =
    [
        121001, 121002, 121021, 121022, 121041, 121042, 121061, 121062, 121081, 121082, 121101, 121102,
        121211, 121212, 121231, 121232, 121250, 121251, 121254, 121255, 121257, 121258, 121264, 121265,
        121267, 121268, 128346, 128347,
    ];

    /// <summary>0 everyday banners, 1 zones and duties, 2 boss titles, 3 tutorials, 4 everything else.</summary>
    public static int Rank(string path)
    {
        var icon = TextureCategoryCatalog.IconId(path);
        return icon switch
        {
            // Quest, FATE, level up, chains, PvP; from 120200 on come «… learned/unlocked» notices, rarely seen.
            >= 120000 and < 120200 => 0,
            _ when QuestBanners.Contains(icon) => 0,
            >= 122000 and < 125000 => 1,
            >= 181000 and < 182000 => 2,
            >= 121696 and <= 121726 => 3,
            _ => 4,
        };
    }
}
