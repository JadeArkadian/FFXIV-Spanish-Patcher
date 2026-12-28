namespace XivSpanish.GameData;

/// <summary>
/// Result of tokenizing a SeString: a reversible text form where each binary payload
/// has been replaced by a stable, human-readable token (a "baliza", e.g. <c>$Num</c>),
/// plus the ordered mapping from each token occurrence back to its original payload bytes.
/// </summary>
/// <param name="Text">
/// The tokenized text: literal segments verbatim, payloads rendered as <c>&lt;Name&gt;</c>
/// (or <c>&lt;Name#2&gt;</c>, <c>&lt;Name#3&gt;</c>… when the same token name repeats in this string).
/// </param>
/// <param name="Tokens">
/// The tokens in left-to-right order. <see cref="TokenOccurrence.Token"/> matches the
/// exact string that appears in <see cref="Text"/>; <see cref="TokenOccurrence.Bytes"/>
/// holds the original payload bytes to reinsert.
/// </param>
public sealed record TokenizedSeString(string Text, IReadOnlyList<TokenOccurrence> Tokens);

/// <summary>One payload occurrence: its rendered token and the original bytes it stands for.</summary>
public sealed record TokenOccurrence(string Token, byte[] Bytes);

/// <summary>
/// The token vocabulary of <see cref="SeStringTreeTokenizer"/>: the delimiters, and the friendly name
/// each payload is shown with. The same payload bytes always give the same name.
/// </summary>
public static class SeStringTokenizer
{
    // Friendly names per macro kind byte (the byte right after 0x02). Names mirror Lumina's
    // MacroCode enum for the kinds that actually occur in the data; unknown kinds fall back
    // to "<Payload{HEXKIND}>" so every payload is still representable and reversible.
    private static readonly Dictionary<byte, string> KindNames = new()
    {
        [0x10] = "NewLine",
        [0x20] = "Num",
        [0x08] = "If",
        [0x09] = "Switch",
        [0x28] = "Sheet",
        [0x29] = "String",
        [0x31] = "EnNoun",
        [0x32] = "Split",
        [0x2B] = "Head",
        [0x2D] = "HeadAll",
        [0x2F] = "Lower",
        [0x12] = "Icon",
        [0x1E] = "Icon2",
        [0x48] = "ColorType",
        [0x49] = "EdgeColorType",
        [0x13] = "Color",
        [0x14] = "EdgeColor",
        [0x1A] = "Italic",
        [0x1B] = "Edge",
        [0x1F] = "Hyphen",
        [0x1D] = "Nbsp",
        [0x24] = "Sec",
        [0x22] = "Kilo",
        [0x07] = "Time",
        [0x06] = "ResetTime",
        [0x2C] = "Split",
        [0x26] = "Float",
        [0x50] = "Digit",
        [0x51] = "Ordinal",
        [0x60] = "Sound",
        [0x61] = "LevelPos",
        [0x42] = "SwitchPlatform",
        [0x41] = "SheetSub",
        [0x2E] = "Fixed",
    };

    /// <summary>The token opening delimiter. Literal occurrences are escaped on output.</summary>
    public const char TokenOpen = '<';

    /// <summary>The token closing delimiter.</summary>
    public const char TokenClose = '>';

    /// <summary>
    /// Returns the stable base token name for a payload (without the surrounding
    /// <c>&lt;&gt;</c> delimiters or <c>#N</c> suffix). Derived solely from the macro kind byte,
    /// so it is identical across the extractor and patcher for the same payload.
    /// </summary>
    internal static string BaseName(byte[] payload)
    {
        // Payload form is 0x02 <kind> <len/args...> 0x03; a lone 0x02/0x03 or non-UTF8 byte
        // captured as a Payload has length 1 and no kind byte.
        if (payload.Length >= 2 && payload[0] == 0x02)
        {
            var kind = payload[1];
            if (KindNames.TryGetValue(kind, out var name))
            {
                return name;
            }

            return $"Payload{kind:X2}";
        }

        return "Raw";
    }

    // Returns the longest token in <paramref name="candidates"/> that matches at position
    // <paramref name="start"/>, or null if none match. Since token keys include the closing
    // '>', "<Num>" and "<Num#2>" are distinct strings; longest-first is still harmless.
    internal static string? MatchTokenAt(string text, int start, IEnumerable<string> candidates)
    {
        string? best = null;
        foreach (var candidate in candidates)
        {
            if (start + candidate.Length <= text.Length
                && string.CompareOrdinal(text, start, candidate, 0, candidate.Length) == 0
                && (best is null || candidate.Length > best.Length))
            {
                best = candidate;
            }
        }

        return best;
    }
}
