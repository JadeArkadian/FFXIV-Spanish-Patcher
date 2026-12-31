using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class TranslationCategoriesTests
{
    [Theory]
    [InlineData("content/DeepDungeon2Entrance")]
    [InlineData("custom/000/CmnDefInnDoor_00021")]
    [InlineData("cut_scene/025/VoiceMan_02500")]
    [InlineData("dungeon/000/DungeonSastasha_00000")]
    [InlineData("guild_order/GuildOrderGuide")]
    [InlineData("leve/GuildleveAssignment")]
    [InlineData("opening/OpeningGridania")]
    [InlineData("quest/000/ClsArc000_00021")]
    public void Script_sheets_are_quests(string sheet)
        => Assert.Equal("misiones", TranslationCategoryCatalog.DomainOfSheet(sheet));

    [Fact]
    public void Catalog_has_the_nine_categories_in_order()
    {
        Assert.Equal(
            ["misiones", "lugares", "pnj", "clases", "acciones", "items", "monturas", "logros", "interfaz"],
            TranslationCategoryCatalog.All.Select(category => category.Domain));
    }

    [Theory]
    [InlineData("PlaceName", "lugares")]
    [InlineData("ContentFinderCondition", "lugares")]
    [InlineData("ENpcResident", "pnj")]
    [InlineData("ClassJob", "clases")]
    [InlineData("Achievement", "logros")]
    [InlineData("CutsceneName", "misiones")]
    [InlineData("Pet", "acciones")]
    [InlineData("EventItem", "items")]
    [InlineData("Mount", "monturas")]
    [InlineData("LogMessage", "interfaz")]
    [InlineData("Title", "interfaz")]
    [InlineData("quest/010/ClsGla011_00011", "misiones")]
    [InlineData("FateEvent", "misiones")]
    [InlineData("raid/RaidGuideEntrance30", "misiones")]
    [InlineData("ContentFinderConditionTransient", "lugares")]
    [InlineData("HojaQueNoExiste", "interfaz")]
    public void Sheet_maps_to_its_category(string sheet, string domain)
        => Assert.Equal(domain, TranslationCategoryCatalog.DomainOfSheet(sheet));

    [Fact]
    public void Texture_catalog_has_the_five_categories_in_order()
        => Assert.Equal(["rotulos", "lugares", "titulos", "videos", "otros"],
            TextureCategoryCatalog.All.Select(c => c.Id));

    [Theory]
    [InlineData("ui/icon/120000/en/120001.tex", "rotulos")]
    [InlineData("ui/icon/129000/en/129991_hr1.tex", "rotulos")]
    [InlineData("ui/icon/121000/en/121902.tex", "otros")]
    [InlineData("ui/icon/124000/en/124959_hr1.tex", "lugares")]
    [InlineData("ui/icon/125000/en/125001.tex", "videos")]
    [InlineData("ui/icon/127000/en/127159.tex", "videos")]
    [InlineData("ui/icon/181000/en/181173_hr1.tex", "titulos")]
    [InlineData("ui/icon/999000/en/999001.tex", "otros")]
    [InlineData("ui/uld/moviesubtitle_opening_125002_en_hr1.tex", "videos")]
    [InlineData("ui/uld/something.tex", "otros")]
    public void Texture_path_gives_its_category(string path, string id)
        => Assert.Equal(id, TextureCategoryCatalog.Of(path));
}
