using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

/// <summary>The plugin deletes the Penumbra mods this marker names, and only those.</summary>
public sealed class TranslationModIdentityTests : IDisposable
{
    // Byte for byte what every release from v0.5.0 to v0.7.4 wrote.
    private const string Released =
        "{\"SchemaVersion\":1,\"Product\":\"FFXIVSpanish\",\"Fingerprint\":\"C1FABF21FF3BE7EF7FD1FDC43F104FA3752F7B1BB82584B47C1BF1B41CCA5C7D\"}";

    private readonly string _mod = Directory.CreateTempSubdirectory("mod-identity-").FullName;

    [Fact]
    public void The_marker_of_the_released_versions_is_recognized()
    {
        Assert.False(TranslationModIdentity.HasValidMarker(_mod));

        Write(Released);

        Assert.True(TranslationModIdentity.HasValidMarker(_mod));
    }

    [Theory]
    [InlineData("\"SchemaVersion\":1", "\"SchemaVersion\":2")]
    [InlineData("FFXIVSpanish", "Other")]
    [InlineData("C1FABF21", "00000000")]
    [InlineData("}", "")]
    public void Any_other_marker_is_not_ours(string part, string changed)
    {
        Write(Released.Replace(part, changed, StringComparison.Ordinal));

        Assert.False(TranslationModIdentity.HasValidMarker(_mod));
    }

    private void Write(string marker) => File.WriteAllText(Path.Combine(_mod, "ffxivspanish.identity.json"), marker);

    public void Dispose() => Directory.Delete(_mod, recursive: true);
}
