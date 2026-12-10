using System.Text;

namespace XivSpanish.GameData;

/// <summary>
/// Represents a segment in a SeString: either a literal text or an opaque binary payload.
/// </summary>
public abstract record SeStringSegment
{
    /// <summary>A segment containing literal UTF-8 text (no control bytes).</summary>
    public sealed record Literal(string Text) : SeStringSegment;

    /// <summary>A segment containing opaque binary payload (0x02 ... 0x03).</summary>
    public sealed record Payload(byte[] Bytes) : SeStringSegment;
}

/// <summary>
/// Parses and serializes FFXIV SeString format: sequences of literal text and binary payloads.
/// 
/// SeString structure:
/// - Literal segments: UTF-8 text (0x00-0x7F, multi-byte UTF-8).
/// - Payload segments: 0x02 (START_BYTE) ... 0x03 (END_BYTE) with arbitrary bytes in between.
/// - Terminator: 0x00 (NUL).
/// 
/// Invariant: Payload bytes are opaque and never modified. Only Literal segments are translated.
/// </summary>
public static class SeStringParser
{
    private const byte StartByte = 0x02;
    private const byte EndByte = 0x03;
    private const byte NulTerminator = 0x00;
    private const byte StringRunByte = 0xFF;

    /// <summary>
    /// Parses a NUL-terminated byte sequence into a list of SeString segments.
    /// 
    /// Strategy:
    /// 1. When we see 0x02 (START_BYTE), read until 0x03 (END_BYTE) as a Payload.
    /// 2. Otherwise, collect consecutive bytes that form valid UTF-8 as a Literal.
    /// 3. Any byte that breaks UTF-8 validity is treated as a separate Payload.
    /// </summary>
    /// <param name="bytes">Raw bytes (may contain payloads with non-UTF8 bytes).</param>
    /// <returns>List of Literal and Payload segments.</returns>
    public static List<SeStringSegment> Parse(byte[] bytes) => ParseCore(bytes, opaqueRuns: true);

    /// <summary>
    /// Legacy flat parse used ONLY by run-aware corpus migration: it does NOT treat a 0xFF run as a
    /// single opaque payload, so it reproduces the original tokenization the corpus sources were
    /// generated with (run prefix bytes flow through as literal/raw bytes). Do not use for patching.
    /// </summary>
    public static List<SeStringSegment> ParseLegacy(byte[] bytes) => ParseCore(bytes, opaqueRuns: false);

    private static List<SeStringSegment> ParseCore(byte[] bytes, bool opaqueRuns)
    {
        var segments = new List<SeStringSegment>();
        var i = 0;

        while (i < bytes.Length)
        {
            if (bytes[i] == StartByte)
            {
                // Read payload: 0x02 ... 0x03
                var payloadStart = i;
                i++;

                // Scan for EndByte; payloads can contain arbitrary bytes.
                while (i < bytes.Length && bytes[i] != EndByte)
                {
                    i++;
                }

                if (i < bytes.Length)
                {
                    i++; // Include the EndByte
                }

                var payloadBytes = bytes[payloadStart..i];
                segments.Add(new SeStringSegment.Payload(payloadBytes));
            }
            else if (opaqueRuns && bytes[i] == StringRunByte)
            {
                // Length-prefixed string run: 0xFF <int-length> <length bytes>. The run body carries
                // nested case strings (plural/Switch tables: "one".."ten", "player"/"players", role
                // names) whose lengths live in the prefix. Translating any literal inside a run would
                // change its byte length WITHOUT updating the prefix, desyncing the client SeString
                // reader and crashing the panel that renders it (observed: Duty Finder). The whole
                // run is therefore captured as ONE opaque Payload and never modified, so run-bearing
                // rows fall back to the vanilla (English) text instead of a corrupt translation.
                var runStart = i;
                if (TryReadRunLength(bytes, i + 1, out var runLength, out var bodyStart)
                    && (long)bodyStart + runLength <= bytes.Length)
                {
                    i = bodyStart + runLength;
                }
                else
                {
                    i = runStart + 1;
                }

                segments.Add(new SeStringSegment.Payload(bytes[runStart..i]));
            }
            else if (bytes[i] == NulTerminator)
            {
                // End of string
                break;
            }
            else
            {
                // Try to read valid UTF-8 bytes
                // Every accepted sequence advances i past exactly its own bytes, so the literal is
                // the contiguous range [literalStart, i).
                var literalStart = i;

                while (i < bytes.Length && bytes[i] != StartByte && bytes[i] != NulTerminator)
                {
                    var b = bytes[i];

                    // Check if this is a valid UTF-8 start byte or continuation
                    if (b <= 0x7F)
                    {
                        // ASCII: valid
                        i++;
                    }
                    else if ((b & 0xC0) == 0x80)
                    {
                        // Continuation byte (0x80-0xBF): invalid as start, break
                        break;
                    }
                    else if ((b & 0xE0) == 0xC0)
                    {
                        // 2-byte sequence (0xC0-0xDF)
                        if (i + 1 < bytes.Length && (bytes[i + 1] & 0xC0) == 0x80)
                        {
                            i += 2;
                        }
                        else
                        {
                            // Invalid continuation: break
                            break;
                        }
                    }
                    else if ((b & 0xF0) == 0xE0)
                    {
                        // 3-byte sequence (0xE0-0xEF)
                        if (i + 2 < bytes.Length
                            && (bytes[i + 1] & 0xC0) == 0x80
                            && (bytes[i + 2] & 0xC0) == 0x80)
                        {
                            i += 3;
                        }
                        else
                        {
                            // Invalid continuation: break
                            break;
                        }
                    }
                    else if ((b & 0xF8) == 0xF0)
                    {
                        // 4-byte sequence (0xF0-0xF7)
                        if (i + 3 < bytes.Length
                            && (bytes[i + 1] & 0xC0) == 0x80
                            && (bytes[i + 2] & 0xC0) == 0x80
                            && (bytes[i + 3] & 0xC0) == 0x80)
                        {
                            i += 4;
                        }
                        else
                        {
                            // Invalid continuation: break
                            break;
                        }
                    }
                    else
                    {
                        // Invalid UTF-8 byte (0xF8-0xFF): break
                        break;
                    }
                }

                // If we collected any literal bytes, add them as a Literal segment
                if (i > literalStart)
                {
                    var text = Encoding.UTF8.GetString(bytes, literalStart, i - literalStart);
                    segments.Add(new SeStringSegment.Literal(text));
                }

                // If we stopped at a non-UTF8 byte (not 0x02 or 0x00), treat it as opaque. In opaque-
                // run mode 0xFF is handled by the run branch above so it is excluded here; in legacy
                // mode 0xFF flows through as a single opaque byte (original tokenization).
                if (i < bytes.Length && bytes[i] != StartByte && bytes[i] != NulTerminator
                    && (!opaqueRuns || bytes[i] != StringRunByte))
                {
                    // Single non-UTF8 byte: treat as opaque payload
                    segments.Add(new SeStringSegment.Payload([bytes[i]]));
                    i++;
                }
            }
        }

        return segments;
    }

    /// <summary>
    /// Decodes the SeString integer that prefixes a 0xFF string run, giving the run body length in
    /// bytes and the index where the body starts. Encoding (matches the client/Lumina):
    /// <list type="bullet">
    ///   <item>A type byte <c>0x01..0xCF</c> is an inline value: length = <c>byte - 1</c>.</item>
    ///   <item><c>0xD0..0xEF</c> are expression types, not inline integer values.</item>
    ///   <item><c>0xF0..0xFE</c> is a marker whose low nibble (of <c>marker + 1</c>) is a bitmask of
    ///   which of up to four big-endian value bytes follow (bit3→byte&lt;&lt;24 … bit0→byte).</item>
    /// </list>
    /// Returns false on a truncated/!invalid prefix so the caller can fail safe.
    /// </summary>
    internal static bool TryReadRunLength(byte[] bytes, int index, out int length, out int bodyStart)
    {
        length = 0;
        bodyStart = index;
        if (index >= bytes.Length)
        {
            return false;
        }

        var marker = bytes[index];
        if (marker is >= 0x01 and <= 0xCF)
        {
            length = marker - 1;
            bodyStart = index + 1;
            return true;
        }

        if (marker is >= 0xF0 and <= 0xFE)
        {
            var mask = marker + 1;
            var j = index + 1;
            var value = 0;
            if ((mask & 0b1000) != 0)
            {
                if (j >= bytes.Length) { return false; }
                value |= bytes[j++] << 24;
            }

            if ((mask & 0b0100) != 0)
            {
                if (j >= bytes.Length) { return false; }
                value |= bytes[j++] << 16;
            }

            if ((mask & 0b0010) != 0)
            {
                if (j >= bytes.Length) { return false; }
                value |= bytes[j++] << 8;
            }

            if ((mask & 0b0001) != 0)
            {
                if (j >= bytes.Length) { return false; }
                value |= bytes[j++];
            }

            // A top value byte of 0x80 or more makes the length negative: a damaged string.
            if (value < 0) { return false; }
            length = value;
            bodyStart = j;
            return true;
        }

        return false;
    }
}
