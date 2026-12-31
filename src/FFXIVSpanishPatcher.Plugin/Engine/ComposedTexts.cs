namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>Recent compositions in both directions; a text on screen that is one of them has its pair.</summary>
internal sealed class ComposedTexts(int capacity = 8192)
{
    private readonly Lock _lock = new();
    private Dictionary<uint, (byte[] From, byte[] To, bool FromIsOriginal)> _pairs = [];

    // When full, the current pairs become the older ones and the oldest are dropped.
    private Dictionary<uint, (byte[] From, byte[] To, bool FromIsOriginal)> _older = [];

    public int Count { get { lock (_lock) { return _pairs.Count + _older.Count; } } }

    public void Add(ReadOnlySpan<byte> composed, ReadOnlySpan<byte> other, bool composedIsOriginal)
    {
        if (composed.SequenceEqual(other))
        {
            return;
        }

        // Talk takes the speaker's tag off the text, «(-Carta de Cemi-)», and shows it as the title.
        if (SpeakerEnd(composed) is > 2 and var end && SpeakerEnd(other) is > 2 and var otherEnd)
        {
            Add(composed[2..end], other[2..otherEnd], composedIsOriginal);
            Add(composed[(end + 2)..], other[(otherEnd + 2)..], composedIsOriginal);
        }

        lock (_lock)
        {
            if (_pairs.Count >= capacity)
            {
                (_older, _pairs) = (_pairs, []);
            }

            Pair(composed.ToArray(), other.ToArray(), composedIsOriginal);
            if (composed.IndexOf((byte)0x02) >= 0 || other.IndexOf((byte)0x02) >= 0)
            {
                if (_shapes.Count >= 2 * capacity)
                {
                    _shapes.Clear();
                }

                AddShape(composed.ToArray(), other.ToArray(), composedIsOriginal);
                AddShape(other.ToArray(), composed.ToArray(), !composedIsOriginal);
            }

            // Windows such as Talk show a line break payload as a plain carriage return, and tooltips a line feed too.
            if (composed.IndexOf(LineBreak) >= 0 || other.IndexOf(LineBreak) >= 0 || composed.IndexOf((byte)0x0A) >= 0 || other.IndexOf((byte)0x0A) >= 0)
            {
                Pair(Returns(composed), Returns(other), composedIsOriginal);
            }

            // Talk also shows a hyphen payload as a plain hyphen.
            if (composed.IndexOf(Hyphen) >= 0 || other.IndexOf(Hyphen) >= 0)
            {
                Pair(PlainHyphens(Returns(composed)), PlainHyphens(Returns(other)), composedIsOriginal);
            }
        }
    }

    /// <summary>Where the «-)» of a leading speaker's tag is, or 2 or less when there is none or it is empty.</summary>
    private static int SpeakerEnd(ReadOnlySpan<byte> text) => text.StartsWith("(-"u8) ? text.IndexOf("-)"u8) : -1;

    public void Clear()
    {
        lock (_lock)
        {
            (_pairs, _older) = ([], []);
            _shapes.Clear();
        }
    }

    private static ReadOnlySpan<byte> LineBreak => [0x02, 0x10, 0x01, 0x03];

    private static ReadOnlySpan<byte> Hyphen => [0x02, 0x1F, 0x01, 0x03];

    // Composed texts by their shape: the text without payloads and carriage returns.
    private readonly Dictionary<uint, (byte[] Shape, byte[] To, bool FromIsOriginal)> _shapes = [];

    private void AddShape(byte[] from, byte[] to, bool fromIsOriginal)
    {
        var shape = Shape(from);
        _shapes[RowStore.Hash(shape)] = (shape, to, fromIsOriginal);
    }

    /// <summary>
    /// The NUL-terminated pair of a composed text whose payloads a window encoded its own way, with
    /// the payloads the window shows when they match one to one. Null if there is none.
    /// </summary>
    public byte[]? FindByShape(ReadOnlySpan<byte> text, bool toOriginal)
    {
        if (text.IndexOf((byte)0x02) < 0)
        {
            return null;
        }

        var shape = Shape(text);
        byte[] other;
        lock (_lock)
        {
            if (!_shapes.TryGetValue(RowStore.Hash(shape), out var found) || !found.Shape.AsSpan().SequenceEqual(shape) || found.FromIsOriginal == toOriginal)
            {
                return null;
            }

            other = text.IndexOf((byte)0x0D) >= 0 ? Returns(found.To) : found.To;
        }

        var theirs = Payloads(text);
        var ours = Payloads(other);
        if (theirs.Count != ours.Count)
        {
            return [.. other, 0];
        }

        var result = new List<byte>(other.Length + 16);
        var last = 0;
        for (var i = 0; i < ours.Count; i++)
        {
            result.AddRange(other.AsSpan(last, ours[i].Start - last));
            result.AddRange(text[theirs[i].Start..(theirs[i].End + 1)]);
            last = ours[i].End + 1;
        }

        result.AddRange(other.AsSpan(last));
        result.Add(0);
        return [.. result];
    }

    internal static byte[] Shape(ReadOnlySpan<byte> text)
    {
        var result = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == 0x02 && Wrapping.SkipPayload(text, i) is var end && end > i)
            {
                i = end;
            }
            else if (text[i] is not (0x0D or 0x0A))
            {
                result.Add(text[i]);
            }
        }

        return [.. result];
    }

    private static List<(int Start, int End)> Payloads(ReadOnlySpan<byte> text)
    {
        var payloads = new List<(int Start, int End)>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == 0x02 && Wrapping.SkipPayload(text, i) is var end && end > i)
            {
                payloads.Add((i, end));
                i = end;
            }
        }

        return payloads;
    }

    private void Pair(byte[] from, byte[] to, bool fromIsOriginal)
    {
        _pairs[RowStore.Hash(from)] = (from, [.. to, 0], fromIsOriginal);
        _pairs[RowStore.Hash(to)] = (to, [.. from, 0], !fromIsOriginal);
    }

    /// <summary>Line break payloads and line feeds as carriage returns, or with <paramref name="back"/> returns as payloads.</summary>
    internal static byte[] Returns(ReadOnlySpan<byte> text, bool back = false)
    {
        var result = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (back && text[i] == 0x0D)
            {
                result.AddRange(LineBreak);
            }
            else if (!back && text[i..].StartsWith(LineBreak))
            {
                result.Add(0x0D);
                i += LineBreak.Length - 1;
            }
            else if (!back && text[i] == 0x0A)
            {
                // The font code module formats a line break as a line feed; the tooltip shows a carriage return.
                result.Add(0x0D);
            }
            else
            {
                result.Add(text[i]);
            }
        }

        return [.. result];
    }

    private static byte[] PlainHyphens(ReadOnlySpan<byte> text)
    {
        var result = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var hyphen = text[i..].StartsWith(Hyphen);
            result.Add(hyphen ? (byte)'-' : text[i]);
            i += hyphen ? Hyphen.Length - 1 : 0;
        }

        return [.. result];
    }

    /// <summary>The NUL-terminated pair of a composed text in either language, or null.</summary>
    public byte[]? Other(ReadOnlySpan<byte> text, out bool textIsOriginal)
    {
        lock (_lock)
        {
            var found = TryGet(text, out var pair);
            textIsOriginal = found && pair.FromIsOriginal;
            return found ? pair.To : null;
        }
    }

    /// <summary>The NUL-terminated pair of a composed text when it is in the language being left, or null.</summary>
    public byte[]? Find(ReadOnlySpan<byte> text, bool toOriginal)
    {
        lock (_lock)
        {
            return TryGet(text, out var pair) && pair.FromIsOriginal != toOriginal ? pair.To : null;
        }
    }

    private bool TryGet(ReadOnlySpan<byte> text, out (byte[] From, byte[] To, bool FromIsOriginal) pair)
    {
        var hash = RowStore.Hash(text);
        return (_pairs.TryGetValue(hash, out pair) && pair.From.AsSpan().SequenceEqual(text))
            || (_older.TryGetValue(hash, out pair) && pair.From.AsSpan().SequenceEqual(text));
    }
}
