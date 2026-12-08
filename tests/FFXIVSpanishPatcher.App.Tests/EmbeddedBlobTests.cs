using System.Reflection;
using FFXIVSpanishPatcher.App.ViewModels;
using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.App.Tests;

/// <summary>
/// Guards the build → consume contract for <c>translations.dat</c>, whether the selected build
/// embeds it or ships it beside the executable. The compact blob emitted by
/// <c>tools/XivSpanish.BlobBuilder</c> must still deserialize into packageable rows.
/// </summary>
public class EmbeddedBlobTests
{
    private const string ResourceName = "FFXIVSpanishPatcher.App.translations.dat";

    [Fact]
    public void PackagedBlob_LoadsPackageableEntries()
    {
        var assembly = typeof(MainViewModel).Assembly;
        var external = assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(attribute =>
                attribute.Key.Equals("ExternalTranslations", StringComparison.OrdinalIgnoreCase)
                && bool.TryParse(attribute.Value, out var enabled)
                && enabled);
        var source = external
            ? EmbeddedTranslationSource.FromFile(Path.Combine(AppContext.BaseDirectory, "translations.dat"))
            : EmbeddedTranslationSource.FromAssemblyResource(assembly, ResourceName);

        var entries = source.Load();

        Assert.NotEmpty(entries);
        // A shipped row is packageable, or a guard: a row the corpus lists without approving,
        // with no target, that stops its column from being filled from another one.
        Assert.All(entries, e =>
        {
            Assert.NotNull(e.SourceKey);
            Assert.False(string.IsNullOrWhiteSpace(e.SourceKey!.Sheet));
            Assert.True(e.SourceKey.RowId.HasValue);
            if (PackageableEntry.HasStatus(e, PackageableEntry.DefaultStatuses))
            {
                Assert.False(string.IsNullOrEmpty(e.Target));
            }
            else
            {
                Assert.Equal(string.Empty, e.Target);
                Assert.False(string.IsNullOrWhiteSpace(e.SourceKey.Field));
            }
        });
        Assert.Contains(entries, e => PackageableEntry.IsPackageable(e, PackageableEntry.DefaultStatuses));
        // Sanity: the big post-Sprint-2 sheet survived the round-trip.
        Assert.Contains(entries, e => string.Equals(e.SourceKey!.Sheet, "Item", System.StringComparison.OrdinalIgnoreCase));
    }
}
