using System.Buffers.Binary;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class ExdPatcherRegressionTests
{
    private static byte[] PatchedPage()
        => ExdPatcher.Patch(
            SyntheticExd.BuildExd([(1u, "Hello"), (2u, "World"), (3u, string.Empty)]),
            fixedDataSize: 4,
            stringColumnOffsets: [0],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                // Longer and shorter than the source, so every later row moves.
                [1u] = [new StringReplacement("Hello", "Hola, qué tal")],
                [2u] = [new StringReplacement("World", "Sol")],
            }).Bytes;

    [Fact]
    public void FindStructuralProblem_AcceptsWhatThePatcherWrites()
        => Assert.Null(ExdPage.FindStructuralProblem(PatchedPage()));

    [Fact]
    public void FindStructuralProblem_RejectsATruncatedPage()
        => Assert.Contains("header declares", ExdPage.FindStructuralProblem(PatchedPage().AsSpan()[..^3]));

    [Fact]
    public void FindStructuralProblem_RejectsARowThatOverlapsThePreviousOne()
    {
        var page = PatchedPage();
        var firstRowOffset = BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(ExdPage.HeaderSize + 4));
        // The second index entry now points back into the first row.
        BinaryPrimitives.WriteUInt32BigEndian(page.AsSpan(ExdPage.HeaderSize + 8 + 4), firstRowOffset + 2);

        Assert.Contains("row 2 starts at", ExdPage.FindStructuralProblem(page));
    }

    [Fact]
    public void FindStructuralProblem_RejectsARowThatRunsPastThePage()
    {
        var page = PatchedPage();
        var lastRowOffset = BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(ExdPage.HeaderSize + 16 + 4));
        BinaryPrimitives.WriteUInt32BigEndian(page.AsSpan((int)lastRowOffset), 4096);

        Assert.Contains("row 3 ends at", ExdPage.FindStructuralProblem(page));
    }

    [Fact]
    public void Patch_IndexLargerThanThePage_IsBadDataNotACrash()
    {
        var page = SyntheticExd.BuildExd([(1u, "Hello")]);
        BinaryPrimitives.WriteUInt32BigEndian(page.AsSpan(ExdPage.IndexSizeOffset), 8000);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [1u] = [new StringReplacement("Hello", "Hola")],
        };

        Assert.Throws<InvalidDataException>(() => ExdPatcher.Patch(page, 4, [0], replacements));
        Assert.Throws<InvalidDataException>(() => ExdRowReader.ReadRawStrings(page, 4, [0]).ToArray());
    }

    [Fact]
    public void Patch_ReplacementForRowAbsentFromPage_IsReportedAsMiss()
    {
        var exd = SyntheticExd.BuildExd([(1u, "Hello")]);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [1u] = [new StringReplacement("Hello", "Hola")],
            [999u] = [new StringReplacement("Removed by a game update", "Eliminada")],
        };

        var result = ExdPatcher.Patch(exd, fixedDataSize: 4, stringColumnOffsets: [0], replacements);

        Assert.Equal(1, result.Applied);
        var miss = Assert.Single(result.Missed);
        Assert.Equal(999u, miss.RowId);
        Assert.Equal(ExdPatcher.AbsentRowMissReason, miss.Reason);
    }

    [Fact]
    public void Patch_SourceThatIsOnlyPartOfTheColumn_IsAMissAndLeavesTheRowAlone()
    {
        // The game's text changed around the old source: the old translation is not for it.
        var exd = SyntheticExd.BuildExd([(1u, "Hello there")]);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [1u] = [new StringReplacement("Hello", "Hola")],
        };

        var result = ExdPatcher.Patch(exd, fixedDataSize: 4, stringColumnOffsets: [0], replacements);

        Assert.Equal(0, result.Applied);
        Assert.Equal("source string not present in row string columns", Assert.Single(result.Missed).Reason);
        Assert.Equal("Hello there"u8.ToArray(), ExdRowReader.ReadRawStrings(result.Bytes, 4, [0]).Single().Raw);
    }

    [Fact]
    public void Patch_AStringNoReplacementTouches_KeepsItsBytesEvenWhenTheyAreNotValidUtf8()
    {
        byte[] damaged = [(byte)'a', 0xC3, 0x28, (byte)'b'];
        var exd = SyntheticExd.BuildExdRaw([(1u, ["Hello"u8.ToArray(), damaged])], fixedSize: 8);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [1u] = [new StringReplacement("Hello", "Hola")],
        };

        var result = ExdPatcher.Patch(exd, fixedDataSize: 8, stringColumnOffsets: [0, 4], replacements);

        Assert.Equal(1, result.Applied);
        var columns = ExdRowReader.ReadRawStrings(result.Bytes, 8, [0, 4]).Select(row => row.Raw).ToArray();
        Assert.Equal("Hola"u8.ToArray(), columns[0]);
        Assert.Equal(damaged, columns[1]);
    }

    // A translator writes "<<" for a literal "<", whether or not the source had one.
    [Fact]
    public void Patch_EscapedAngleBracketInTheTarget_IsWrittenAsOne()
    {
        var exd = SyntheticExd.BuildExd([(1u, "Under 50")]);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [1u] = [new StringReplacement("Under 50", "<<50")],
        };

        var result = ExdPatcher.Patch(exd, fixedDataSize: 4, stringColumnOffsets: [0], replacements);

        Assert.Equal(1, result.Applied);
        Assert.Equal("<50"u8.ToArray(), ExdRowReader.ReadRawStrings(result.Bytes, 4, [0]).Single().Raw);
    }

    [Fact]
    public void Patch_PlainQuestDialogue_CreatesPlayerGenderConditional()
    {
        const string source = "Could it be!? The Warrior of Darkness!";
        const string target = "¡<Gender>Guerrera de la Oscuridad<GenderElse>Guerrero de la Oscuridad<GenderEnd>!";
        var exd = SyntheticExd.BuildExd([(121u, source)]);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [121u] = [new StringReplacement(source, target, "Column1")],
        };

        var result = ExdPatcher.Patch(
            exd,
            fixedDataSize: 4,
            stringColumnOffsets: [0],
            replacements,
            stringColumnFieldNames: ["Column1"]);

        Assert.Equal(1, result.Applied);
        Assert.Empty(result.Missed);

        var patchedRaw = ExdRowReader.ReadRawStrings(result.Bytes, 4, [0])
            .Single(row => row.RowId == 121u)
            .Raw;
        Assert.Equal(
            "¡<If><Raw>\u0005<Run>Guerrera de la Oscuridad<RunEnd><Run#2>Guerrero de la Oscuridad<RunEnd#2><MacroEnd>!",
            SeStringTreeTokenizer.TokenizeRawText(patchedRaw));
    }

    [Fact]
    public void Patch_FieldUnaware_RunAwareSourceFallsBackToTreeTranslate()
    {
        var raw = SeStringTree.Serialize(
        [
            new SeNode.Literal("Hello, "),
            new SeNode.Run([new SeNode.Literal("miss")], MarkerByte: 0x05),
            new SeNode.Literal("!")
        ]);
        var source = SeStringTreeTokenizer.TokenizeRawText(raw);
        var target = source.Replace("miss", "señorita", StringComparison.Ordinal);
        var exd = SyntheticExd.BuildExdRaw([(16u, [raw])], fixedSize: 4);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [16u] = [new StringReplacement(source, target, "Message")],
        };

        var result = ExdPatcher.Patch(
            exd,
            fixedDataSize: 4,
            stringColumnOffsets: [0],
            replacements,
            stringColumnFieldNames: ["Unknown"]);

        Assert.Equal(1, result.Applied);
        Assert.Empty(result.Missed);

        var patchedRaw = ExdRowReader.ReadRawStrings(result.Bytes, 4, [0])
            .Single(row => row.RowId == 16u)
            .Raw;
        Assert.Equal(target, SeStringTreeTokenizer.TokenizeRawText(patchedRaw));
    }

    [Fact]
    public void Patch_FieldAware_PermutedEmptyVfxAdditional_UsesItsBlankColumn()
    {
        // Snipe's generated member order labels these physical columns backwards: ActionText is
        // non-empty, while VFXAdditional is an intentional empty-source write. The exact source
        // lets the patcher identify ActionText's real column and move VFXAdditional to the blank
        // column it vacated, instead of the empty write consuming ActionText's column (which made
        // BOTH rows miss: 94 misses over the Snipe sheet).
        var exd = SyntheticExd.BuildExd([(4u, new[] { string.Empty, "Observe" })], fixedSize: 8);
        var replacements = new Dictionary<uint, IReadOnlyList<StringReplacement>>
        {
            [4u] =
            [
                new StringReplacement(string.Empty, "Texto VFX", "VFXAdditional"),
                new StringReplacement("Observe", "Texto de acción", "ActionText"),
            ],
        };

        // Intentionally reflects the faulty generated declaration order: physical ordinal 0 is
        // VFXAdditional and ordinal 1 is ActionText, while the labels claim the reverse.
        var result = ExdPatcher.Patch(
            exd,
            fixedDataSize: 8,
            stringColumnOffsets: [0, 4],
            replacements,
            stringColumnFieldNames: ["ActionText", "VFXAdditional"]);

        Assert.Equal(2, result.Applied);
        Assert.Empty(result.Missed);

        var patched = ExdRowReader.ReadRawStrings(result.Bytes, 8, [0, 4])
            .Where(row => row.RowId == 4u)
            .OrderBy(row => row.ColumnOrdinal)
            .Select(row => SeStringTreeTokenizer.TokenizeRawText(row.Raw))
            .ToArray();
        Assert.Equal(["Texto VFX", "Texto de acción"], patched);
    }
}
