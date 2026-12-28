using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class PlayerGenderMacroTests
{
    [Fact]
    public void TreeTranslate_PlainSource_CreatesOfficialPlayerGenderConditional()
    {
        var vanilla = System.Text.Encoding.UTF8.GetBytes("Welcome, Warrior of Light.");
        const string target = "Te damos la bienvenida, <Gender>Guerrera<GenderElse>Guerrero<GenderEnd> de la Luz.";

        var translated = SeStringTree.TryTranslate(
            vanilla,
            "Welcome, Warrior of Light.",
            target,
            out var result,
            out var reason);

        Assert.True(translated, reason);
        Assert.Equal(
            "Te damos la bienvenida, <If><Raw>\u0005<Run>Guerrera<RunEnd><Run#2>Guerrero<RunEnd#2><MacroEnd> de la Luz.",
            SeStringTreeTokenizer.TokenizeRawText(result));

        var macro = Assert.IsType<SeNode.Macro>(SeStringTree.Parse(result)[1]);
        Assert.Equal("020817E905FF094775657272657261FF09477565727265726F03", Convert.ToHexString(SeStringTree.SerializeNode(macro)));
    }

    [Theory]
    [InlineData("<Gender>Guerrera<GenderEnd>")]
    [InlineData("<Gender><Num><GenderElse>Guerrero<GenderEnd>")]
    [InlineData("<Gender>Guerrera<GenderElse><GenderEnd>")]
    public void ManifestGate_InvalidGenderMacroOnPlainSource_IsUnsafe(string target)
    {
        var report = ManifestSeStringGate.Check("Warrior of Light", target);

        Assert.NotNull(report);
        Assert.Equal(SeStringViolationKind.InvalidStandardMacro, Assert.Single(report.Violations).Kind);
    }

    [Fact]
    public void ManifestGate_ValidGenderMacroOnPlainSource_Passes()
    {
        Assert.Null(ManifestSeStringGate.Check(
            "Warrior of Light",
            "<Gender>Guerrera de la Luz<GenderElse>Guerrero de la Luz<GenderEnd>"));
    }

    // Since upstream eca5c2789 a target-owned gender conditional is allowed on top of a
    // payload-bearing source: the conditional is stripped before the payload multiset, order,
    // nesting and control bytes are checked. Payload loss is still rejected - see
    // SeStringGenderAndControlByteTests.
    [Fact]
    public void ManifestGate_GenderMacroOnPayloadSource_Passes()
    {
        Assert.Null(ManifestSeStringGate.Check(
            "Welcome, <Num>",
            "Hola, <Num> <Gender>Guerrera<GenderElse>Guerrero<GenderEnd>"));
    }

    [Fact]
    public void ManifestGate_GenderMacroDroppingASourcePayload_IsUnsafe()
    {
        var report = ManifestSeStringGate.Check("Welcome, <Num>", "Hola, <Gender>Guerrera<GenderElse>Guerrero<GenderEnd>");

        Assert.NotNull(report);
        Assert.Contains(report.Violations, v => v.Kind == SeStringViolationKind.MissingPayload);
    }

    [Theory]
    [InlineData("scot<Hyphen>free", "de rositas")]
    [InlineData("second<Hyphen>in<Hyphen#2>command", "segundo al mando")]
    [InlineData("second<Hyphen>in<Hyphen#2>command", "segundo<Hyphen>al mando")]
    public void ManifestGate_DroppedHyphenOnly_Passes(string source, string target)
        => Assert.Null(ManifestSeStringGate.Check(source, target));

    [Theory]
    [InlineData("<Italic>scot<Hyphen>free<Italic#2>", "de rositas")]
    [InlineData("scot<Hyphen>free", "de<Hyphen>ro<Hyphen#2>sitas")]
    public void ManifestGate_DroppedHyphenWithOtherViolation_IsUnsafe(string source, string target)
        => Assert.NotNull(ManifestSeStringGate.Check(source, target));

    [Fact]
    public void TreeTranslate_DroppedHyphen_WritesPlainTarget()
    {
        byte[] vanilla = [.. "scot"u8, 0x02, 0x1F, 0x01, 0x03, .. "free"u8];
        Assert.Equal("scot<Hyphen>free", SeStringTreeTokenizer.TokenizeRawText(vanilla));

        var translated = SeStringTree.TryTranslate(vanilla, "scot<Hyphen>free", "de rositas", out var result, out var reason);

        Assert.True(translated, reason);
        Assert.Equal("de rositas", System.Text.Encoding.UTF8.GetString(result));
    }
}
