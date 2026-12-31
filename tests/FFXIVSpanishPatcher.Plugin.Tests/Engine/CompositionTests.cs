using System.Text;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class CompositionTests
{
    [Fact]
    public void A_composed_pair_only_turns_toward_the_language_asked_for()
    {
        var composed = new ComposedTexts();
        composed.Add("Nv. 100"u8, "Lv. 100"u8, composedIsOriginal: false);

        Assert.Equal("Lv. 100\0"u8, composed.Find("Nv. 100"u8, toOriginal: true)!);
        Assert.Null(composed.Find("Nv. 100"u8, toOriginal: false));
        Assert.Equal("Nv. 100\0"u8, composed.Find("Lv. 100"u8, toOriginal: false)!);
        Assert.Null(composed.Find("Lv. 100"u8, toOriginal: true));

        composed.Add("Hola\u0002\u0010\u0001\u0003adiós"u8, "Hi\u0002\u0010\u0001\u0003bye"u8, composedIsOriginal: false);
        Assert.Equal("Hi\u0002\u0010\u0001\u0003bye\0"u8, composed.Find("Hola\u0002\u0010\u0001\u0003adiós"u8, toOriginal: true)!);
        Assert.Equal("Hi\rbye\0"u8, composed.Find("Hola\radiós"u8, toOriginal: true)!);

        // Talk shows a hyphen payload as a plain hyphen, next to those the text already had.
        composed.Add("ciudad\u0002\u001F\u0001\u0003estado\u0002\u0010\u0001\u0003ex-pirata"u8, "city\u0002\u001F\u0001\u0003state\u0002\u0010\u0001\u0003pirate"u8, composedIsOriginal: false);
        Assert.Equal("city-state\rpirate\0"u8, composed.Find("ciudad-estado\rex-pirata"u8, toOriginal: true)!);
        Assert.Equal("ciudad-estado\rex-pirata\0"u8, composed.Find("city-state\rpirate"u8, toOriginal: false)!);
    }

    [Fact]
    public void A_dialogue_and_its_speaker_are_found_apart()
    {
        // Talk takes the speaker's tag off the text and shows it as the title.
        var composed = new ComposedTexts();
        composed.Add("(-Carta de Cemi-)¡Saludos, Jade!"u8, "(-Letter from Cemi-)Greetings, Jade!"u8, composedIsOriginal: false);

        Assert.Equal("Greetings, Jade!\0"u8, composed.Find("¡Saludos, Jade!"u8, toOriginal: true)!);
        Assert.Equal("Letter from Cemi\0"u8, composed.Find("Carta de Cemi"u8, toOriginal: true)!);
        Assert.Equal("(-Letter from Cemi-)Greetings, Jade!\0"u8, composed.Find("(-Carta de Cemi-)¡Saludos, Jade!"u8, toOriginal: true)!);

        // A tag in only one of them says nothing about the rest.
        composed.Add("(-Voz-)Hola"u8, "Hello"u8, composedIsOriginal: false);
        Assert.Null(composed.Find("Hola"u8, toOriginal: true));
        composed.Add("(-)Sí"u8, "(-)Yes"u8, composedIsOriginal: false);
    }

    [Fact]
    public void A_name_plate_splits_into_name_and_title()
    {
        var parts = Parts.Split("Faezghim\n《Proveedor de combate》"u8)!;
        Assert.Equal(2, parts.Count);
        Assert.Equal("Faezghim"u8, parts[0].Inner);
        Assert.Empty(parts[0].Open);
        Assert.Equal("Proveedor de combate"u8, parts[1].Inner);
        Assert.Equal("《"u8, parts[1].Open);
        Assert.Null(Parts.Split("Sin salto"u8));

        // An item detail joins description and category with carriage returns; each keeps its separator.
        var lines = Parts.Split("Un lingote.\r\rMaterial"u8)!;
        Assert.Equal(2, lines.Count);
        Assert.Equal("\r\r"u8, lines[1].Before);
        Assert.Equal("Material"u8, lines[1].Inner);

        // An item name in colour: the name alone between its colour payloads.
        var coloured = Parts.Split([0x02, 0x48, 0x04, 0xF2, 0x02, 0x25, 0x03, .. "Espada"u8, 0x02, 0x48, 0x02, 0x01, 0x03])!;
        Assert.Equal("Espada"u8, coloured[0].Inner);
        Assert.Equal(7, coloured[0].Before.Length);
        Assert.Equal(5, coloured[1].Before.Length);
        Assert.Empty(coloured[1].Inner);

        // A numbered rank in colour: the name alone, the number kept in front.
        var rank = Parts.Split([0x02, 0x48, 0x02, 0x3B, 0x03, .. "3. Amistoso"u8, 0x02, 0x48, 0x02, 0x01, 0x03])!;
        Assert.Equal("3. "u8, rank[0].Open);
        Assert.Equal("Amistoso"u8, rank[0].Inner);
        Assert.Equal("Nv. 100"u8, Parts.Split([.. "Nv. 100"u8, 0x02, 0x48, 0x02, 0x01, 0x03])![0].Inner);
    }

    [Fact]
    public void A_composed_text_is_found_when_a_window_encodes_its_payloads_its_own_way()
    {
        // A Gpose tooltip: formatted with line break payloads and an icon, shown with carriage returns
        // and the icon encoded again.
        var composed = new ComposedTexts();
        byte[] spanish = [.. "Mirar a cámara:"u8, 0x02, 0x10, 0x01, 0x03, .. "Mando: "u8, 0x02, 0x1E, 0x02, 0x0C, 0x03, .. " Botón"u8];
        byte[] english = [.. "Face Camera:"u8, 0x02, 0x10, 0x01, 0x03, .. "Gamepad: "u8, 0x02, 0x1E, 0x02, 0x0C, 0x03, .. " Button"u8];
        composed.Add(spanish, english, composedIsOriginal: false);

        byte[] shown = [.. "Mirar a cámara:\rMando: "u8, 0x02, 0x1E, 0x03, 0x0C, 0x01, 0x03, .. " Botón"u8];
        byte[] expected = [.. "Face Camera:\rGamepad: "u8, 0x02, 0x1E, 0x03, 0x0C, 0x01, 0x03, .. " Button"u8, 0];
        Assert.Equal(expected, composed.FindByShape(shown, toOriginal: true));
        Assert.Null(composed.FindByShape(shown, toOriginal: false));
    }

    [Fact]
    public void Pieces_a_composed_text_kept_in_Spanish_are_translated_on_their_own()
    {
        // The key name came as a parameter and «Mando» from a platform macro, both in Spanish.
        byte[] icon = [0x02, 0x1E, 0x03, 0x0C, 0x01, 0x03];
        byte[] spanish = [.. "Mirar a cámara:\nTeclado: Espacio\nMando: "u8, .. icon, .. " Botón"u8];
        byte[] english = [.. "Face Camera:\nKeyboard: Espacio\nMando: "u8, .. icon, .. " Button"u8];
        var known = new Dictionary<string, string> { ["Espacio"] = "Space\0", ["Mando"] = "Gamepad\0", ["Botón"] = "Button\0" };

        var localized = GameHooks.Localize(english, spanish, piece => known.TryGetValue(Encoding.UTF8.GetString(piece), out var found) ? Encoding.UTF8.GetBytes(found) : null);

        Assert.Equal([.. "Face Camera:\nKeyboard: Space\nGamepad: "u8, .. icon, .. " Button"u8], localized!);
    }

    [Theory]
    [InlineData("Independiente  (Mastery: 3)", "Independiente  (Dominio: 3)", "Independent  (Mastery: 3)")]
    [InlineData("Independiente (total): 3", "Independiente (total): 3", "Standalone (all): 3")]
    public void A_piece_before_a_parenthesis_is_translated_unless_the_whole_piece_is(string original, string spanish, string expected)
    {
        var known = new Dictionary<string, string> { ["Independiente"] = "Independent\0", ["Independiente (total)"] = "Standalone (all)\0" };

        var localized = GameHooks.Localize(Encoding.UTF8.GetBytes(original), Encoding.UTF8.GetBytes(spanish),
            piece => known.TryGetValue(Encoding.UTF8.GetString(piece), out var found) ? Encoding.UTF8.GetBytes(found) : null);

        Assert.Equal(expected, Encoding.UTF8.GetString(localized!));
    }

    [Theory]
    [InlineData("2nd Ward, La Niebla", "Barrio 2.º, La Niebla", "2nd Ward, Mist")]
    [InlineData("Travel to 2nd Ward, La Niebla?", "¿Viajar al barrio 2.º, La Niebla?", "Travel to 2nd Ward, Mist?")]
    [InlineData("Plot 3, 2nd Ward, La Niebla (Small)", "Parcela 3, barrio 2.º, La Niebla (Pequeña)", "Plot 3, 2nd Ward, Mist (Small)")]
    [InlineData("Shared Estate (Plot 3, 2nd Ward, La Niebla)", "Propiedad compartida (parcela 3, barrio 2.º, La Niebla)", "Shared Estate (Plot 3, 2nd Ward, Mist)")]
    public void A_piece_between_commas_is_translated(string original, string spanish, string expected)
    {
        var localized = GameHooks.Localize(Encoding.UTF8.GetBytes(original), Encoding.UTF8.GetBytes(spanish),
            piece => piece.AsSpan().SequenceEqual("La Niebla"u8) ? "Mist\0"u8.ToArray() : null);

        Assert.Equal(expected, Encoding.UTF8.GetString(localized!));
    }

    [Theory]
    [InlineData("\uE090 Objetos", "\uE090 Items")]
    [InlineData("3. Objetos", "3. Items")]
    [InlineData("\uE090 Otra cosa", null)]
    [InlineData("Objetos", null)]
    public void A_name_after_an_icon_or_a_number_is_translated(string spanish, string? expected)
    {
        var text = Encoding.UTF8.GetBytes(spanish);

        var localized = GameHooks.Localize(text, text, piece => piece.AsSpan().SequenceEqual("Objetos"u8) ? "Items\0"u8.ToArray() : null);

        Assert.Equal(expected, localized is null ? null : Encoding.UTF8.GetString(localized));
    }

    [Fact]
    public void The_sheet_of_a_template_is_the_one_its_names_come_from()
    {
        byte[] sheet = [0x02, 0x28, 0x11, 0xFF, 0x0C, .. "FCChestName"u8, 0xE8, 0x03, 0x01, 0x03];

        Assert.Equal("fcchestname", GameHooks.SheetOf([0x02, 0x09, 0x07, 0xE8, 0x02, 0xFF, 0x04, 0xEE, 0x82, 0x90, 0x03, .. " "u8, .. sheet]));
        Assert.Null(GameHooks.SheetOf("Objetos"u8));
        Assert.Null(GameHooks.SheetOf([0x02, 0x28, 0x03, 0xE8, 0x02, 0x03]));
    }

    [Fact]
    public void A_text_joined_from_others_needs_the_original_of_all_of_them()
    {
        byte[] first = [0x02, 0x29, 0x03, 0xEA, 0x02, 0x03];
        byte[] second = [0x02, 0x29, 0x03, 0xEA, 0x03, 0x03];
        byte[] template = [.. first, .. ", "u8, .. second, .. "."u8];
        var known = new Dictionary<string, string> { ["Con un lancero"] = "With a lancer\0", ["hay un 30%: Magia"] = "there is a 30%: Magicks\0" };
        byte[]? LookUp(byte[] piece) => known.TryGetValue(Encoding.UTF8.GetString(piece), out var found) ? Encoding.UTF8.GetBytes(found) : null;

        Assert.Equal("With a lancer, there is a 30%: Magicks."u8, GameHooks.Rejoin(template, "Con un lancero, hay un 30%: Magia."u8, LookUp)!);
        Assert.Null(GameHooks.Rejoin(template, "Con un lancero, otra cosa."u8, LookUp));
        Assert.Null(GameHooks.Rejoin(template, "Con un lancero"u8, LookUp));

        // A player's name and surname, and one text alone.
        Assert.Null(GameHooks.Rejoin([.. first, .. " "u8, .. second], "Con un lancero hay un 30%: Magia"u8, LookUp));
        Assert.Null(GameHooks.Rejoin([.. first, .. "."u8], "Con un lancero."u8, LookUp));
    }

    [Fact]
    public unsafe void A_node_keeps_what_it_was_given_until_it_shows_something_else()
    {
        var given = new GivenTexts();
        fixed (byte* cell = "Una celda larga\0"u8)
        {
            given.Seen(1, cell, "Una \u0002\u0010\u0001\u0003celda larga"u8);
            given.Seen(1, cell, "Una \u0002\u0010\u0001\u0003celda larga"u8);
        }

        var found = given.For(1, "Una \u0002\u0010\u0001\u0003celda larga"u8);
        Assert.Equal("Una celda larga"u8, found!.Value.Text);

        // Changed by some other way than SetText: what it was given no longer applies.
        Assert.Null(given.For(1, "Otro texto"u8));
        Assert.Null(given.For(2, "Una celda larga"u8));
    }

    [Fact]
    public void Forgotten_pairs_no_longer_turn_a_text()
    {
        var composed = new ComposedTexts();
        composed.Add("Nv. \u0002\u0010\u0001\u0003100"u8, "Lv. \u0002\u0010\u0001\u0003100"u8, composedIsOriginal: false);
        composed.Clear();

        Assert.Equal(0, composed.Count);
        Assert.Null(composed.Find("Nv. \u0002\u0010\u0001\u0003100"u8, toOriginal: true));
        Assert.Null(composed.FindByShape("Nv. \u0002\u0010\u0001\u0003100"u8, toOriginal: true));
    }
}
