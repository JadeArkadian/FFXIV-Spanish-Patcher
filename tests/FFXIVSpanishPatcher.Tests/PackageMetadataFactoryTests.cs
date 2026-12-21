using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class PackageMetadataFactoryTests
{
    [Fact]
    public void Create_DescribesVersionsAndGenerationTime()
    {
        var metadata = PackageMetadataFactory.Create(
            "0.6.0",
            "2026.08.05.0000.0000",
            new DateTimeOffset(2026, 11, 3, 9, 5, 42, TimeSpan.FromHours(1)));

        Assert.Equal("v0.6.0-2026.08.05.0000.0000", metadata.Version);
        Assert.Equal(PackageMetadataFactory.LandingPageUrl, metadata.Website);
        Assert.Equal(
            "Spanish translation of FFXIV through EXD file redirection for Penumbra."
            + "\n\nPatcher version: v0.6.0"
            + "\nFFXIV version: 2026.08.05.0000.0000"
            + "\nBuilt on: 03/11/2026 09:05",
            metadata.Description);
    }

    [Fact]
    public void Create_DoesNotListCategoriesAndToleratesAnUnknownGameVersion()
    {
        var metadata = PackageMetadataFactory.Create("0.6.0", null, DateTimeOffset.UnixEpoch);

        Assert.Equal("v0.6.0", metadata.Version);
        Assert.Contains("FFXIV version: unknown", metadata.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("categories", metadata.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void PackageVersionFromAssembly_UsesThreePartReleaseNumber()
    {
        var version = PackageMetadataFactory.PackageVersionFromAssembly(typeof(PackageMetadataFactoryTests).Assembly);

        Assert.Matches("^[0-9]{1,3}\\.[0-9]{1,3}\\.[0-9]{1,3}$", version);
    }
}
