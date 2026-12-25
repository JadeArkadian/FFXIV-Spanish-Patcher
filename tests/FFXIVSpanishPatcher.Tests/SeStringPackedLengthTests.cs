using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class SeStringPackedLengthTests
{
    [Fact]
    public void Parser_InlineLengthBoundaryEndsAtTypeByteCf()
    {
        var inline = new byte[] { 0xFF, 0xCF }
            .Concat(Enumerable.Repeat((byte)'a', 206))
            .Append((byte)0)
            .ToArray();
        var run = Assert.IsType<SeNode.Run>(Assert.Single(SeStringTree.Parse(inline)));
        Assert.Equal(new string('a', 206), Assert.IsType<SeNode.Literal>(Assert.Single(run.Children)).Text);

        foreach (var expressionType in new byte[] { 0xD0, 0xD7, 0xDF, 0xEF })
        {
            var nodes = SeStringTree.Parse([0xFF, expressionType, (byte)'x', 0]);
            Assert.Equal(0xFF, Assert.IsType<SeNode.RawByte>(nodes[0]).Value);
        }
    }

    // Object 2015394 is packed as F6 1E C0 A2. C0 A2 has the shape of a UTF-8 character and is none:
    // read as text, the number came back as other bytes.
    [Theory]
    [InlineData(new byte[] { 0xF6, 0x1E, 0xC0, 0xA2 })]
    [InlineData(new byte[] { 0xF6, 0xE0, 0x80, 0x80 })]
    [InlineData(new byte[] { 0xF6, 0xED, 0xA0, 0x80 })]
    [InlineData(new byte[] { 0xFE, 0xF4, 0x90, 0x80, 0x80 })]
    public void Parser_BytesThatOnlyLookLikeUtf8AreKept(byte[] number)
    {
        byte[] text = [(byte)'a', 0x02, 0x20, (byte)(number.Length + 1), .. number, 0x03, (byte)'b', 0x00];

        Assert.Equal(text, SeStringTree.Serialize(SeStringTree.Parse(text)));
    }

    // A top length byte of 0x80 or more reads as a negative length; it must not index the array.
    [Fact]
    public void Parsers_ALengthThatReadsNegativeIsNotALength()
    {
        byte[] macro = [0x02, 0x10, 0xF7, 0x80, 0x00];
        byte[] run = [0xFF, 0xF7, 0x80, 0x00];

        Assert.Equal(macro[..^1], SeStringTree.Serialize(SeStringTree.Parse(macro))[..^1]);
        Assert.Equal(run[..^1], SeStringTree.Serialize(SeStringTree.Parse(run))[..^1]);
    }

    [Fact]
    public void Serializer_Length207UsesExtendedPackedInteger()
    {
        var inline = SeStringTree.Serialize(
            [new SeNode.Run([new SeNode.Literal(new string('a', 206))], MarkerByte: 0x10)]);
        var extended = SeStringTree.Serialize(
            [new SeNode.Run([new SeNode.Literal(new string('a', 207))], MarkerByte: 0x10)]);

        Assert.Equal([0xFF, 0xCF], inline[..2]);
        Assert.Equal([0xFF, 0xF0, 0xCF], extended[..3]);
        Assert.Equal(inline, SeStringTree.Serialize(SeStringTree.Parse(inline)));
        Assert.Equal(extended, SeStringTree.Serialize(SeStringTree.Parse(extended)));
    }

    [Fact]
    public void Patcher_NestedRunCrossingBoundaryUsesExtendedPrefixes()
    {
        var vanillaWithTerminator = SeStringTree.Serialize(
        [
            new SeNode.Macro(
                Code: 0x08,
                Children:
                [
                    new SeNode.Run([new SeNode.Literal(new string('a', 184))], MarkerByte: 0xB9),
                    new SeNode.Literal("xxxxxx"),
                ],
                LengthMarker: 0xC1),
        ]);
        var vanilla = vanillaWithTerminator[..^1];
        var source = SeStringTreeTokenizer.TokenizeRawText(vanilla);
        var target = source.Replace(new string('a', 184), new string('b', 214), StringComparison.Ordinal);
        var exd = SyntheticExd.BuildExdRaw([(12514u, [vanilla])], fixedSize: 4);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [12514u] = [new StringReplacement(source, target, "Text")],
        };

        var result = ExdPatcher.Patch(
            exd,
            fixedDataSize: 4,
            stringColumnOffsets: [0],
            replacements,
            stringColumnFieldNames: ["Text"]);

        Assert.Equal(1, result.Applied);
        Assert.Empty(result.Missed);

        var patched = ExdRowReader.ReadRawStrings(result.Bytes, 4, [0])
            .Single(row => row.RowId == 12514u)
            .Raw;
        Assert.Equal(target, SeStringTreeTokenizer.TokenizeRawText(patched));
        Assert.True(ContainsSequence(patched, [0x02, 0x08, 0xF0, 0xDF]));
        Assert.True(ContainsSequence(patched, [0xFF, 0xF0, 0xD6]));
        Assert.False(ContainsSequence(patched, [0x02, 0x08, 0xDF]));
        Assert.False(ContainsSequence(patched, [0xFF, 0xD7]));
    }

    // A zero byte in a length prefix is a NUL inside the string: the client stops reading there.
    // The game's own data spells 256 as F1 01, one value byte per non-zero byte of the length.
    [Theory]
    [InlineData(256, new byte[] { 0xF1, 0x01 })]
    [InlineData(257, new byte[] { 0xF2, 0x01, 0x01 })]
    [InlineData(512, new byte[] { 0xF1, 0x02 })]
    [InlineData(65536, new byte[] { 0xF3, 0x01 })]
    [InlineData(65537, new byte[] { 0xF4, 0x01, 0x01 })]
    public void Serializer_LengthPrefixSkipsZeroBytes(int length, byte[] prefix)
    {
        var run = SeStringTree.Serialize(
            [new SeNode.Run([new SeNode.Literal(new string('a', length))], MarkerByte: 0x01)]);

        Assert.Equal([0xFF, .. prefix], run[..(1 + prefix.Length)]);
        Assert.Equal(run.Length - 1, Array.IndexOf(run, (byte)0));
        Assert.Equal(run, SeStringTree.Serialize(SeStringTree.Parse(run)));
    }

    // The vanilla marker is only reused when it can spell the new length without a zero byte.
    [Theory]
    [InlineData((byte)0xF2, 200)]
    [InlineData((byte)0xF1, 240)]
    [InlineData((byte)0xF2, 768)]
    [InlineData((byte)0xF0, 0)]
    public void Serializer_VanillaMarkerThatNoLongerFitsWritesNoZeroByte(byte vanillaMarker, int length)
    {
        var body = new string('a', length);
        var macro = SeStringTree.Serialize([new SeNode.Macro(0x08, [new SeNode.Literal(body)], vanillaMarker)]);

        Assert.Equal(macro.Length - 1, Array.IndexOf(macro, (byte)0));
        var parsed = Assert.IsType<SeNode.Macro>(Assert.Single(SeStringTree.Parse(macro)));
        Assert.Equal(body, string.Concat(parsed.Children.Cast<SeNode.Literal>().Select(literal => literal.Text)));
    }

    // Quest "All Good Things": a translated <If> body of exactly 256 bytes left the line empty.
    [Fact]
    public void Patcher_MacroBodyOf256BytesKeepsItsText()
    {
        var vanillaWithTerminator = SeStringTree.Serialize(
        [
            new SeNode.Macro(
                Code: 0x08,
                Children:
                [
                    new SeNode.Run([new SeNode.Literal(new string('a', 184))], MarkerByte: 0xB9),
                    new SeNode.Literal("xxxxxx"),
                ],
                LengthMarker: 0xC1),
        ]);
        var vanilla = vanillaWithTerminator[..^1];
        var source = SeStringTreeTokenizer.TokenizeRawText(vanilla);
        // Run marker + F0 F7 + 247 bytes + the 6 literal bytes = a 256-byte macro body.
        var target = source.Replace(new string('a', 184), new string('b', 247), StringComparison.Ordinal);
        var exd = SyntheticExd.BuildExdRaw([(517u, [vanilla])], fixedSize: 4);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [517u] = [new StringReplacement(source, target, "Text")],
        };

        var result = ExdPatcher.Patch(
            exd,
            fixedDataSize: 4,
            stringColumnOffsets: [0],
            replacements,
            stringColumnFieldNames: ["Text"]);

        Assert.Equal(1, result.Applied);
        var patched = ExdRowReader.ReadRawStrings(result.Bytes, 4, [0])
            .Single(row => row.RowId == 517u)
            .Raw;
        Assert.Equal(target, SeStringTreeTokenizer.TokenizeRawText(patched));
        Assert.True(ContainsSequence(patched, [0x02, 0x08, 0xF1, 0x01, 0xFF, 0xF0, 0xF7]));
    }

    private static bool ContainsSequence(byte[] bytes, byte[] sequence)
    {
        for (var i = 0; i <= bytes.Length - sequence.Length; i++)
        {
            if (bytes.AsSpan(i, sequence.Length).SequenceEqual(sequence))
            {
                return true;
            }
        }

        return false;
    }
}
