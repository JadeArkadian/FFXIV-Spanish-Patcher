using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.String;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>Each text the game composes, composed again in the other language.</summary>
internal sealed unsafe partial class GameHooks
{
    private delegate nint MacroDelegate(nint decoder, byte* template, nint parameters, nint output);

    private readonly Hook<MacroDelegate>? _macroHook;

    // The game's name for an object: kind of lookup (0 = by kind), name id, object kind, and a flag.
    private readonly delegate* unmanaged<int, uint, uint, uint, byte*> _objectName;
    private long _composeTicks;

    [ThreadStatic]
    private static int _composing;

    /// <summary>Composed texts paired with their other language, and what looking for the pairs cost.</summary>
    public int ComposedCount;

    public TimeSpan ComposeTime => Stopwatch.GetElapsedTime(0, Interlocked.Read(ref _composeTicks));

    /// <summary>Why composed texts no longer switch with the key, or null.</summary>
    public string? ComposeFailure { get; private set; }

    /// <summary>Why the names of characters no longer switch with the key, or null.</summary>
    public string? NamesFailure { get; private set; }

    /// <summary>
    /// The name the game would give this object now, built from the rows as they are switched; empty
    /// when the game's function was not found. Main thread only. Not composed twice: the caller is
    /// the one switching names.
    /// </summary>
    public byte[] ObjectNameOf(uint nameId, uint kind)
    {
        if (_objectName == null)
        {
            return [];
        }

        _composing++;
        try
        {
            var name = _objectName(0, nameId, kind, 1);
            return name == null ? [] : MemoryMarshal.CreateReadOnlySpanFromNullTerminated(name).ToArray();
        }
        finally
        {
            _composing--;
        }
    }

    /// <summary>
    /// The categories changed: a pair made before may turn a text toward the language its category no
    /// longer shows.
    /// </summary>
    public void ForgetPairs()
    {
        Composed.Clear();
        Rows.Retired.Clear();
    }

    /// <summary>
    /// When the game composes a text from a cell, it composes it again from the cell's other
    /// language, with the same parameters. The pair lets a key press point the screen at the version
    /// the game itself built, without editing any text.
    /// </summary>
    private nint Macro(nint decoder, byte* template, nint parameters, nint output)
    {
        if (_composing > 0 || ComposeFailure is not null || template == null || output == 0)
        {
            return _macroHook!.OriginalDisposeSafe(decoder, template, parameters, output);
        }

        // Nested calls are not composed: the decoder's scratch state still belongs to the outer call.
        _composing++;
        try
        {
            var result = _macroHook!.OriginalDisposeSafe(decoder, template, parameters, output);
            if (!_texts.TryRead())
            {
                return result;
            }

            try
            {
                ComposeOther(decoder, template, parameters, (Utf8String*)output);
            }
            catch (Exception exception)
            {
                // An exception must not cross into the game. Composition goes on in one language.
                ComposeFailure = exception.Message;
                _log.Error(exception, "No longer composing texts in the other language.");
            }
            finally
            {
                _texts.EndRead();
            }

            return result;
        }
        finally
        {
            _composing--;
        }
    }

    private void ComposeOther(nint decoder, byte* template, nint parameters, Utf8String* output)
    {
        var started = Stopwatch.GetTimestamp();
        var templateText = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(template);
        // A template the game composed before, such as an item name in colour, has its pair too.
        var other = Rows.Counterpart(templateText, out var fromOriginal) ?? Composed.Other(templateText, out fromOriginal);

        // A cell whose row the game does not hold, or shares its text with others: the original from the data files.
        if (other is null && Game.Original(templateText, withMacros: true) is { } original)
        {
            (other, fromOriginal) = (original, false);
        }
        if (other is null)
        {
            var joined = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(output->StringPtr);
            var rejoined = Rejoin(templateText, joined, piece => Composed.Find(piece, toOriginal: true) ?? LookUpPiece(piece));
            if (rejoined is null && SheetOf(templateText) is { } sheet)
            {
                // The same template in both languages, with names of a sheet in it: «‹icon› Objetos».
                rejoined = Localize(joined, joined, piece => Game.Original(piece, sheet: sheet));
            }

            if (rejoined is not null)
            {
                Composed.Add(joined, rejoined, composedIsOriginal: false);
                Interlocked.Increment(ref ComposedCount);
            }

            Interlocked.Add(ref _composeTicks, Stopwatch.GetTimestamp() - started);
            return;
        }

        var composed = Utf8String.CreateEmpty();
        try
        {
            fixed (byte* otherTemplate = other)
            {
                _macroHook!.OriginalDisposeSafe(decoder, otherTemplate, parameters, (nint)composed);
            }

            var spanishOutput = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(output->StringPtr);
            var composedText = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(composed->StringPtr);
            var localized = fromOriginal ? null : Localize(composedText, spanishOutput, LookUpPiece);
            Composed.Add(spanishOutput, localized ?? composedText, fromOriginal);
        }
        finally
        {
            composed->Dtor(true);
        }

        Interlocked.Increment(ref ComposedCount);
        Interlocked.Add(ref _composeTicks, Stopwatch.GetTimestamp() - started);
    }

    private byte[]? LookUpPiece(byte[] spanish)
        => (Rows.Counterpart(spanish, out var isOriginal) is { } found && !isOriginal ? found : null) ?? Game.Original(spanish);

    /// <summary>The sheet a template takes its first name from, in lower case, or null.</summary>
    internal static string? SheetOf(ReadOnlySpan<byte> template)
    {
        const byte SheetMacro = 0x28;
        var start = template.IndexOf([(byte)0x02, SheetMacro]);
        if (start < 0)
        {
            return null;
        }

        // Its first parameter is the name of the sheet: a run marker, the length plus one and the text.
        var macro = template[start..(Wrapping.SkipPayload(template, start) + 1)];
        var run = macro.IndexOf((byte)0xFF);
        return run < 0 || run + 1 >= macro.Length || macro[run + 1] == 0 || run + 1 + macro[run + 1] > macro.Length
            ? null
            : Encoding.UTF8.GetString(macro.Slice(run + 2, macro[run + 1] - 1)).ToLowerInvariant();
    }

    /// <summary>
    /// The original of a text joined from others by a template with no words of its own («‹condition›,
    /// ‹effect›.»), which is the same in both languages. Null unless every one of them has its original.
    /// </summary>
    internal static byte[]? Rejoin(ReadOnlySpan<byte> template, ReadOnlySpan<byte> spanish, Func<byte[], byte[]?> lookUp)
    {
        const byte StringMacro = 0x29;
        var literals = new List<byte[]>();
        var start = 0;
        for (var i = 0; i < template.Length; i++)
        {
            if (template[i] != 0x02)
            {
                continue;
            }

            var end = Wrapping.SkipPayload(template, i);
            // Between two texts there must be more than spaces: that is how a player's name is joined.
            if (end == i || template[i + 1] != StringMacro || (literals.Count > 0 && template[start..i].Trim((byte)' ').IsEmpty))
            {
                return null;
            }

            literals.Add(template[start..i].ToArray());
            start = end + 1;
            i = end;
        }

        literals.Add(template[start..].ToArray());
        if (literals.Count < 3 || !spanish.StartsWith(literals[0]))
        {
            return null;
        }

        var result = new List<byte>(literals[0]);
        var rest = spanish[literals[0].Length..];
        for (var i = 1; i < literals.Count; i++)
        {
            var literal = literals[i];
            var at = i < literals.Count - 1 ? rest.IndexOf(literal) : rest.EndsWith(literal) ? rest.Length - literal.Length : -1;
            if (at <= 0 || lookUp(rest[..at].ToArray()) is not { } found)
            {
                return null;
            }

            result.AddRange(found.AsSpan(0, found.Length - 1));
            result.AddRange(literal);
            rest = rest[(at + literal.Length)..];
        }

        return [.. result];
    }

    /// <summary>
    /// An original text composed from a Spanish one keeps in Spanish what parameters and platform macros
    /// gave («Keyboard: Espacio», «Mando: »). Pieces between line breaks, payloads and colons that the
    /// Spanish text has too are looked up on their own, whole, up to a parenthesis («Independiente
    /// (Mastery: 3)»), between commas («2nd Ward, La Niebla») or after an icon or a number. Null when nothing changes.
    /// </summary>
    internal static byte[]? Localize(ReadOnlySpan<byte> original, ReadOnlySpan<byte> spanish, Func<byte[], byte[]?> lookUp)
    {
        if (original.Length > 1024 || original.IndexOfAny((byte)0x0A, (byte)0x0D, (byte)':') < 0 && original.IndexOf(", "u8) < 0 && FirstLetter(original) == 0)
        {
            return null;
        }

        var inSpanish = new HashSet<string>();
        foreach (var (start, length) in Pieces(spanish))
        {
            inSpanish.Add(Encoding.UTF8.GetString(spanish.Slice(start, length)));
        }

        List<byte>? result = null;
        var last = 0;
        foreach (var (start, length) in Pieces(original))
        {
            var piece = original.Slice(start, length);
            if (start < last || !inSpanish.Contains(Encoding.UTF8.GetString(piece)) || lookUp(piece.ToArray()) is not { } found)
            {
                continue;
            }

            var other = found.AsSpan(0, found.Length > 0 && found[^1] == 0 ? found.Length - 1 : found.Length);
            if (other.SequenceEqual(piece))
            {
                continue;
            }

            result ??= new List<byte>(original.Length + 32);
            result.AddRange(original[last..start]);
            result.AddRange(other);
            last = start + length;
        }

        if (result is null)
        {
            return null;
        }

        result.AddRange(original[last..]);
        return [.. result];
    }

    /// <summary>
    /// Runs of text between payloads, line breaks and colons, without their outer spaces; letters only.
    /// One with a parenthesis is followed by the part before it, one with commas by each part, and one
    /// that starts with icons or numbers by the part after them.
    /// </summary>
    private static List<(int Start, int Length)> Pieces(ReadOnlySpan<byte> text)
    {
        var pieces = new List<(int Start, int Length)>();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            var payloadEnd = i < text.Length && text[i] == 0x02 ? Wrapping.SkipPayload(text, i) : i;
            if (i < text.Length && payloadEnd == i && text[i] is not (0x0A or 0x0D or (byte)':'))
            {
                continue;
            }

            var (from, to) = (start, i);
            while (from < to && text[from] == ' ')
            {
                from++;
            }

            while (to > from && text[to - 1] == ' ')
            {
                to--;
            }

            AddPiece(text, from, to);
            if (text[from..to].IndexOf(", "u8) >= 0)
            {
                for (var part = from; part < to;)
                {
                    var comma = text[part..to].IndexOf(", "u8);
                    var end = comma < 0 ? to : part + comma;
                    // The last one may close a question or a parenthesis: «Travel to 2nd Ward, La Niebla?».
                    AddPiece(text, part, part + text[part..end].TrimEnd("?)"u8).Length);
                    part = end + 2;
                }
            }

            i = payloadEnd;
            start = i + 1;
        }

        return pieces;

        void AddPiece(ReadOnlySpan<byte> text, int from, int to)
        {
            if (to - from <= 1 || text[from..to].IndexOfAnyInRange((byte)'A', (byte)'z') < 0)
            {
                return;
            }

            pieces.Add((from, to - from));
            if (text[from..to].IndexOf(" ("u8) is var head and > 1)
            {
                pieces.Add((from, text.Slice(from, head).TrimEnd((byte)' ').Length));
            }

            if (FirstLetter(text[from..to]) is var letter and > 0)
            {
                AddPiece(text, from + letter, to);
            }
        }
    }

    /// <summary>Where the first Latin letter starts; the length when there is none.</summary>
    private static int FirstLetter(ReadOnlySpan<byte> text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsAsciiLetter((char)text[i]) || text[i] is >= 0xC3 and <= 0xDF)
            {
                return i;
            }
        }

        return text.Length;
    }
}
