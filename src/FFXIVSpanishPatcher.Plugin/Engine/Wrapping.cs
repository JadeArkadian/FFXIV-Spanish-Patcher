namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Some windows (Talk, the objective list) wrap a text by inserting line break payloads after spaces.
/// The cell has none, so a wrapped text is looked up without them and its counterpart wrapped alike.
/// </summary>
internal static class Wrapping
{
    private static ReadOnlySpan<byte> LineBreak => [0x02, 0x10, 0x01, 0x03];

    /// <summary>The text without line breaks, or null when it has none.</summary>
    public static byte[]? Unwrap(ReadOnlySpan<byte> text)
    {
        if (text.IndexOf(LineBreak) < 0)
        {
            return null;
        }

        var result = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i..].StartsWith(LineBreak))
            {
                i += LineBreak.Length - 1;
            }
            else
            {
                result.Add(text[i]);
            }
        }

        return [.. result];
    }

    /// <summary>
    /// The text without the line breaks a window inserted after a space, keeping the cell's own ones
    /// (a tooltip's title and description). Null when that is the same as <see cref="Unwrap"/> or nothing.
    /// </summary>
    public static byte[]? UnwrapSoft(ReadOnlySpan<byte> text)
    {
        var result = new List<byte>(text.Length);
        bool removed = false, kept = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i..].StartsWith(LineBreak))
            {
                if (i > 0 && text[i - 1] == (byte)' ')
                {
                    removed = true;
                    i += LineBreak.Length - 1;
                    continue;
                }

                kept = true;
            }

            result.Add(text[i]);
        }

        return removed && kept ? [.. result] : null;
    }

    /// <summary>
    /// The text without the line breaks that follow a space, and those after them: what a node that
    /// wraps by itself is given, or it wraps the breaks again and a line ending at the edge gains an
    /// empty one each time. Returns it NUL-terminated.
    /// </summary>
    /// <remarks>shortcut: a cell's own break after a space would go too; none seen in windows that wrap by themselves.</remarks>
    public static byte[] WithoutSoftBreaks(byte[] text)
    {
        var result = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text.AsSpan(i).StartsWith(LineBreak) && result.Count > 0 && result[^1] == (byte)' ')
            {
                i += LineBreak.Length - 1;
                continue;
            }

            result.Add(text[i]);
        }

        return [.. result];
    }

    /// <summary>
    /// Like <see cref="Unwrap"/>, for windows that also show the cell's own line breaks as carriage
    /// returns: those become line break payloads again. Null when there are none.
    /// </summary>
    public static byte[]? UnwrapReturns(ReadOnlySpan<byte> text)
        => text.IndexOf((byte)0x0D) >= 0 && Unwrap(text) is { } plain ? ComposedTexts.Returns(plain, back: true) : null;

    /// <summary>
    /// Breaks a NUL-terminated text after a space wherever a line would be longer than the longest line
    /// of <paramref name="shape"/>, counted in characters. Returns it NUL-terminated.
    /// </summary>
    public static byte[] Wrap(byte[] text, ReadOnlySpan<byte> shape)
    {
        var width = 0;
        var line = 0;
        for (var i = 0; i < shape.Length; i++)
        {
            if (shape[i..].StartsWith(LineBreak) || shape[i] == 0x0D)
            {
                width = Math.Max(width, line);
                line = 0;
                i += shape[i] == 0x0D ? 0 : LineBreak.Length - 1;
            }
            else if (shape[i] == 0x02)
            {
                // shortcut: a payload with a multi-byte length is not skipped, wrapping is then a bit off.
                i = SkipPayload(shape, i);
            }
            else if ((shape[i] & 0xC0) != 0x80)
            {
                line++;
            }
        }

        width = Math.Max(width, line);
        var length = Array.IndexOf(text, (byte)0);
        var body = text.AsSpan(0, length < 0 ? text.Length : length);
        var result = new List<byte>(body.Length + 16);
        int lineLength = 0, lastSpace = -1, charsAfterSpace = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i..].StartsWith(LineBreak))
            {
                // The text's own line break starts a new line.
                result.AddRange(LineBreak);
                i += LineBreak.Length - 1;
                (lineLength, lastSpace, charsAfterSpace) = (0, -1, 0);
                continue;
            }

            if (body[i] == 0x02)
            {
                var end = SkipPayload(body, i);
                for (var j = i; j <= end; j++)
                {
                    result.Add(body[j]);
                }

                i = end;
                continue;
            }

            result.Add(body[i]);
            if ((body[i] & 0xC0) == 0x80)
            {
                continue;
            }

            if (body[i] == 0x0D)
            {
                (lineLength, lastSpace, charsAfterSpace) = (0, -1, 0);
                continue;
            }

            lineLength++;
            charsAfterSpace++;
            if (body[i] == (byte)' ')
            {
                lastSpace = result.Count;
                charsAfterSpace = 0;
            }

            if (lineLength > width && lastSpace > 0)
            {
                result.InsertRange(lastSpace, LineBreak.ToArray());
                lineLength = charsAfterSpace;
                lastSpace = -1;
            }
        }

        result.Add(0);
        return [.. result];
    }

    /// <summary>
    /// The stretch of a NUL-terminated text that goes with one of the pages its counterpart was split
    /// into. The lines are shared out in proportion, with no more on a page than the fullest one has, so
    /// that none is lost when the two texts do not fill the same number of pages. Returns it NUL-terminated.
    /// </summary>
    /// <remarks>shortcut: a text that does not fit in all the pages together leaves the lines left over on the last one.</remarks>
    public static byte[] Page(byte[] other, IReadOnlyList<byte[]> pages, int page)
    {
        // Every page, because the last one may be a single short line.
        var shape = pages.SelectMany(text => (byte[])[.. text, .. LineBreak]).ToArray();
        var lines = Lines(Wrap(other, shape).AsSpan()[..^1]);
        var counts = pages.Select(text => Lines(text).Count).ToArray();
        var total = counts.Sum();
        var room = counts.Max();

        // A text with fewer lines than pages repeats one instead of leaving a page empty.
        var from = Math.Min(StartOf(page), lines.Count - 1);
        var to = Math.Max(StartOf(page + 1), from + 1);
        var result = new List<byte>();
        for (var i = from; i < to; i++)
        {
            if (i > from)
            {
                result.AddRange(LineBreak);
            }

            result.AddRange(lines[i]);
        }

        result.Add(0);
        return [.. result];

        int StartOf(int index)
        {
            if (index == pages.Count)
            {
                return lines.Count;
            }

            var share = (int)Math.Round((double)counts.Take(index).Sum() * lines.Count / total, MidpointRounding.AwayFromZero);
            return Math.Min(room * index, Math.Max(share, lines.Count - (room * (pages.Count - index))));
        }
    }

    /// <summary>The lines of a text, at least one; a break at the end starts none.</summary>
    private static List<byte[]> Lines(ReadOnlySpan<byte> text)
    {
        var lines = new List<byte[]>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var length = text[i] == 0x0D ? 1 : text[i..].StartsWith(LineBreak) ? LineBreak.Length : 0;
            if (length > 0)
            {
                lines.Add(text[start..i].ToArray());
                start = i + length;
                i = start - 1;
            }
            else if (text[i] == 0x02)
            {
                i = SkipPayload(text, i);
            }
        }

        if (start < text.Length || lines.Count == 0)
        {
            lines.Add(text[start..].ToArray());
        }

        return lines;
    }

    internal static int SkipPayload(ReadOnlySpan<byte> text, int start)
    {
        // 02, type, length (value + 1 when below F0), contents, 03.
        if (start + 2 < text.Length && text[start + 2] is > 0 and < 0xF0)
        {
            var end = start + 2 + (text[start + 2] - 1) + 1;
            if (end < text.Length && text[end] == 0x03)
            {
                return end;
            }
        }

        return start;
    }
}
