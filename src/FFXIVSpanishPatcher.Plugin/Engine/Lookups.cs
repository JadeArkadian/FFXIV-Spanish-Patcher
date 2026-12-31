using System.Text;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>Where a screen text's counterpart may be, besides the cells asked for on the press.</summary>
internal interface ICounterparts
{
    /// <summary>The counterpart among the cells asked for; ambiguous when several fit and none is preferred.</summary>
    byte[]? Find(byte[] text, nint pointer, out bool ambiguous);

    /// <summary>The counterpart of a text the game composed, or of a cell whose row is gone.</summary>
    byte[]? Paired(byte[] text);

    /// <summary>The counterpart of a composed text whose payloads a window encoded its own way.</summary>
    byte[]? Shaped(byte[] text);

    /// <summary>The original cell a shortened text starts, read from the data files.</summary>
    byte[]? StartingWith(byte[] prefix);

    /// <summary>Among several cells with this text, the one counterpart written in capitals; null when none or several are.</summary>
    byte[]? FindInCapitals(byte[] text);
}

/// <summary>
/// The ways a screen text is looked up, in order. The same list tells the press which texts to ask
/// the cells for and then where the counterpart is: a way added to one and not the other used to
/// leave a text in the wrong language without any error.
/// </summary>
internal static class Lookups
{
    internal enum Kind
    {
        Cell,
        CellOrPaired,
        Paired,
        Shape,
        Shortened,
    }

    /// <param name="Back">Turns the counterpart of <paramref name="Text"/> into what the node shows.</param>
    /// <param name="Restore">Write back what the node was given, not what it shows: a node that wraps by itself would wrap the text again.</param>
    /// <param name="Composed">Counted as a composed text in the report.</param>
    /// <param name="Remember">Teach the composed texts the pair: name plates write their text again every frame.</param>
    /// <param name="Capitals">Shown in capitals: among several cells, the counterpart in capitals is the one.</param>
    internal sealed record Lookup(byte[] Text, nint Pointer, Kind From, Func<byte[], byte[]> Back,
        bool Restore = false, bool Composed = false, bool Remember = false, bool Capitals = false);

    /// <param name="Whole">The text a window split into pages, one of them on screen.</param>
    /// <param name="Back">Turns the counterpart of <paramref name="Whole"/> into that page of it.</param>
    internal sealed record Page(byte[] Whole, Func<byte[], byte[]> Back);

    /// <param name="Parts">For a text of several lines (a name and its 《title》), the ways to look up each line alone.</param>
    /// <param name="Names">The same with the names each line joins with a slash apart, for when no line is found whole; null when none does.</param>
    /// <param name="Remember">Whether the shown text tells its counterpart by itself: a shortened name may be several.</param>
    internal sealed record Plan(byte[] Text, byte[]? Source, List<Lookup> Whole, List<(Parts.Part Part, List<Lookup> Ways)>? Parts,
        List<(Parts.Part Part, List<Lookup> Ways)>? Names, bool Remember);

    /// <param name="Remember">The pair to add to the composed texts, from the text shown to <paramref name="Other"/>.</param>
    internal sealed record Choice(byte[] Other, byte[]? Restore, bool Composed, bool Remember);

    /// <param name="text">What the node shows, without its NUL.</param>
    /// <param name="source">What the node was given before wrapping or shortening it, when different.</param>
    /// <param name="page">The text this one is a page of, if any.</param>
    /// <param name="full">The text the window shortened to this one, if it still holds it.</param>
    public static Plan For(byte[] text, nint pointer, byte[]? source, nint sourcePointer, bool toOriginal, Page? page = null, byte[]? full = null)
    {
        static byte[] Same(byte[] other) => other;
        var whole = new List<Lookup> { new(text, pointer, Kind.Cell, Same) };
        if (source is not null)
        {
            // Given back wrapped, the node would wrap it again and add a line each time.
            whole.Add(new(source, sourcePointer, Kind.CellOrPaired, Same, Restore: true));
        }

        if (page is not null)
        {
            whole.Add(new(page.Whole, pointer, Kind.CellOrPaired, page.Back));
        }

        whole.Add(new(text, pointer, Kind.Paired, Same, Composed: true));

        // Talk and the objective list wrap a cell by inserting line breaks: look it up without them and
        // wrap the other version to the same width.
        if (Wrapping.Unwrap(text) is { } plain)
        {
            whole.Add(new(plain, pointer, Kind.CellOrPaired, other => Wrapping.Wrap(other, text)));
        }

        // A tooltip wraps a cell that has its own line break, between title and description.
        if (Wrapping.UnwrapSoft(text) is { } soft)
        {
            whole.Add(new(soft, pointer, Kind.CellOrPaired, other => Wrapping.Wrap(other, text)));
        }

        // A window may encode a composed text's payloads its own way (Gpose tooltips and their gamepad icons).
        // After the wrapped ones: a shape has no line breaks, so a dialogue would come back in one long line.
        whole.Add(new(text, pointer, Kind.Shape, Same, Composed: true));

        // A window shortened a name to fit («Muelles inferiores de Li...»): the text it starts.
        if (toOriginal && text.AsSpan().EndsWith("..."u8))
        {
            var prefix = text[..^3];
            var characters = Encoding.UTF8.GetCharCount(prefix);
            // One with payloads goes by its parts, below: cut here as text, its payloads would break.
            if (full is not null && full.AsSpan().IndexOfAnyInRange((byte)0, (byte)0x1F) < 0)
            {
                whole.Add(new(full, pointer, Kind.CellOrPaired, other => Naming.Shorten(other, characters)));
            }

            whole.Add(new(prefix, pointer, Kind.Shortened, other => Naming.Shorten(other, characters), Composed: true));
        }

        // Same as unwrapping, for windows (duty descriptions) that also show the cell's own breaks as
        // carriage returns.
        if (Wrapping.UnwrapReturns(text) is { } plainBreaks)
        {
            whole.Add(new(plainBreaks, pointer, Kind.Cell, other => Wrapping.Wrap(ComposedTexts.Returns(other), text)));
        }

        // Event NPC names are capitalized copies of a lowercase cell.
        if (Naming.Lower(text) is { } lower)
        {
            whole.Add(new(lower, pointer, Kind.Cell, Naming.Capitalize, Remember: true));
        }

        // Duty names capitalize a cell that starts in lowercase, and action names show one in title case.
        var basis = source ?? text;
        if (Naming.LowerFirst(basis) is { } lowerFirst)
        {
            whole.Add(new(lowerFirst, sourcePointer, Kind.CellOrPaired, Naming.UpperFirst, Restore: true));
        }

        if (Naming.SentenceCase(basis) is { } sentence)
        {
            whole.Add(new(sentence, sourcePointer, Kind.CellOrPaired, Naming.Capitalize, Restore: true));
        }

        // The title screen shows its buttons in capitals, whatever case the cell has.
        if (Naming.FromCapitals(basis) is { } fromCapitals)
        {
            whole.Add(new(fromCapitals, sourcePointer, Kind.CellOrPaired, Naming.Capitals, Restore: true, Capitals: true));
        }

        // Name plates join a name and a 《title》, and detail windows several cells, on separate lines.
        var parts = Parts.Split(basis)?.ConvertAll(part => (part, PartWays(part.Inner, pointer)));

        // A list shortened a coloured name («‹colour›Pergamino de orquestrión: Locura...»): look up the
        // whole one, and cut its counterpart to the same room. One that ends so by itself is already whole.
        var shortened = false;
        if (toOriginal && full is not null && parts?.FindAll(part => part.Item1.Inner.Length > 0) is [var shown]
            && shown.Item1.Inner.AsSpan().EndsWith("..."u8)
            && Parts.Split(full) is { } fullParts && fullParts.FindAll(part => part.Inner.Length > 0) is [var entire]
            && !entire.Inner.AsSpan().SequenceEqual(shown.Item1.Inner))
        {
            shortened = true;
            var room = Encoding.UTF8.GetCharCount(shown.Item1.Inner) - 3;
            parts = fullParts.ConvertAll(part => (part, PartWays(part.Inner, pointer)
                .ConvertAll(way => way with { Back = other => Naming.Shorten(way.Back(other), room) })));
        }

        // The job filter of the exchange window: «‹icons›Paladín / Gladiador».
        var names = basis.AsSpan().IndexOf(" / "u8) < 0 ? null
            : Parts.Split(basis, names: true)?.ConvertAll(part => (part, PartWays(part.Inner, pointer)));
        return new Plan(text, source, whole, parts, names, Remember: source is null && !shortened);
    }

    private static List<Lookup> PartWays(byte[] inner, nint pointer)
    {
        static byte[] Same(byte[] other) => other;
        var ways = new List<Lookup>();
        if (inner.Length == 0)
        {
            return ways;
        }

        ways.Add(new(inner, pointer, Kind.Cell, Same));
        if (Naming.Lower(inner) is { } lower)
        {
            ways.Add(new(lower, pointer, Kind.Cell, Naming.Capitalize));
        }

        if (Naming.LowerFirst(inner) is { } lowerFirst)
        {
            ways.Add(new(lowerFirst, pointer, Kind.CellOrPaired, Naming.UpperFirst));
        }

        if (Naming.SentenceCase(inner) is { } sentence)
        {
            ways.Add(new(sentence, pointer, Kind.CellOrPaired, Naming.Capitalize));
        }

        ways.Add(new(inner, pointer, Kind.Paired, Same));
        return ways;
    }

    /// <summary>Every text the plan looks for among the cells, to ask for before the switch.</summary>
    public static IEnumerable<(byte[] Text, nint Pointer)> Asked(Plan plan)
    {
        var all = plan.Whole.Concat(plan.Parts?.SelectMany(part => part.Ways) ?? [])
            .Concat(plan.Names?.SelectMany(part => part.Ways) ?? []);
        return all.Where(way => way.From is Kind.Cell or Kind.CellOrPaired).Select(way => (way.Text, way.Pointer));
    }

    /// <summary>The first way that finds a counterpart, or null; <paramref name="ambiguous"/> when a cell lookup found several.</summary>
    public static Choice? Choose(Plan plan, ICounterparts from, out bool ambiguous)
    {
        ambiguous = false;
        foreach (var way in plan.Whole)
        {
            if (Answer(way, from, ref ambiguous) is { } found)
            {
                return new Choice(way.Back(found), way.Restore ? plan.Source : null, way.Composed, way.Remember);
            }
        }

        // The name plate writes its text again every frame: let it find the other one.
        return (Rebuild(plan.Parts, from, ref ambiguous) ?? Rebuild(plan.Names, from, ref ambiguous)) is { } rebuilt
            ? new Choice(rebuilt, plan.Source, Composed: false, plan.Remember) : null;
    }

    /// <summary>The text with each part that has a counterpart changed, NUL-terminated; null when none has.</summary>
    private static byte[]? Rebuild(List<(Parts.Part Part, List<Lookup> Ways)>? parts, ICounterparts from, ref bool ambiguous)
    {
        if (parts is null)
        {
            return null;
        }

        var changed = false;
        var rebuilt = new List<byte>();
        foreach (var (part, ways) in parts)
        {
            byte[]? found = null;
            foreach (var way in ways)
            {
                if (Answer(way, from, ref ambiguous) is { } answer)
                {
                    found = way.Back(answer);
                    break;
                }
            }

            changed |= found is not null;
            rebuilt.AddRange(part.Before);
            rebuilt.AddRange(part.Open);
            rebuilt.AddRange(found is null ? part.Inner : found.AsSpan(0, found.Length - 1).ToArray());
            rebuilt.AddRange(part.Close);
        }

        return changed ? [.. rebuilt, 0] : null;
    }

    private static byte[]? Answer(Lookup way, ICounterparts from, ref bool ambiguous)
    {
        byte[]? found = null;
        if (way.From is Kind.Cell or Kind.CellOrPaired)
        {
            found = from.Find(way.Text, way.Pointer, out var several);
            if (several && way.Capitals)
            {
                found = from.FindInCapitals(way.Text);
                several = found is null;
            }

            ambiguous |= several;
        }

        return found ?? way.From switch
        {
            Kind.CellOrPaired or Kind.Paired => from.Paired(way.Text),
            Kind.Shape => from.Shaped(way.Text),
            Kind.Shortened => from.StartingWith(way.Text),
            _ => null,
        };
    }
}
