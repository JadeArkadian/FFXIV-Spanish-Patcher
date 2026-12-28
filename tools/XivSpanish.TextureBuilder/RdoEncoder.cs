using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace XivSpanish.TextureBuilder;

/// <summary>
/// BC7 that Zstandard can pack. A 4x4 block takes 16 bytes whatever it holds, so what a published
/// texture weighs depends on how much of it repeats what came before. For each block this compares
/// the plain encoding, a fit of its own, copies of earlier blocks and blocks that reuse half of an
/// earlier one, and keeps the lowest "error + bits it will take" (rate-distortion optimisation).
/// The result is ordinary BC7: readers need nothing new.
/// </summary>
/// <remarks>
/// Its own blocks are all mode 6: two RGBA endpoints in the low half, sixteen 4-bit indices in the
/// high half, so each half can repeat on its own.
/// </remarks>
public sealed class RdoEncoder
{
    /// <summary>Squared error worth one saved bit. At 3 no block looks worse than its plain encoding; more is smaller and worse.</summary>
    private const float ErrorPerBit = 3;

    // What a block takes once compressed, roughly: all new, half new, a copy, and a copy that
    // follows the one before it.
    private const float NewCost = ErrorPerBit * 128, HalfCost = ErrorPerBit * 88, CopyCost = ErrorPerBit * 24, RunCost = ErrorPerBit * 2;

    // How far back it looks. More is slower and saves little.
    private const int RecentBlocks = 4096, RecentPalettes = 128, RecentIndices = 48;

    /// <summary>
    /// Weight of the colour under transparent pixels. It shows at the edges when the game scales the
    /// interface, but far less than the picture itself.
    /// </summary>
    private const float HiddenWeight = 0.04f;

    private const ulong Mode6 = 0x40;

    // Floats in the view of a block: 16 pixels of 4 visible coordinates (see Visible), then 16 of plain RGB.
    // A palette holds the same for its 16 entries, one coordinate after another.
    private const int ViewSize = 128, Rgb = 64;

    private static readonly int[] Weights = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];
    private static readonly float ColourScale = MathF.Sqrt(2), AlphaScale = MathF.Sqrt(1.5f);

    private readonly PsdImage image;
    private readonly byte[] plain;
    private readonly ColorRgba32[] plainPixels;
    private readonly int blocksWide;

    // Everything written so far: both halves of each block, and how it looks.
    private readonly ulong[] written;
    private readonly float[] views;
    private readonly List<int> distinct = [];
    private readonly HashSet<UInt128> distinctBlocks = [];
    private readonly Dictionary<(UInt128, UInt128, UInt128, UInt128), int> firstWithSource = [];
    private readonly List<Palette> palettes = [];
    private readonly List<ulong> indexHalves = [];
    private int copiedFrom = -1;

    // The block being encoded: its RGBA pixels, how it should look, how the plain encoding looks,
    // and the weight of each pixel's hidden colour.
    private readonly byte[] source = new byte[64];
    private readonly float[] target = new float[ViewSize];
    private readonly float[] plainView = new float[ViewSize];
    private readonly float[] hiddenWeights = new float[16];

    private RdoEncoder(PsdImage image, byte[] plain)
    {
        (this.image, this.plain) = (image, plain);
        blocksWide = (image.Width + 3) / 4;
        plainPixels = new BcDecoder().DecodeRaw(plain, image.Width, image.Height, CompressionFormat.Bc7);
        written = new ulong[plain.Length / 8];
        views = new float[plain.Length / 16 * ViewSize];
    }

    /// <param name="plain">The same picture as an ordinary encoder writes it: a candidate for every block, and the quality to match.</param>
    public static byte[] Encode(PsdImage image, byte[] plain)
    {
        var encoder = new RdoEncoder(image, plain);
        for (var block = 0; block < plain.Length / 16; block++)
        {
            encoder.EncodeBlock(block);
        }

        return MemoryMarshal.AsBytes(encoder.written.AsSpan()).ToArray();
    }

    /// <summary>Two halves of a block, or a copy of the block <paramref name="From"/> when that is not negative.</summary>
    private readonly record struct Choice(ulong Low, ulong High, int From = -1);

    /// <summary>The sixteen colours between the two endpoints of a mode 6 block.</summary>
    private sealed class Palette
    {
        public Palette(ulong low, int parity)
        {
            (Low, Parity) = (low, parity);
            Span<int> first = stackalloc int[4], second = stackalloc int[4];
            UnpackEndpoints(low, parity, first, second);
            FillPalette(first, second, Colours);
        }

        public ulong Low { get; }

        public int Parity { get; }

        public float[] Colours { get; } = new float[ViewSize];
    }

    private ReadOnlySpan<float> ViewOf(int block) => views.AsSpan(block * ViewSize, ViewSize);

    private void EncodeBlock(int block)
    {
        var (anyVisible, anyHidden) = ReadBlock(block);
        if (!anyVisible && !anyHidden)
        {
            // Transparent and away from any edge: always the same block, and its view is already all zeros.
            written[block * 2] = Mode6;
            copiedFrom = -1;
            return;
        }

        var choice = Choose(block, anyHidden, anyHidden ? hiddenWeights : default);
        if (anyHidden && VisibleError(choice) > Distance(target, plainView, default, float.MaxValue) + NewCost)
        {
            // What shows at 100 % comes first: the hidden colour may not spoil it.
            choice = Choose(block, anyHidden, default);
        }

        Write(block, choice);
    }

    /// <summary>Loads one block into the fields that describe it. Past the edge of the picture, the last pixels repeat.</summary>
    private (bool AnyVisible, bool AnyHidden) ReadBlock(int block)
    {
        bool anyVisible = false, anyHidden = false;
        for (var p = 0; p < 16; p++)
        {
            var x = Math.Min((block % blocksWide * 4) + (p & 3), image.Width - 1);
            var y = Math.Min((block / blocksWide * 4) + (p >> 2), image.Height - 1);
            var pixel = image.Bgra.AsSpan(((y * image.Width) + x) * 4, 4);
            int alpha = pixel[3];
            anyVisible |= alpha != 0;
            (source[p * 4], source[(p * 4) + 1], source[(p * 4) + 2], source[(p * 4) + 3]) = (pixel[2], pixel[1], pixel[0], pixel[3]);
            Visible(pixel[2], pixel[1], pixel[0], alpha, target.AsSpan(p * 4));
            var decoded = plainPixels[(y * image.Width) + x];
            Visible(decoded.r, decoded.g, decoded.b, decoded.a, plainView.AsSpan(p * 4));

            var (nearAlpha, red, green, blue) = alpha < 255 ? Around(x, y) : default;
            if (alpha > 0 || nearAlpha == 0)
            {
                (red, green, blue) = (pixel[2], pixel[1], pixel[0]);
            }

            // A .psd keeps whatever colour was left under transparency, usually black: the colour
            // that belongs there is the one of the visible pixels next to it.
            (target[Rgb + (p * 4)], target[Rgb + (p * 4) + 1], target[Rgb + (p * 4) + 2]) = (red, green, blue);
            (plainView[Rgb + (p * 4)], plainView[Rgb + (p * 4) + 1], plainView[Rgb + (p * 4) + 2]) = (decoded.r, decoded.g, decoded.b);
            hiddenWeights[p] = nearAlpha > alpha ? HiddenWeight * ((nearAlpha * nearAlpha) - (alpha * alpha)) / 65025f : 0;
            anyHidden |= hiddenWeights[p] > 0;
        }

        return (anyVisible, anyHidden);
    }

    /// <summary>The highest alpha among a pixel and its neighbours, and their average colour by alpha.</summary>
    private (int Alpha, float Red, float Green, float Blue) Around(int x, int y)
    {
        int highest = 0, sum = 0, red = 0, green = 0, blue = 0;
        for (var ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, image.Height - 1); ny++)
        {
            for (var nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, image.Width - 1); nx++)
            {
                var pixel = image.Bgra.AsSpan(((ny * image.Width) + nx) * 4, 4);
                int alpha = pixel[3];
                highest = Math.Max(highest, alpha);
                sum += alpha;
                blue += alpha * pixel[0];
                green += alpha * pixel[1];
                red += alpha * pixel[2];
            }
        }

        return sum == 0 ? default : (highest, (float)red / sum, (float)green / sum, (float)blue / sum);
    }

    /// <summary>The cheapest way to write the block just read.</summary>
    /// <param name="hidden">Weights of the hidden colours, or empty to ignore them.</param>
    private Choice Choose(int block, bool anyHidden, ReadOnlySpan<float> hidden)
    {
        Choice best;
        float cost;
        var pixels = MemoryMarshal.Cast<byte, UInt128>(source);
        var key = (pixels[0], pixels[1], pixels[2], pixels[3]);

        // With hidden colours the same pixels may want another block: it depends on their neighbours.
        var seen = 0;
        var repeated = !anyHidden && !firstWithSource.TryAdd(key, block) && firstWithSource.TryGetValue(key, out seen);
        if (repeated)
        {
            (best, cost) = (new Choice(0, 0, seen), Distance(target, ViewOf(seen), hidden, float.MaxValue) + CopyCost);
        }
        else
        {
            best = new Choice(
                BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan(block * 16)), BinaryPrimitives.ReadUInt64LittleEndian(plain.AsSpan((block * 16) + 8)));
            cost = Distance(target, plainView, hidden, float.MaxValue) + NewCost;
            var error = Fit(best, hidden, out var fitted) + NewCost;
            if (error < cost)
            {
                (best, cost) = (fitted, error);
            }
        }

        if (copiedFrom >= 0 && copiedFrom + 1 < block)
        {
            TryCopy(copiedFrom + 1, RunCost, hidden, ref best, ref cost);
        }

        if (repeated)
        {
            return best;
        }

        for (var i = distinct.Count - 1; i >= Math.Max(0, distinct.Count - RecentBlocks); i--)
        {
            TryCopy(distinct[i], CopyCost, hidden, ref best, ref cost);
        }

        TryRecentPalettes(hidden, ref best, ref cost);
        TryRecentIndices(hidden, ref best, ref cost);
        return best;
    }

    private void TryCopy(int from, float bits, ReadOnlySpan<float> hidden, ref Choice best, ref float cost)
    {
        var error = Distance(target, ViewOf(from), hidden, cost - bits);
        if (error != float.MaxValue)
        {
            (best, cost) = (new Choice(0, 0, from), error + bits);
        }
    }

    private void TryRecentPalettes(ReadOnlySpan<float> hidden, ref Choice best, ref float cost)
    {
        Palette? chosen = null;
        for (var i = palettes.Count - 1; i >= 0; i--)
        {
            var error = PaletteError(palettes[i].Colours, hidden, cost - HalfCost);
            if (error != float.MaxValue)
            {
                (chosen, cost) = (palettes[i], error + HalfCost);
            }
        }

        if (chosen is not null)
        {
            Span<int> indices = stackalloc int[16];
            NearestIndices(chosen.Colours, hidden, indices, firstIsShort: true);
            best = new Choice(chosen.Low, PackIndices(indices, chosen.Parity));
        }
    }

    private void TryRecentIndices(ReadOnlySpan<float> hidden, ref Choice best, ref float cost)
    {
        Span<int> indices = stackalloc int[16], first = stackalloc int[4], second = stackalloc int[4];
        Span<float> from = stackalloc float[4], to = stackalloc float[4], palette = stackalloc float[ViewSize];
        for (var i = indexHalves.Count - 1; i >= 0 && cost > HalfCost; i--)
        {
            var high = indexHalves[i];
            UnpackIndices(high, indices);
            SolveEndpoints(hidden, indices, from, to);
            for (var parity = 0; parity < 2; parity++)
            {
                Quantize(from, parity, first);
                Quantize(to, (int)(high & 1), second);
                FillPalette(first, second, palette);
                var error = IndexedError(palette, hidden, indices, cost) + HalfCost;
                if (error < cost)
                {
                    (best, cost) = (new Choice(PackEndpoints(first, second), high), error);
                }
            }
        }
    }

    /// <summary>Error at 100 %, where hidden colours do not show. The plain block itself counts as none.</summary>
    private float VisibleError(Choice choice)
    {
        if (choice.From >= 0)
        {
            return Distance(target, ViewOf(choice.From), default, float.MaxValue);
        }

        if (!IsMode6(choice.Low))
        {
            return 0;
        }

        Span<int> indices = stackalloc int[16];
        UnpackIndices(choice.High, indices);
        return IndexedError(new Palette(choice.Low, (int)(choice.High & 1)).Colours, default, indices, float.MaxValue);
    }

    private void Write(int block, Choice choice)
    {
        copiedFrom = choice.From;
        var (low, high, from) = choice;
        var view = views.AsSpan(block * ViewSize, ViewSize);
        if (from >= 0)
        {
            (low, high) = (written[from * 2], written[(from * 2) + 1]);
            ViewOf(from).CopyTo(view);
        }
        else if (IsMode6(low))
        {
            var palette = RememberPalette(low, (int)(high & 1));
            Span<int> indices = stackalloc int[16];
            UnpackIndices(high, indices);
            for (var p = 0; p < 16; p++)
            {
                for (var c = 0; c < 4; c++)
                {
                    view[(p * 4) + c] = palette.Colours[(c * 16) + indices[p]];
                }

                for (var c = 0; c < 3; c++)
                {
                    view[Rgb + (p * 4) + c] = palette.Colours[Rgb + (c * 16) + indices[p]];
                }
            }

            indexHalves.Remove(high);
            indexHalves.Add(high);
            if (indexHalves.Count > RecentIndices)
            {
                indexHalves.RemoveAt(0);
            }
        }
        else
        {
            plainView.CopyTo(view);
        }

        (written[block * 2], written[(block * 2) + 1]) = (low, high);
        if (distinctBlocks.Add(new UInt128(high, low)))
        {
            distinct.Add(block);
        }
    }

    private Palette RememberPalette(ulong low, int parity)
    {
        var at = palettes.FindIndex(p => p.Low == low && p.Parity == parity);
        var palette = at >= 0 ? palettes[at] : new Palette(low, parity);
        if (at >= 0)
        {
            palettes.RemoveAt(at);
        }

        palettes.Add(palette);
        if (palettes.Count > RecentPalettes)
        {
            palettes.RemoveAt(0);
        }

        return palette;
    }

    /// <summary>The best mode 6 block it can find for the block on its own, from several first guesses.</summary>
    private float Fit(Choice plainBlock, ReadOnlySpan<float> hidden, out Choice fitted)
    {
        const int Guesses = 5, Rounds = 3;
        var best = float.MaxValue;
        Span<int> indices = stackalloc int[16], roundIndices = stackalloc int[16], bestIndices = stackalloc int[16];
        Span<int> first = stackalloc int[4], second = stackalloc int[4], bestFirst = stackalloc int[4], bestSecond = stackalloc int[4];
        Span<float> from = stackalloc float[4], to = stackalloc float[4], palette = stackalloc float[ViewSize];
        for (var guess = 0; guess < Guesses; guess++)
        {
            if (!GuessIndices(guess, plainBlock, hidden, indices))
            {
                continue;
            }

            for (var round = 0; round < Rounds; round++)
            {
                SolveEndpoints(hidden, indices, from, to);
                var roundBest = float.MaxValue;
                for (var parities = 0; parities < 4; parities++)
                {
                    Quantize(from, parities & 1, first);
                    Quantize(to, parities >> 1, second);
                    FillPalette(first, second, palette);
                    var error = NearestIndices(palette, hidden, indices, firstIsShort: false);
                    if (error < roundBest)
                    {
                        roundBest = error;
                        indices.CopyTo(roundIndices);
                    }

                    if (error < best)
                    {
                        best = error;
                        indices.CopyTo(bestIndices);
                        first.CopyTo(bestFirst);
                        second.CopyTo(bestSecond);
                    }
                }

                roundIndices.CopyTo(indices);
            }
        }

        if (bestIndices[0] >= 8)
        {
            // The first index has one bit less: the same block with its endpoints swapped.
            for (var p = 0; p < 16; p++)
            {
                bestIndices[p] = 15 - bestIndices[p];
            }

            var swapped = bestFirst;
            bestFirst = bestSecond;
            bestSecond = swapped;
        }

        fitted = new Choice(PackEndpoints(bestFirst, bestSecond), PackIndices(bestIndices, bestSecond[0] & 1));
        return best;
    }

    /// <summary>First indices to improve on: the plain block's, or the pixels in order along some axis. False when a guess does not apply.</summary>
    private bool GuessIndices(int guess, Choice plainBlock, ReadOnlySpan<float> hidden, Span<int> indices)
    {
        Span<float> along = stackalloc float[16];
        switch (guess)
        {
            case 0:
                if (!IsMode6(plainBlock.Low))
                {
                    return false;
                }

                UnpackIndices(plainBlock.High, indices);
                return true;
            case 1:
                for (var p = 0; p < 16; p++)
                {
                    along[p] = source[(p * 4) + 3];
                }

                break;
            case 2:
                for (var p = 0; p < 16; p++)
                {
                    along[p] = target[p * 4] + target[(p * 4) + 1] + target[(p * 4) + 2] + target[(p * 4) + 3];
                }

                break;
            case 3:
                AlongPrincipalAxis(along);
                break;
            default:
                if (hidden.IsEmpty)
                {
                    return false;
                }

                for (var p = 0; p < 16; p++)
                {
                    along[p] = target[Rgb + (p * 4)] + target[Rgb + (p * 4) + 1] + target[Rgb + (p * 4) + 2];
                }

                break;
        }

        float lowest = float.MaxValue, highest = float.MinValue;
        foreach (var value in along)
        {
            lowest = MathF.Min(lowest, value);
            highest = MathF.Max(highest, value);
        }

        for (var p = 0; p < 16; p++)
        {
            indices[p] = highest - lowest < 1e-3f ? 0 : (int)MathF.Round((along[p] - lowest) / (highest - lowest) * 15);
        }

        return true;
    }

    /// <summary>Position of each pixel along the direction the block varies most in, by power iteration.</summary>
    private void AlongPrincipalAxis(Span<float> along)
    {
        Span<float> mean = stackalloc float[4], next = stackalloc float[4];
        Span<float> axis = [1, .9f, .8f, .3f];
        mean.Clear();
        for (var i = 0; i < 64; i++)
        {
            mean[i & 3] += target[i] / 16;
        }

        for (var round = 0; round < 6; round++)
        {
            next.Clear();
            for (var p = 0; p < 16; p++)
            {
                float position = 0;
                for (var c = 0; c < 4; c++)
                {
                    position += (target[(p * 4) + c] - mean[c]) * axis[c];
                }

                for (var c = 0; c < 4; c++)
                {
                    next[c] += position * (target[(p * 4) + c] - mean[c]);
                }
            }

            var length = MathF.Sqrt((next[0] * next[0]) + (next[1] * next[1]) + (next[2] * next[2]) + (next[3] * next[3])) + 1e-9f;
            for (var c = 0; c < 4; c++)
            {
                axis[c] = next[c] / length;
            }
        }

        for (var p = 0; p < 16; p++)
        {
            along[p] = 0;
            for (var c = 0; c < 4; c++)
            {
                along[p] += target[(p * 4) + c] * axis[c];
            }
        }
    }

    /// <summary>Endpoints that suit fixed indices best: least squares, each channel on its own.</summary>
    private void SolveEndpoints(ReadOnlySpan<float> hidden, ReadOnlySpan<int> indices, Span<float> from, Span<float> to)
    {
        for (var c = 0; c < 4; c++)
        {
            float a = 0, b = 0, d = 0, p = 0, q = 0;
            for (var i = 0; i < 16; i++)
            {
                float t = Weights[indices[i]] / 64f, s = 1 - t, alpha = source[(i * 4) + 3] / 255f;
                var extra = hidden.IsEmpty ? 0 : hidden[i];
                var weight = c == 3 ? 1 : (alpha * alpha) + extra + 1e-4f;
                var wanted = c == 3 || extra == 0
                    ? source[(i * 4) + c]
                    : ((alpha * alpha * source[(i * 4) + c]) + (extra * target[Rgb + (i * 4) + c])) / ((alpha * alpha) + extra);
                a += weight * s * s;
                b += weight * s * t;
                d += weight * t * t;
                p += weight * s * wanted;
                q += weight * t * wanted;
            }

            var determinant = (a * d) - (b * b);
            if (determinant < (1e-6f * (a + d) * (a + d)) + 1e-12f)
            {
                from[c] = to[c] = (p + q) / (a + (2 * b) + d);
            }
            else
            {
                from[c] = Math.Clamp(((p * d) - (q * b)) / determinant, 0, 255);
                to[c] = Math.Clamp(((q * a) - (p * b)) / determinant, 0, 255);
            }
        }
    }

    /// <summary>
    /// A colour as the point whose plain distance to another is how different both look, over black
    /// and over white added together.
    /// </summary>
    private static void Visible(int red, int green, int blue, int alpha, Span<float> point)
    {
        float opacity = alpha / 255f, half = alpha / 2f;
        point[0] = ColourScale * ((red * opacity) - half);
        point[1] = ColourScale * ((green * opacity) - half);
        point[2] = ColourScale * ((blue * opacity) - half);
        point[3] = AlphaScale * alpha;
    }

    private static void FillPalette(ReadOnlySpan<int> first, ReadOnlySpan<int> second, Span<float> palette)
    {
        Span<int> colour = stackalloc int[4];
        Span<float> point = stackalloc float[4];
        for (var i = 0; i < 16; i++)
        {
            for (var c = 0; c < 4; c++)
            {
                colour[c] = (((64 - Weights[i]) * first[c]) + (Weights[i] * second[c]) + 32) >> 6;
            }

            Visible(colour[0], colour[1], colour[2], colour[3], point);
            for (var c = 0; c < 4; c++)
            {
                palette[(c * 16) + i] = point[c];
            }

            for (var c = 0; c < 3; c++)
            {
                palette[Rgb + (c * 16) + i] = colour[c];
            }
        }
    }

    /// <summary>Error between two views, or <see cref="float.MaxValue"/> as soon as it reaches the limit.</summary>
    private static float Distance(ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> hidden, float limit)
    {
        float sum = 0;
        for (var p = 0; p < hidden.Length; p++)
        {
            if (hidden[p] > 0)
            {
                var at = Rgb + (p * 4);
                float red = a[at] - b[at], green = a[at + 1] - b[at + 1], blue = a[at + 2] - b[at + 2];
                sum += hidden[p] * ((red * red) + (green * green) + (blue * blue));
                if (sum >= limit)
                {
                    return float.MaxValue;
                }
            }
        }

        for (var i = 0; i < 64; i += 16)
        {
            var left = Vector256.Create(a.Slice(i, 8)) - Vector256.Create(b.Slice(i, 8));
            var right = Vector256.Create(a.Slice(i + 8, 8)) - Vector256.Create(b.Slice(i + 8, 8));
            sum += Vector256.Sum((left * left) + (right * right));
            if (sum >= limit)
            {
                return float.MaxValue;
            }
        }

        return sum;
    }

    /// <summary>
    /// Error of the block with the best indices of a palette, or <see cref="float.MaxValue"/> as soon
    /// as it reaches the limit. The first pixel can only use the first eight colours.
    /// </summary>
    private float PaletteError(ReadOnlySpan<float> palette, ReadOnlySpan<float> hidden, float limit)
    {
        float sum = 0;
        for (var p = 0; p < 16; p++)
        {
            var weight = hidden.IsEmpty ? 0 : hidden[p];
            var errors = EightErrors(palette, p, 0, weight);
            if (p != 0)
            {
                errors = Vector256.Min(errors, EightErrors(palette, p, 8, weight));
            }

            var four = Vector128.Min(errors.GetLower(), errors.GetUpper());
            sum += MathF.Min(MathF.Min(four[0], four[1]), MathF.Min(four[2], four[3]));
            if (sum >= limit)
            {
                return float.MaxValue;
            }
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector256<float> EightErrors(ReadOnlySpan<float> palette, int pixel, int from, float hiddenWeight)
    {
        var x = Vector256.Create(target[pixel * 4]) - Vector256.Create(palette.Slice(from, 8));
        var y = Vector256.Create(target[(pixel * 4) + 1]) - Vector256.Create(palette.Slice(16 + from, 8));
        var z = Vector256.Create(target[(pixel * 4) + 2]) - Vector256.Create(palette.Slice(32 + from, 8));
        var w = Vector256.Create(target[(pixel * 4) + 3]) - Vector256.Create(palette.Slice(48 + from, 8));
        var errors = (x * x) + (y * y) + (z * z) + (w * w);
        if (hiddenWeight > 0)
        {
            var red = Vector256.Create(target[Rgb + (pixel * 4)]) - Vector256.Create(palette.Slice(Rgb + from, 8));
            var green = Vector256.Create(target[Rgb + (pixel * 4) + 1]) - Vector256.Create(palette.Slice(Rgb + 16 + from, 8));
            var blue = Vector256.Create(target[Rgb + (pixel * 4) + 2]) - Vector256.Create(palette.Slice(Rgb + 32 + from, 8));
            errors += hiddenWeight * ((red * red) + (green * green) + (blue * blue));
        }

        return errors;
    }

    /// <summary>The index of the closest colour for every pixel, and the error that leaves.</summary>
    private float NearestIndices(ReadOnlySpan<float> palette, ReadOnlySpan<float> hidden, Span<int> indices, bool firstIsShort)
    {
        float sum = 0;
        for (var p = 0; p < 16; p++)
        {
            var best = float.MaxValue;
            for (var i = 0; i < (p == 0 && firstIsShort ? 8 : 16); i++)
            {
                var error = PixelError(palette, hidden, p, i);
                if (error < best)
                {
                    (best, indices[p]) = (error, i);
                }
            }

            sum += best;
        }

        return sum;
    }

    /// <summary>Error of the block with these indices; past the limit the rest is not added.</summary>
    private float IndexedError(ReadOnlySpan<float> palette, ReadOnlySpan<float> hidden, ReadOnlySpan<int> indices, float limit)
    {
        float sum = 0;
        for (var p = 0; p < 16 && sum < limit; p++)
        {
            sum += PixelError(palette, hidden, p, indices[p]);
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float PixelError(ReadOnlySpan<float> palette, ReadOnlySpan<float> hidden, int pixel, int index)
    {
        float x = target[pixel * 4] - palette[index], y = target[(pixel * 4) + 1] - palette[16 + index];
        float z = target[(pixel * 4) + 2] - palette[32 + index], w = target[(pixel * 4) + 3] - palette[48 + index];
        var error = (x * x) + (y * y) + (z * z) + (w * w);
        if (!hidden.IsEmpty && hidden[pixel] > 0)
        {
            var red = target[Rgb + (pixel * 4)] - palette[Rgb + index];
            var green = target[Rgb + (pixel * 4) + 1] - palette[Rgb + 16 + index];
            var blue = target[Rgb + (pixel * 4) + 2] - palette[Rgb + 32 + index];
            error += hidden[pixel] * ((red * red) + (green * green) + (blue * blue));
        }

        return error;
    }

    // Mode 6, from the lowest bit: seven bits of mode; both ends of red, green, blue and alpha, seven
    // bits each; the lowest bit (parity) of the first end, shared by its channels. The high half is
    // the parity of the second end, a 3-bit index and fifteen 4-bit ones.
    private static bool IsMode6(ulong low) => (low & 0x7F) == Mode6;

    private static void Quantize(ReadOnlySpan<float> exact, int parity, Span<int> endpoint)
    {
        for (var c = 0; c < 4; c++)
        {
            endpoint[c] = (Math.Clamp((int)MathF.Round((exact[c] - parity) / 2), 0, 127) << 1) | parity;
        }
    }

    private static ulong PackEndpoints(ReadOnlySpan<int> first, ReadOnlySpan<int> second)
    {
        var low = Mode6 | ((ulong)(first[0] & 1) << 63);
        for (var c = 0; c < 4; c++)
        {
            low |= ((ulong)(first[c] >> 1) << (7 + (c * 14))) | ((ulong)(second[c] >> 1) << (14 + (c * 14)));
        }

        return low;
    }

    private static void UnpackEndpoints(ulong low, int parity, Span<int> first, Span<int> second)
    {
        for (var c = 0; c < 4; c++)
        {
            first[c] = (((int)(low >> (7 + (c * 14))) & 127) << 1) | (int)(low >> 63);
            second[c] = (((int)(low >> (14 + (c * 14))) & 127) << 1) | parity;
        }
    }

    private static ulong PackIndices(ReadOnlySpan<int> indices, int parity)
    {
        var high = (ulong)(uint)parity | ((ulong)(uint)indices[0] << 1);
        for (var p = 1; p < 16; p++)
        {
            high |= (ulong)(uint)indices[p] << (p * 4);
        }

        return high;
    }

    private static void UnpackIndices(ulong high, Span<int> indices)
    {
        indices[0] = (int)(high >> 1) & 7;
        for (var p = 1; p < 16; p++)
        {
            indices[p] = (int)(high >> (p * 4)) & 15;
        }
    }
}
