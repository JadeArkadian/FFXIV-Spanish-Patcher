using FFXIVSpanishPatcher.Plugin.Migration;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Migration;

public sealed class LegacyCategoriesTests
{
    [Theory]
    [InlineData("Misiones", "misiones,lugares")]
    [InlineData("Nombres y lugares", "lugares,pnj")]
    [InlineData("Clases y jobs", "clases")]
    [InlineData("Objetos", "items")]
    [InlineData("Objetos de evento", "items")]
    [InlineData("Coleccionables", "monturas")]
    [InlineData("Acciones", "acciones")]
    [InlineData("Logros", "logros")]
    [InlineData("Registro", "interfaz")]
    [InlineData("Interfaz", "interfaz")]
    public void An_old_option_turned_off_turns_off_its_new_categories(string option, string categories)
        => Assert.Equal(categories.Split(',').Order(), LegacyCategories.DisabledFrom([option]).Order());

    [Fact]
    public void Unknown_option_disables_nothing()
        => Assert.Empty(LegacyCategories.DisabledFrom(["Algo nuevo"]));

    [Fact]
    public void Several_old_options_feed_one_new()
        => Assert.Equal(["items"], LegacyCategories.DisabledFrom(["Objetos de evento"]));
}
