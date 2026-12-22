using Dalamud.Game;
using Lumina.Data;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>The language the game client runs in, as the data files and the indicator name it.</summary>
internal static class GameLanguage
{
    public static Language Of(ClientLanguage language) => language switch
    {
        ClientLanguage.Japanese => Language.Japanese,
        ClientLanguage.German => Language.German,
        ClientLanguage.French => Language.French,
        _ => Language.English,
    };

    public static string Code(ClientLanguage language) => language switch
    {
        ClientLanguage.Japanese => "JA",
        ClientLanguage.German => "DE",
        ClientLanguage.French => "FR",
        _ => "EN",
    };
}
