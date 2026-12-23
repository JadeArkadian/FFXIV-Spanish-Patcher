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
        // Of the game that is running, never of another installation.
        var gameVersion = GameVersionReader.TryRead(dataManager.GameData.DataPath.FullName)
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
