namespace FFXIVSpanishPatcher.Plugin.Migration;

/// <summary>The Penumbra calls the one-time migration needs, by IPC name: no binary dependency on Penumbra.</summary>
internal interface IPenumbraMigrationIpc
{
    /// <summary>Penumbra answers with breaking API version 5.</summary>
    bool Available { get; }

    event Action? Initialized;

    string? ModDirectory();

    /// <summary>Mod folder to mod name.</summary>
    IReadOnlyDictionary<string, string> Mods();

    /// <summary>The old mod's category options and those on in Base; null when they cannot be read.</summary>
    CategoryOptions? Categories(string modDirectory);

    /// <summary>True when Penumbra deleted the mod.</summary>
    bool DeleteMod(string modDirectory, string modName);
}

internal sealed record CategoryOptions(IReadOnlyList<string> Available, IReadOnlyList<string> Enabled);

/// <param name="DisabledTextCategories">The new categories to turn off; null when none could be read.</param>
internal sealed record PenumbraMigrationResult(IReadOnlySet<string>? DisabledTextCategories, int Deleted, int Failed);

/// <summary>
/// Moves a user off the Penumbra mod of earlier versions: keeps the categories they turned off and
/// deletes every mod carrying our marker. Mods without it are never touched.
/// </summary>
internal sealed class PenumbraMigration(IPenumbraMigrationIpc ipc, Func<string, bool> hasMarker)
{
    /// <summary>The folder earlier plugin versions installed their mod in.</summary>
    public const string PluginModFolder = "FFXIVSpanish";

    /// <summary>Null when Penumbra is not ready: nothing was touched.</summary>
    public PenumbraMigrationResult? Run()
    {
        if (!ipc.Available || ipc.ModDirectory() is not { Length: > 0 } root)
        {
            return null;
        }

        var marked = ipc.Mods()
            .Where(mod => hasMarker(Path.Combine(root, mod.Key)))
            .OrderBy(mod => mod.Key == PluginModFolder ? 0 : 1)
            .ThenBy(mod => mod.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (marked.Count == 0)
        {
            return new PenumbraMigrationResult(null, 0, 0);
        }

        // Read before deleting: afterwards the settings are gone.
        IReadOnlySet<string>? disabled = null;
        if (ipc.Categories(marked[0].Key) is { } options)
        {
            disabled = LegacyCategories.DisabledFrom(options.Available.Except(options.Enabled, StringComparer.Ordinal));
        }

        int deleted = 0, failed = 0;
        foreach (var (directory, name) in marked)
        {
            // Deleting also takes it out of every collection.
            _ = ipc.DeleteMod(directory, name) ? deleted++ : failed++;
        }

        return new PenumbraMigrationResult(disabled, deleted, failed);
    }
}
