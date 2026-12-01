using System.Buffers.Binary;

namespace XivSpanish.TextureBuilder;

/// <summary>Straight-alpha BGRA pixels read from a .psd.</summary>
public sealed record PsdImage(int Width, int Height, byte[] Bgra);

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
