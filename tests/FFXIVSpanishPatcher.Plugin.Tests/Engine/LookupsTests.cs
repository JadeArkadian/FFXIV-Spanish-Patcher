using System.Text;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class LookupsTests
{
    /// <summary>Counterparts by text; remembers every text looked up among the cells.</summary>
    private sealed class Fake : ICounterparts
    {
        public Dictionary<string, string> Cells { get; } = [];

        public Dictionary<string, string> Pairs { get; } = [];

        public List<(string Text, nint Pointer)> Searched { get; } = [];

        public HashSet<string> Ambiguous { get; } = [];

        public Dictionary<string, string> InCapitals { get; } = [];

        public byte[]? FindInCapitals(byte[] text)
            => InCapitals.TryGetValue(Encoding.UTF8.GetString(text), out var other) ? [.. Encoding.UTF8.GetBytes(other), 0] : null;

        public byte[]? Find(byte[] text, nint pointer, out bool ambiguous)
        {
            ambiguous = Ambiguous.Contains(Encoding.UTF8.GetString(text));
            Searched.Add((Encoding.UTF8.GetString(text), pointer));
            if (ambiguous)
            {
                return null;
            }

            return Cells.TryGetValue(Encoding.UTF8.GetString(text), out var other) ? [.. Encoding.UTF8.GetBytes(other), 0] : null;
        }

        public byte[]? Paired(byte[] text)
            => Composed?.Find(text, toOriginal: true)
               ?? (Pairs.TryGetValue(Encoding.UTF8.GetString(text), out var other) ? [.. Encoding.UTF8.GetBytes(other), 0] : null);

        public ComposedTexts? Composed { get; init; }

        public byte[]? Shaped(byte[] text) => Composed?.FindByShape(text, toOriginal: true);

        public Dictionary<string, string> Starts { get; } = [];

        public byte[]? StartingWith(byte[] prefix)
            => Starts.TryGetValue(Encoding.UTF8.GetString(prefix), out var full) ? [.. Encoding.UTF8.GetBytes(full), 0] : null;
    }

    private static readonly byte[] Break = [0x02, 0x10, 0x01, 0x03];

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text.Replace("|", Encoding.UTF8.GetString(Break), StringComparison.Ordinal));

    [Fact]
    public void A_dialogue_with_italics_is_wrapped_again_in_the_other_language()
    {
        // The dialogue window broke the text into lines; the composed pair has none.
        const string on = "\u0002\u001A\u0002\u0002\u0003", off = "\u0002\u001A\u0002\u0001\u0003";
        var fake = new Fake { Composed = new ComposedTexts() };
        fake.Composed.Add(Text($"Es el {on}segundo{off} mejor carpintero."), Text($"He is the {on}second{off} finest carpenter."), composedIsOriginal: false);

        var choice = Lookups.Choose(Lookups.For(Text($"Es el {on}segundo{off} mejor |carpintero."), 1, null, 1, toOriginal: true), fake, out _)!;

        Assert.Equal([.. Text($"He is the {on}second{off} |finest carpenter."), 0], choice.Other);
    }

    [Theory]
    [InlineData("\uE03C")] // High quality.
    [InlineData("\uE03D")] // Collectable.
    public void An_item_name_followed_by_its_quality_icon_switches_and_keeps_the_icon(string icon)
    {
        var fake = new Fake();
        fake.Cells["Anillo de peltre"] = "Pewter Ring";

        foreach (var (before, after) in new[] { ("", ""), ("|", "|") })
        {
            var shown = Text($"{before}Anillo de peltre {icon}{after}");
            var choice = Lookups.Choose(Lookups.For(shown, 1, null, 1, toOriginal: true), fake, out _)!;
            Assert.Equal([.. Text($"{before}Pewter Ring {icon}{after}"), 0], choice.Other);
        }

        // Shortened by the window: the whole name it was given is what is looked up.
        var shortened = Lookups.For(Text("|Anillo de pel..."), 1, Text($"|Anillo de peltre {icon}|"), 2, toOriginal: true);
        Assert.Equal([.. Text($"|Pewter Ring {icon}|"), 0], Lookups.Choose(shortened, fake, out _)!.Other);
    }

    [Fact]
    public void Every_text_looked_for_among_the_cells_was_asked_for_before_the_switch()
    {
        // Each shape of screen text the plugin knows: plain, wrapped, a tooltip, shortened, a duty
        // description, a capitalized name, a name plate, and one given a different source.
        string[] shown = ["Cancelar", "|Paladín / Gladiador", "Uno dos |tres cuatro", "Título|Uno dos |tres", "Muelles inferiores de Li...",
            "Uno dos |tres.\r\rCuatro", "Engarzador de Materia", "Faezghim\n《Proveedor de combate》", "Golpe Rápido"];
        foreach (var text in shown)
        {
            foreach (var source in new[] { null, Text("subida de nivel") })
            {
                var plan = Lookups.For(Text(text), 1, source, 2, toOriginal: true);
                var asked = Lookups.Asked(plan).Select(ask => (Encoding.UTF8.GetString(ask.Text), ask.Pointer)).ToHashSet();
                var fake = new Fake();
                Assert.Null(Lookups.Choose(plan, fake, out _));
                Assert.All(fake.Searched, searched => Assert.Contains(searched, asked));
                Assert.Equal(asked, fake.Searched.ToHashSet());
            }
        }
    }

    [Fact]
    public void A_wrapped_text_takes_its_counterpart_wrapped_to_the_same_width()
    {
        var fake = new Fake { Cells = { ["Uno dos tres cuatro"] = "One two three four" } };
        var choice = Lookups.Choose(Lookups.For(Text("Uno dos |tres cuatro"), 1, null, 1, toOriginal: true), fake, out _)!;
        Assert.Equal(Text("One two |three four\0"), choice.Other);
        Assert.Null(choice.Restore);
    }

    [Fact]
    public void A_page_of_a_dialogue_takes_the_same_stretch_of_the_whole_text()
    {
        byte[][] pages = [Text("Uno dos |tres |cuatro |cinco "), Text("seis")];
        var talk = new TalkPages(Text("Uno dos tres cuatro cinco seis"), pages);
        var fake = new Fake { Cells = { ["Uno dos tres cuatro cinco seis"] = "One two three four five six" } };

        string Shown(int page) => Encoding.UTF8.GetString(Lookups.Choose(
            Lookups.For(pages[page], 1, null, 1, toOriginal: true, talk.Find(pages[page])), fake, out _)!.Other);

        // As wide as the widest page, also on the last one, and nothing lost between them.
        Assert.Equal(Encoding.UTF8.GetString(Text("One two |three |four \0")), Shown(0));
        Assert.Equal("five six\0", Shown(1));
        Assert.Null(talk.Find("Otra cosa"u8));
    }

    [Theory]
    [InlineData("One", "One", "One")]
    [InlineData("One two three four five six seven eight nine ten", "One two |three ", "four |five six |seven |eight |nine ten")]
    [InlineData("One two three four five", "One two |three ", "four |five")]
    public void No_page_is_left_empty_or_overfull_nor_any_line_lost(string other, string first, string second)
    {
        byte[][] pages = [Text("Uno dos |tres "), Text("seis")];
        Assert.Equal([.. Text(first), 0], Wrapping.Page([.. Text(other), 0], pages, 0));
        Assert.Equal([.. Text(second), 0], Wrapping.Page([.. Text(other), 0], pages, 1));
    }

    [Fact]
    public void A_text_found_through_what_the_node_was_given_writes_that_back()
    {
        // Written back wrapped, a node that wraps by itself wraps it again.
        var given = Text("Bienvenido de nuevo");
        var fake = new Fake { Cells = { ["Bienvenido de nuevo"] = "Welcome back" } };
        var choice = Lookups.Choose(Lookups.For(Text("Bienvenido |de nuevo"), 1, given, 2, toOriginal: true), fake, out _)!;
        Assert.Equal("Welcome back\0"u8, choice.Other);
        Assert.Equal(given, choice.Restore);
    }

    [Fact]
    public void A_tooltip_keeps_its_own_line_break_when_unwrapped_and_wrapped_again()
    {
        byte[] lineBreak = [0x02, 0x10, 0x01, 0x03];
        byte[] shown = [.. "Convertir en grupo del mundo"u8, .. lineBreak, .. "Convierte un grupo cross-world en un grupo del "u8, .. lineBreak, .. "mundo."u8];
        byte[] cell = [.. "Convertir en grupo del mundo"u8, .. lineBreak, .. "Convierte un grupo cross-world en un grupo del mundo."u8];
        Assert.Equal(cell, Wrapping.UnwrapSoft(shown));

        // The title's line does not count towards the description's width.
        byte[] english = [.. "Convert to an In-world Party"u8, .. lineBreak, .. "Convert a cross-world party to an in-world party."u8, 0];
        byte[] expected = [.. "Convert to an In-world Party"u8, .. lineBreak, .. "Convert a cross-world party to an in-world "u8, .. lineBreak, .. "party."u8, 0];
        Assert.Equal(expected, Wrapping.Wrap(english, shown));
    }

    [Fact]
    public void A_tooltip_formatted_with_line_feeds_is_found_with_carriage_returns()
    {
        // The font code module formats Gpose tooltips with line feeds; the tooltip shows carriage returns.
        var composed = new ComposedTexts();
        byte[] icon = [0x02, 0x1E, 0x03, 0x0C, 0x01, 0x03];
        composed.Add([.. "Mirar a cámara:\nMando: "u8, .. icon, .. " Botón"u8], [.. "Face Camera:\nMando: "u8, .. icon, .. " Button"u8], composedIsOriginal: false);

        Assert.Equal([.. "Face Camera:\rMando: "u8, .. icon, .. " Button"u8, 0], composed.Find([.. "Mirar a cámara:\rMando: "u8, .. icon, .. " Botón"u8], toOriginal: true));
    }

    [Fact]
    public void A_duty_name_is_found_through_its_lowercase_first_letter()
    {
        Assert.Equal("la Vigilia del Ocaso"u8, Naming.LowerFirst("La Vigilia del Ocaso"u8)!);
        Assert.Null(Naming.LowerFirst("la Vigilia"u8));
        Assert.Equal("The Vigil\0"u8, Naming.UpperFirst([.. "the Vigil\0"u8]));

        // Action names in title case, and a tooltip's key binding kept apart.
        Assert.Equal("A distancia de brazo"u8, Naming.SentenceCase("A Distancia de Brazo"u8)!);
        var tooltip = Parts.Split("Represalia [Alt+7]"u8)!;
        Assert.Equal("Represalia"u8, tooltip[0].Inner);
        Assert.Equal(" [Alt+7]"u8, tooltip[0].Close);
    }

    [Fact]
    public void A_title_button_in_capitals_is_found_through_its_cell()
    {
        // The title screen shows the French cell «Vidéos et écrans-titres» in capitals.
        Assert.Equal("Vidéos et écrans-titres"u8, Naming.FromCapitals("VIDÉOS ET ÉCRANS-TITRES"u8)!);
        Assert.Equal("Jouer"u8, Naming.FromCapitals("JOUER"u8)!);
        Assert.Null(Naming.FromCapitals("Jouer"u8));
        Assert.Null(Naming.FromCapitals("X"u8));
        Assert.Equal("VÍDEOS Y TÍTULOS\0"u8, Naming.Capitals([.. "Vídeos y títulos\0"u8]));
    }

    [Fact]
    public void A_title_button_in_capitals_takes_the_counterpart_written_in_capitals()
    {
        // «Jouer» is both «Iniciar partida» and the title button «INICIAR».
        var fake = new Fake { Ambiguous = { "Jouer" }, InCapitals = { ["Jouer"] = "INICIAR" } };

        var choice = Lookups.Choose(Lookups.For([.. "JOUER"u8], 1, null, 0, toOriginal: false), fake, out var ambiguous);

        Assert.Equal("INICIAR\0"u8, choice!.Other);
        Assert.False(ambiguous);
    }

    [Fact]
    public void A_name_plate_switches_each_line_and_is_remembered()
    {
        var fake = new Fake { Cells = { ["Proveedor de combate"] = "Battle Supplier" } };
        var choice = Lookups.Choose(Lookups.For(Text("Faezghim\n《Proveedor de combate》"), 1, null, 1, toOriginal: true), fake, out _)!;
        Assert.Equal("Faezghim\n《Battle Supplier》\0"u8, choice.Other);
        Assert.True(choice.Remember);
    }

    [Fact]
    public void A_capitalized_name_comes_back_capitalized_and_is_remembered()
    {
        var fake = new Fake { Cells = { ["engarzador de materia"] = "materia melder" } };
        var choice = Lookups.Choose(Lookups.For(Text("Engarzador de Materia"), 1, null, 1, toOriginal: true), fake, out _)!;
        Assert.Equal("Materia Melder\0"u8, choice.Other);
        Assert.True(choice.Remember);
    }

    [Fact]
    public void A_shortened_name_is_completed_only_toward_the_original()
    {
        var fake = new Fake { Starts = { ["Muelles inferiores de Li"] = "Limsa Lominsa Lower Decks" } };
        var choice = Lookups.Choose(Lookups.For(Text("Muelles inferiores de Li..."), 1, null, 1, toOriginal: true), fake, out _)!;
        // The English fits in the room the shortened Spanish took, «...» included.
        Assert.Equal("Limsa Lominsa Lower Decks\0"u8, choice.Other);
        Assert.True(choice.Composed);
        Assert.Null(Lookups.Choose(Lookups.For(Text("Muelles inferiores de Li..."), 1, null, 1, toOriginal: false), fake, out _));
    }

    [Fact]
    public void A_coloured_name_a_list_shortened_is_found_by_the_whole_one_the_window_holds()
    {
        // Two songs start so: only the window's own values tell which one the list shows.
        var fake = new Fake { Cells = { ["Pergamino: Locura"] = "Insanity Roll", ["Pergamino: Locura Danzante"] = "Dancing Mad Orchestrion Roll" } };
        byte[] shown = Text("|Pergamino: Locura..."), full = Text("|Pergamino: Locura Danzante|");

        Assert.Null(Lookups.Choose(Lookups.For(shown, 1, null, 1, toOriginal: true), fake, out _));
        var choice = Lookups.Choose(Lookups.For(shown, 1, null, 1, toOriginal: true, full: full), fake, out _)!;

        // Cut to the room the Spanish took, and not remembered: another window may shorten the other song so.
        Assert.Equal([.. Text("|Dancing Mad Orche...|"), 0], choice.Other);
        Assert.False(choice.Remember);

        // A colour byte that is no UTF-8 stays as it is, also when the window composed the whole name before.
        byte[] colour = [0x02, 0x48, 0x04, 0xF2, 0x02, 0x25, 0x03], end = [0x02, 0x48, 0x02, 0x01, 0x03];
        var paired = new Fake { Cells = { ["Pergamino: Locura Danzante"] = "Dancing Mad Orchestrion Roll" }, Composed = new ComposedTexts() };
        paired.Composed.Add([.. colour, .. Text("Pergamino: Locura Danzante"), .. end], [.. colour, .. Text("Dancing Mad Orchestrion Roll"), .. end], composedIsOriginal: false);
        var coloured = Lookups.For([.. colour, .. Text("Pergamino: Locura...")], 1, null, 1, toOriginal: true, full: [.. colour, .. Text("Pergamino: Locura Danzante"), .. end]);
        Assert.Equal([.. colour, .. Text("Dancing Mad Orche..."), .. end, 0], Lookups.Choose(coloured, paired, out _)!.Other);

        // The same without colours.
        var plain = Lookups.For(Text("Pergamino: Locura..."), 1, null, 1, toOriginal: true, full: Text("Pergamino: Locura Danzante"));
        Assert.Equal("Dancing Mad Orche...\0"u8, Lookups.Choose(plain, fake, out _)!.Other);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\u0002\u0048\u0002\u0001\u0003")]
    public void A_coloured_text_that_ends_in_an_ellipsis_by_itself_is_not_cut(string close)
    {
        // The window holds the very text it shows, maybe with its closing payload: nothing was shortened.
        const string colour = "\u0002\u0048\u0002\u0005\u0003";
        var fake = new Fake { Cells = { ["Espera..."] = "Wait just a moment, please..." } };

        var choice = Lookups.Choose(Lookups.For(Text($"{colour}Espera..."), 1, null, 1, toOriginal: true, full: Text($"{colour}Espera...{close}")), fake, out _)!;

        Assert.Equal([.. Text($"{colour}Wait just a moment, please..."), 0], choice.Other);
        Assert.True(choice.Remember);
    }

    [Fact]
    public void Names_joined_with_a_slash_after_icons_switch_one_by_one()
    {
        const string icon = "\u0002\u0012\u0002F\u0003";
        var fake = new Fake { Cells = { ["paladín"] = "paladin", ["Gladiador"] = "Gladiator", ["Mostrar / Ocultar"] = "Show / Hide" } };
        byte[]? Other(string text) => Lookups.Choose(Lookups.For(Text(text), 1, null, 1, toOriginal: true), fake, out _)?.Other;

        Assert.Equal([.. Text($"{icon}{icon}Paladin / Gladiator"), 0], Other($"{icon}{icon}Paladín / Gladiador"));
        // One cell with a slash of its own goes whole.
        Assert.Equal([.. Text($"{icon}Show / Hide"), 0], Other($"{icon}Mostrar / Ocultar"));
        // Without icons it may be what a player wrote.
        Assert.Null(Other("Paladín / Gladiador"));
    }

    [Fact]
    public void The_cell_the_text_is_wins_over_a_composition_of_the_same_text()
    {
        var fake = new Fake { Cells = { ["Cancelar"] = "Cancel" }, Pairs = { ["Cancelar"] = "Abort" } };
        var choice = Lookups.Choose(Lookups.For(Text("Cancelar"), 1, null, 1, toOriginal: true), fake, out _)!;
        Assert.Equal("Cancel\0"u8, choice.Other);
        Assert.False(choice.Composed);
    }
}
