using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace XivSpanish.Translation;

/// <summary>
/// The 48-bit fingerprint that stands in for a row's English source text. The blob ships it instead
/// of the text: at patch time the game's own column is fingerprinted and compared, so a translation
/// is only written over the exact text it was made for. It is the first six bytes of the SHA-256
/// of the UTF-8 source; forty-eight bits keep a false match across the whole broadcast catalog
/// (hundreds of millions of comparisons per build) around one in a million builds.
/// </summary>
public static class SourceFingerprint
{
    /// <summary>Bytes a fingerprint takes in the blob.</summary>
    public const int Size = 6;

    /// <summary>The fingerprint of an empty source: a write into a column the game leaves blank.</summary>
    public static ulong Empty { get; } = Of(ReadOnlySpan<byte>.Empty);

    public static ulong Of(string source)
    {
        byte[]? rented = null;
        var max = Encoding.UTF8.GetMaxByteCount(source.Length);
        Span<byte> buffer = max <= 512 ? stackalloc byte[512] : (rented = ArrayPool<byte>.Shared.Rent(max));
        try
        {
            return Of(buffer[..Encoding.UTF8.GetBytes(source, buffer)]);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static ulong Of(ReadOnlySpan<byte> utf8Source)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(utf8Source, digest);
        return Read(digest);
    }

    /// <summary>Reads a fingerprint from its <see cref="Size"/> blob bytes.</summary>
    public static ulong Read(ReadOnlySpan<byte> bytes)
        => ((ulong)BinaryPrimitives.ReadUInt16BigEndian(bytes) << 32) | BinaryPrimitives.ReadUInt32BigEndian(bytes[2..]);

    /// <summary>Writes a fingerprint as its <see cref="Size"/> blob bytes.</summary>
    public static void Write(ulong fingerprint, Span<byte> bytes)
    {
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)(fingerprint >> 32));
        BinaryPrimitives.WriteUInt32BigEndian(bytes[2..], (uint)fingerprint);
    }
}
