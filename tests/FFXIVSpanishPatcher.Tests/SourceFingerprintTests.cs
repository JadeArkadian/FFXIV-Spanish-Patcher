using System.Text;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class SourceFingerprintTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Healing Magic Potency")]
    [InlineData("¿Volver a <EnNoun><Run>PlaceName<RunEnd>?")]
    public void Of_Text_IsTheFingerprintOfItsUtf8Bytes(string source)
        => Assert.Equal(SourceFingerprint.Of(Encoding.UTF8.GetBytes(source)), SourceFingerprint.Of(source));

    [Fact]
    public void Of_ASourceLongerThanTheStackBuffer_MatchesItsBytes()
    {
        var source = new string('ñ', 4000);

        Assert.Equal(SourceFingerprint.Of(Encoding.UTF8.GetBytes(source)), SourceFingerprint.Of(source));
    }

    [Fact]
    public void Of_IsTheFirstSixBytesOfTheSha256()
    {
        // SHA-256("abc") = ba7816bf 8f01cfea ...
        Assert.Equal(0xBA7816BF8F01UL, SourceFingerprint.Of("abc"));
        Assert.Equal(SourceFingerprint.Of(string.Empty), SourceFingerprint.Empty);
    }

    [Fact]
    public void WriteThenRead_RoundTripsInSixBytes()
    {
        var bytes = new byte[SourceFingerprint.Size];

        SourceFingerprint.Write(0xBA7816BF8F01UL, bytes);

        Assert.Equal([0xBA, 0x78, 0x16, 0xBF, 0x8F, 0x01], bytes);
        Assert.Equal(0xBA7816BF8F01UL, SourceFingerprint.Read(bytes));
    }
}
