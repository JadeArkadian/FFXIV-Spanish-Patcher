using Xunit;
using Dalamud.Game;
using FFXIVSpanishPatcher.Plugin.Engine;
using Lumina.Data;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class GameLanguageTests
{
    [Theory]
    [InlineData(ClientLanguage.English, Language.English, "EN")]
    [InlineData(ClientLanguage.French, Language.French, "FR")]
    [InlineData(ClientLanguage.German, Language.German, "DE")]
    [InlineData(ClientLanguage.Japanese, Language.Japanese, "JA")]
    public void Each_client_language_reads_its_own_sheets(ClientLanguage client, Language sheets, string code)
    {
        Assert.Equal(sheets, GameLanguage.Of(client));
        Assert.Equal(code, GameLanguage.Code(client));
    }
}
