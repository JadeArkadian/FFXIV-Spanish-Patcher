using System.Text;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The game shows some names (event NPCs) with the first letter of each word capitalized, while the
/// cell has them in lowercase. The capitalized copy is found through the lowercase form.
/// </summary>
internal static class Naming
{
    private const int MaxLength = 64;

    /// <summary>The text with each word starting in lowercase, or null when that changes nothing or it is no plain name.</summary>
    public static byte[]? Lower(ReadOnlySpan<byte> text)
    {
        if (text.Length is 0 or > MaxLength || text.IndexOfAnyInRange((byte)0, (byte)0x1F) >= 0)
        {
            return null;
        }

        var words = Encoding.UTF8.GetString(text).Split(' ');
        var lowered = string.Join(' ', words.Select(word => word.Length == 0 ? word : char.ToLowerInvariant(word[0]) + word[1..]));
        var bytes = Encoding.UTF8.GetBytes(lowered);
        return bytes.AsSpan().SequenceEqual(text) ? null : bytes;
    }

    /// <summary>
    /// The text with only its first letter in lowercase, or null when that changes nothing or it is no
    /// plain text. Some windows (duty names) capitalize a cell that starts in lowercase.
    /// </summary>
    public static byte[]? LowerFirst(ReadOnlySpan<byte> text)
    {
        if (text.Length is 0 or > 4 * MaxLength || text.IndexOfAnyInRange((byte)0, (byte)0x1F) >= 0)
        {
            return null;
        }

        var value = Encoding.UTF8.GetString(text);
        return char.IsUpper(value[0]) ? Encoding.UTF8.GetBytes(char.ToLowerInvariant(value[0]) + value[1..]) : null;
    }

    /// <summary>
    /// The text with every word but the first starting in lowercase, or null when that changes
    /// nothing. Some windows (action names) show a cell such as «A distancia de brazo» in title case.
    /// </summary>
    public static byte[]? SentenceCase(ReadOnlySpan<byte> text)
    {
        if (text.Length is 0 or > 4 * MaxLength || text.IndexOfAnyInRange((byte)0, (byte)0x1F) >= 0)
        {
            return null;
        }

        var words = Encoding.UTF8.GetString(text).Split(' ');
        var sentence = string.Join(' ', words.Select((word, i) => i == 0 || word.Length == 0 ? word : char.ToLowerInvariant(word[0]) + word[1..]));
        var bytes = Encoding.UTF8.GetBytes(sentence);
        return bytes.AsSpan().SequenceEqual(text) ? null : bytes;
    }

    /// <summary>
    /// The text in lowercase but its first letter, or null when it is not all capitals or no plain
    /// text. The title screen shows a mixed-case cell (French «Jouer») in capitals.
    /// </summary>
    public static byte[]? FromCapitals(ReadOnlySpan<byte> text)
    {
        if (text.Length is 0 or > 4 * MaxLength || text.IndexOfAnyInRange((byte)0, (byte)0x1F) >= 0)
        {
            return null;
        }

        var value = Encoding.UTF8.GetString(text);
        if (value.Count(char.IsLetter) < 2 || value.Any(char.IsLower))
        {
            return null;
        }

        return Encoding.UTF8.GetBytes(value[0] + value[1..].ToLowerInvariant());
    }

    /// <summary>A NUL-terminated text in capitals, NUL-terminated.</summary>
    public static byte[] Capitals(byte[] text) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(text).ToUpperInvariant());

    /// <summary>
    /// A NUL-terminated text cut to this many characters with «...», as a window shortens a name;
    /// whole if it fits. NUL-terminated.
    /// </summary>
    public static byte[] Shorten(byte[] nulText, int characters)
    {
        var text = Encoding.UTF8.GetString(nulText, 0, Array.IndexOf(nulText, (byte)0) is var end and >= 0 ? end : nulText.Length);
        return Encoding.UTF8.GetBytes((text.Length <= characters + 3 ? text : text[..characters].TrimEnd() + "...") + "\0");
    }

    /// <summary>A NUL-terminated text with its first letter capitalized, NUL-terminated.</summary>
    public static byte[] UpperFirst(byte[] text)
    {
        var length = Array.IndexOf(text, (byte)0);
        var value = Encoding.UTF8.GetString(text, 0, length < 0 ? text.Length : length);
        return value.Length == 0 ? [0] : [.. Encoding.UTF8.GetBytes(char.ToUpperInvariant(value[0]) + value[1..]), 0];
    }

    /// <summary>
    /// A NUL-terminated name with each word of more than two letters capitalized, as the game shows it,
    /// unless the cell already has capitals. Returns it NUL-terminated.
    /// </summary>
    // shortcut: approximates the game's rule (short words such as "de" or "of" stay lowercase), not read from the game.
    public static byte[] Capitalize(byte[] text)
    {
        var length = Array.IndexOf(text, (byte)0);
        var name = Encoding.UTF8.GetString(text, 0, length < 0 ? text.Length : length);
        if (name.Any(char.IsUpper))
        {
            return [.. Encoding.UTF8.GetBytes(name), 0];
        }

        var words = name.Split(' ').Select(word => word.Length > 2 ? char.ToUpperInvariant(word[0]) + word[1..] : word);
        return [.. Encoding.UTF8.GetBytes(string.Join(' ', words)), 0];
    }
}
