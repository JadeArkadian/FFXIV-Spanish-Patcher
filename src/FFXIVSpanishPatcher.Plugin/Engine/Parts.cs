namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// A text made of lines, each maybe in 《》 brackets, as name plates join a name and a title, or as
/// detail windows join several cells.
/// </summary>
internal static class Parts
{
    private static ReadOnlySpan<byte> Open => "《"u8;

    private static ReadOnlySpan<byte> Close => "》"u8;

    /// <param name="Before">Line breaks and payloads (colours, icons) before the text; the last part may be only these.</param>
    public readonly record struct Part(byte[] Before, byte[] Open, byte[] Inner, byte[] Close);

    /// <summary>
    /// The runs of plain text between line breaks and payloads, or null when there is no such break or
    /// the text has other control bytes.
    /// </summary>
    /// <param name="names">Also apart the names a run joins with a slash: «‹icon›Paladín / Gladiador».</param>
    public static List<Part>? Split(ReadOnlySpan<byte> text, bool names = false)
    {
        var parts = new List<Part>();
        var before = new List<byte>();
        var (start, split) = (0, false);
        for (var i = 0; i < text.Length;)
        {
            if (text[i] is not (0x02 or (byte)'\n' or (byte)'\r'))
            {
                if (text[i] < 0x20)
                {
                    return null;
                }

                i++;
                continue;
            }

            Add(text[start..i]);
            var end = text[i] == 0x02 ? Wrapping.SkipPayload(text, i) : i;
            before.AddRange(text[i..(end + 1)]);
            (i, start, split) = (end + 1, end + 1, true);
        }

        Add(text[start..]);
        if (before.Count > 0)
        {
            parts.Add(new Part([.. before], [], [], []));
        }

        return split || parts is [{ Close.Length: > 0 }] ? parts : null;

        void Add(ReadOnlySpan<byte> run)
        {
            if (run.IsEmpty)
            {
                return;
            }

            if (names && run.IndexOf(" / "u8) is var slash and > 0 && slash + 3 < run.Length)
            {
                parts.Add(new Part([.. before], [], run[..slash].ToArray(), " / "u8.ToArray()));
                before.Clear();
                Add(run[(slash + 3)..]);
                return;
            }

            // A tooltip follows a name with its key binding: «Represalia [Alt+7]».
            var keys = run.EndsWith("]"u8) ? run.LastIndexOf(" ["u8) : -1;
            // An item's name is followed by its quality icon: «Anillo de peltre ‹icon›».
            var name = run.EndsWith("\uE03C"u8) || run.EndsWith("\uE03D"u8) ? run[..^3].TrimEnd((byte)' ').Length : 0;
            // A list numbers a name: «3. Amistoso», a rank in the reputation window.
            var number = Numbered(run);
            parts.Add(run.StartsWith(Open) && run.EndsWith(Close) && run.Length > Open.Length + Close.Length
                ? new Part([.. before], Open.ToArray(), run[Open.Length..^Close.Length].ToArray(), Close.ToArray())
                : keys > 0 ? new Part([.. before], [], run[..keys].ToArray(), run[keys..].ToArray())
                : name > 0 ? new Part([.. before], [], run[..name].ToArray(), run[name..].ToArray())
                : number > 0 ? new Part([.. before], run[..number].ToArray(), run[number..].ToArray(), [])
                : new Part([.. before], [], run.ToArray(), []));
            before.Clear();
        }
    }

    /// <summary>The length of a leading «3. », or 0 when the run does not start so or has nothing after it.</summary>
    private static int Numbered(ReadOnlySpan<byte> run)
    {
        var digits = run.IndexOfAnyExceptInRange((byte)'0', (byte)'9');
        return digits > 0 && run[digits..].StartsWith(". "u8) && run.Length > digits + 2 ? digits + 2 : 0;
    }
}
