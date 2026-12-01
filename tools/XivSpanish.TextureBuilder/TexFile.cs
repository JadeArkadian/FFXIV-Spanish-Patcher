using System.Buffers.Binary;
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

        var encoder = new BcEncoder();
        encoder.OutputOptions.Format = CompressionFormat.Bc7;
        encoder.OutputOptions.Quality = CompressionQuality.Balanced;
        encoder.OutputOptions.GenerateMipMaps = false;
        var payload = encoder.EncodeToRawBytes(image.Bgra, width, height, PixelFormat.Bgra32)[0];

        var tex = new byte[HeaderSize + payload.Length];
        vanilla[..HeaderSize].CopyTo(tex);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(4), Bc7Format);
        payload.CopyTo(tex, HeaderSize);
        return tex;
    }

    /// <summary>Zstandard level 19: slow to write, as fast as any level to read back.</summary>
    public static byte[] Compress(byte[] tex)
    {
        using var compressor = new Compressor(19);
        return compressor.Wrap(tex).ToArray();
    }
}
