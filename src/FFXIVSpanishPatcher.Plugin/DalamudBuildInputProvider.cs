using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Plugin.Services;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>What the texts cache is stamped with, read from the same resources and game installation as the plugin.</summary>
public sealed record GameDataBuildInput(string InstalledGameVersion, string CorpusSha256);

internal sealed class DalamudBuildInputProvider(Assembly assembly, IDataManager dataManager)
{
    public Task<GameDataBuildInput> GetBuildInputAsync(CancellationToken cancellationToken)
        => Task.Run(() => Read(cancellationToken), cancellationToken);

    private GameDataBuildInput Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var corpus = assembly.GetManifestResourceStream("FFXIVSpanishTranslationManager.translations.dat")
            ?? throw new InvalidOperationException("The embedded corpus was not found.");
        var corpusHash = Convert.ToHexString(SHA256.HashData(corpus));
        cancellationToken.ThrowIfCancellationRequested();
        // Dalamud already owns the active Lumina instance. Prefer its data root over independent
        // launcher/Steam discovery, which is unreliable for custom and Wine installations.
        var gameVersion = GamePathDetector.TryReadGameVersion(dataManager.GameData.DataPath.FullName)
                          ?? GamePathDetector.TryReadGameVersion(GamePathDetector.Detect())
                          ?? GameVersionText.Unknown;
        return new GameDataBuildInput(gameVersion, corpusHash);
    }

    public static string ReadRecommendedGameVersion(Assembly assembly)
    {
        using var stream = assembly.GetManifestResourceStream("FFXIVSpanishTranslationManager.recommended-game-version.txt")
            ?? throw new InvalidOperationException("The embedded recommended game version was not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Trim();
    }
}
