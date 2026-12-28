using System.Buffers.Binary;
using System.Text;
using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// The layout of <c>translations.dat</c> before compression: a magic, the row count, one
/// <see cref="SourceFingerprint"/> per row, then one JSON line per row in the same order. The
/// fingerprints sit apart from the text because they are random bytes: mixed into the lines they
/// would cost the compressor more than they weigh.
/// </summary>
public static class TranslationBlob
{
    // Far above any corpus (the game holds about 1.5 million strings): it only stops a damaged
    // header from reserving gigabytes before the read fails.
    private const int MaxRows = 16_000_000;

    private static ReadOnlySpan<byte> Magic => "XSB2"u8;

    public static void Write(Stream output, IReadOnlyList<TranslationEntry> entries)
    {
        Span<byte> buffer = stackalloc byte[SourceFingerprint.Size];
        output.Write(Magic);
        BinaryPrimitives.WriteInt32LittleEndian(buffer, entries.Count);
        output.Write(buffer[..sizeof(int)]);
        foreach (var entry in entries)
        {
            SourceFingerprint.Write(entry.Fingerprint, buffer);
            output.Write(buffer);
        }

        foreach (var entry in entries)
        {
            output.Write(Encoding.UTF8.GetBytes(JsonlSerialization.Serialize(entry)));
            output.WriteByte((byte)'\n');
        }
    }

    /// <summary>
    /// Reads the header and returns the fingerprints, leaving <paramref name="input"/> at the first
    /// JSON line. Throws <see cref="InvalidDataException"/> for anything that is not this format.
    /// </summary>
    public static ulong[] ReadFingerprints(Stream input)
    {
        Span<byte> header = stackalloc byte[Magic.Length + sizeof(int)];
        input.ReadExactly(header);
        var count = BinaryPrimitives.ReadInt32LittleEndian(header[Magic.Length..]);
        if (!header[..Magic.Length].SequenceEqual(Magic) || count < 0 || count > MaxRows)
        {
            throw new InvalidDataException("The translation blob is not in the expected format.");
        }

        var raw = new byte[count * SourceFingerprint.Size];
        input.ReadExactly(raw);
        var fingerprints = new ulong[count];
        for (var index = 0; index < count; index++)
        {
            fingerprints[index] = SourceFingerprint.Read(raw.AsSpan(index * SourceFingerprint.Size));
        }

        return fingerprints;
    }
}
