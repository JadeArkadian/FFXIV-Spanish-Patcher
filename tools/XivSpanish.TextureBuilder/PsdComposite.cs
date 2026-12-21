using System.Buffers.Binary;

namespace XivSpanish.TextureBuilder;

/// <summary>Straight-alpha BGRA pixels read from a .psd.</summary>
public sealed record PsdImage(int Width, int Height, byte[] Bgra)
{
    /// <summary>
    /// Half-size copy for the game's low-resolution twin of an <c>_hr1</c> texture: each pixel is the
    /// mean of a 2x2 block, weighted by alpha so transparent pixels do not darken the edges.
    /// </summary>
    public PsdImage Halve()
    {
        if (Width % 2 != 0 || Height % 2 != 0)
        {
            throw new InvalidDataException($"A {Width}x{Height} image cannot be halved exactly.");
        }

        int w = Width / 2, h = Height / 2;
        var half = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                int alpha = 0, b = 0, g = 0, r = 0;
                for (var k = 0; k < 4; k++)
                {
                    var i = ((((y * 2) + (k >> 1)) * Width) + (x * 2) + (k & 1)) * 4;
                    int a = Bgra[i + 3];
                    alpha += a;
                    b += Bgra[i] * a;
                    g += Bgra[i + 1] * a;
                    r += Bgra[i + 2] * a;
                }

                if (alpha == 0)
                {
                    continue;
                }

                var o = ((y * w) + x) * 4;
                half[o] = (byte)((b + (alpha / 2)) / alpha);
                half[o + 1] = (byte)((g + (alpha / 2)) / alpha);
                half[o + 2] = (byte)((r + (alpha / 2)) / alpha);
                half[o + 3] = (byte)((alpha + 2) / 4);
            }
        }

        return new PsdImage(w, h, half);
    }

    /// <summary>
    /// Copy centred on a transparent canvas of the given size. The game rounds some low-resolution
    /// twins up to whole 4x4 blocks (1200x180 gives 600x92, not 600x90), so the halved picture falls
    /// a few pixels short. Any other difference returns this image unchanged for Build to report.
    /// </summary>
    public PsdImage PadTo(int width, int height)
    {
        int extraX = width - Width, extraY = height - Height;
        if ((extraX | extraY) == 0 || extraX is < 0 or > 3 || extraY is < 0 or > 3)
        {
            return this;
        }

        var padded = new byte[width * height * 4];
        for (var y = 0; y < Height; y++)
        {
            Bgra.AsSpan(y * Width * 4, Width * 4).CopyTo(padded.AsSpan(((((extraY / 2) + y) * width) + (extraX / 2)) * 4));
        }

        return new PsdImage(width, height, padded);
    }
}

/// <summary>
/// Reads the flattened composite a .psd carries after its layers (present when the file is saved
/// with "Maximize Compatibility"; Photocraft always writes it). No layer is parsed, so fonts and
/// layer styles are whatever the editor rendered.
/// </summary>
public static class PsdComposite
{
    public static PsdImage Read(byte[] psd)
    {
        if (psd.Length < 26 || !psd.AsSpan(0, 4).SequenceEqual("8BPS"u8))
        {
            throw new InvalidDataException("Not a .psd file.");
        }

        var version = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(4));
        int channels = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(12));
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(14));
        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(18));
        var depth = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(22));
        var mode = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(24));
        if (version != 1 || depth != 8 || mode != 3 || channels is < 3 or > 56)
        {
            throw new InvalidDataException(
                $"Unsupported .psd (version {version}, {depth}-bit, colour mode {mode}): only 8-bit RGB is read.");
        }

        if (channels < 4)
        {
            throw new InvalidDataException("The .psd composite has no transparency: the texture needs an alpha channel.");
        }

        // Colour mode data, image resources, layer and mask info: each is a length-prefixed block.
        var offset = 26;
        for (var block = 0; block < 3; block++)
        {
            offset += 4 + checked((int)BinaryPrimitives.ReadUInt32BigEndian(psd.AsSpan(offset)));
        }

        if (offset + 2 > psd.Length)
        {
            throw new InvalidDataException("The .psd has no composite image. Save it with \"Maximize Compatibility\".");
        }

        var compression = BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(offset));
        offset += 2;
        var pixels = width * height;
        var planes = new byte[4][];
        switch (compression)
        {
            case 0:
                for (var c = 0; c < 4; c++)
                {
                    planes[c] = psd.AsSpan(offset + (c * pixels), pixels).ToArray();
                }

                break;
            case 1:
                // PackBits; one big-endian length per row per channel comes first, for every channel.
                var lengths = offset;
                offset += 2 * channels * height;
                for (var c = 0; c < 4; c++)
                {
                    planes[c] = new byte[pixels];
                    var written = 0;
                    for (var row = 0; row < height; row++)
                    {
                        var end = offset + BinaryPrimitives.ReadUInt16BigEndian(psd.AsSpan(lengths + (2 * ((c * height) + row))));
                        while (offset < end)
                        {
                            int n = psd[offset++];
                            if (n < 128)
                            {
                                psd.AsSpan(offset, n + 1).CopyTo(planes[c].AsSpan(written));
                                offset += n + 1;
                                written += n + 1;
                            }
                            else if (n > 128)
                            {
                                planes[c].AsSpan(written, 257 - n).Fill(psd[offset++]);
                                written += 257 - n;
                            }
                        }
                    }

                    if (written != pixels)
                    {
                        throw new InvalidDataException("The .psd composite is truncated.");
                    }
                }

                break;
            default:
                throw new InvalidDataException($"Unsupported .psd composite compression {compression}.");
        }

        // The composite stores colour blended over white with the alpha kept apart (Photoshop and
        // Photocraft both do). Undo the blend: c = 255 * (c' - 255 + a) / a.
        var bgra = new byte[pixels * 4];
        for (var i = 0; i < pixels; i++)
        {
            int a = planes[3][i];
            if (a == 0)
            {
                continue;
            }

            bgra[(i * 4) + 0] = Unmatte(planes[2][i], a);
            bgra[(i * 4) + 1] = Unmatte(planes[1][i], a);
            bgra[(i * 4) + 2] = Unmatte(planes[0][i], a);
            bgra[(i * 4) + 3] = (byte)a;
        }

        return new PsdImage(width, height, bgra);
    }

    private static byte Unmatte(int blended, int alpha) =>
        (byte)Math.Clamp((int)Math.Round(255.0 * (blended - 255 + alpha) / alpha), 0, 255);
}
