using System.Buffers.Binary;
using System.Runtime.InteropServices;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using ZstdSharp;

namespace XivSpanish.TextureBuilder;

/// <summary>Builds the game texture that replaces a vanilla one, from straight-alpha pixels.</summary>
public static class TexFile
{
    public const int HeaderSize = 80;
    public const uint Bc7Format = 0x6432;

    /// <summary><c>ui/icon/124000/en/124308_hr1.tex</c> -> <c>ui/icon/124000/en/124308.tex</c>; null when not an _hr1 path.</summary>
    public static string? LowResTwin(string gameFile) =>
        gameFile.EndsWith("_hr1.tex", StringComparison.Ordinal) ? gameFile[..^"_hr1.tex".Length] + ".tex" : null;

    /// <summary>Width, height and mip count of a game .tex, read from its header.</summary>
    public static (int Width, int Height, int Mips) ReadShape(ReadOnlySpan<byte> tex) =>
        (BinaryPrimitives.ReadUInt16LittleEndian(tex[8..]),
         BinaryPrimitives.ReadUInt16LittleEndian(tex[10..]),
         BinaryPrimitives.ReadUInt16LittleEndian(tex[14..]));

    /// <summary>
    /// Encodes <paramref name="image"/> as BC7 under the vanilla texture's own header, so every field
    /// but the pixel format stays what the game expects for that path.
    /// </summary>
    public static byte[] Build(PsdImage image, ReadOnlySpan<byte> vanilla, string name)
    {
        var (width, height, mips) = ReadShape(vanilla);
        if (mips != 1)
        {
            throw new InvalidDataException($"{name}: the game texture has {mips} mip levels; only single-level textures are supported.");
        }

        if (image.Width != width || image.Height != height)
        {
            throw new InvalidDataException(
                $"{name}: the source is {image.Width}x{image.Height} but the game texture is {width}x{height}.");
        }

        var payload = width % 4 == 0 && height % 4 == 0 ? EncodeUniqueBlocks(image.Bgra, width, height) : Encode(image.Bgra, width, height);

        var tex = new byte[HeaderSize + payload.Length];
        vanilla[..HeaderSize].CopyTo(tex);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(4), Bc7Format);
        payload.CopyTo(tex, HeaderSize);
        return tex;
    }

    /// <summary>Plain BC7 of the whole picture.</summary>
    public static byte[] Encode(byte[] bgra, int width, int height)
    {
        var encoder = new BcEncoder();
        encoder.OutputOptions.Format = CompressionFormat.Bc7;
        encoder.OutputOptions.Quality = CompressionQuality.Balanced;
        encoder.OutputOptions.GenerateMipMaps = false;
        return encoder.EncodeToRawBytes(bgra, width, height, PixelFormat.Bgra32)[0];
    }

    /// <summary>
    /// Same bytes as <see cref="Encode"/>, faster: BC7 encodes each 4x4 block on its own, so every
    /// distinct block is encoded once (laid out in a compact picture) and copied to its repeats.
    /// Banners are mostly empty or repeated background, about one block in six is unique.
    /// </summary>
    public static byte[] EncodeUniqueBlocks(byte[] bgra, int width, int height)
    {
        const int BlockBytes = 4 * 4 * 4;
        int blocksWide = width / 4, blockCount = blocksWide * (height / 4);
        var firstSeen = new Dictionary<(UInt128, UInt128, UInt128, UInt128), int>();
        var unique = new List<int>();
        var slotOf = new int[blockCount];
        Span<byte> block = stackalloc byte[BlockBytes];
        for (var b = 0; b < blockCount; b++)
        {
            CopyBlock(bgra, width, b % blocksWide, b / blocksWide, block, 16);
            var words = MemoryMarshal.Cast<byte, UInt128>(block);
            if (!firstSeen.TryGetValue((words[0], words[1], words[2], words[3]), out var slot))
            {
                firstSeen[(words[0], words[1], words[2], words[3])] = slot = unique.Count;
                unique.Add(b);
            }

            slotOf[b] = slot;
        }

        // The compact picture is a grid of whole blocks; the last row is padded with the last block.
        var columns = Math.Min(unique.Count, 256);
        var rows = (unique.Count + columns - 1) / columns;
        var compact = new byte[columns * rows * BlockBytes];
        for (var i = 0; i < columns * rows; i++)
        {
            var b = unique[Math.Min(i, unique.Count - 1)];
            var target = compact.AsSpan(((i / columns * 4 * columns * 4) + (i % columns * 4)) * 4);
            CopyBlock(bgra, width, b % blocksWide, b / blocksWide, target, columns * 4 * 4);
        }

        var encoded = Encode(compact, columns * 4, rows * 4);
        var payload = new byte[blockCount * 16];
        for (var b = 0; b < blockCount; b++)
        {
            encoded.AsSpan(slotOf[b] * 16, 16).CopyTo(payload.AsSpan(b * 16));
        }

        return payload;
    }

    /// <summary>Copies the 4 rows of block (x, y) into <paramref name="target"/>, one row every <paramref name="targetStride"/> bytes.</summary>
    private static void CopyBlock(byte[] bgra, int width, int x, int y, Span<byte> target, int targetStride)
    {
        for (var row = 0; row < 4; row++)
        {
            bgra.AsSpan((((y * 4) + row) * width + (x * 4)) * 4, 16).CopyTo(target[(row * targetStride)..]);
        }
    }

    /// <summary>Zstandard without a dictionary.</summary>
    public static byte[] Compress(byte[] tex) => FFXIVSpanishPatcher.Pipeline.TextureCodec.Compress(tex, null);
}
