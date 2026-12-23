using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin;
using FFXIVSpanishPatcher.Plugin.Engine;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class PluginPackageTests
{
    // This is what stops a tag from shipping a corpus the pipeline can no longer read.
    [Fact]
    public void EmbeddedCorpus_LoadsWithTheShippedReader()
    {
        var entries = EmbeddedTranslationSource
            .FromAssemblyResource(typeof(TextCache).Assembly, "FFXIVSpanishTranslationManager.translations.dat")
            .Load();

        Assert.NotEmpty(entries);
        // A shipped row is packageable, or a guard: a row the corpus lists without approving,
        // with no target, that stops its column from being filled from another one.
        Assert.All(entries, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.SourceKey?.Sheet));
            Assert.True(entry.SourceKey!.RowId.HasValue);
            if (PackageableEntry.HasStatus(entry, PackageableEntry.DefaultStatuses))
            {
                Assert.False(string.IsNullOrEmpty(entry.Target));
            }
            else
            {
                Assert.Equal(string.Empty, entry.Target);
                Assert.False(string.IsNullOrWhiteSpace(entry.SourceKey.Field));
            }
        });
        Assert.Contains(entries, entry => PackageableEntry.IsPackageable(entry, PackageableEntry.DefaultStatuses));
        Assert.Contains(entries, entry => string.Equals(entry.SourceKey!.Sheet, "Item", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A sheet with no category of its own is switched with Interfaz, wherever its texts belong.</summary>
    [Fact]
    public void EmbeddedCorpus_EveryLargeSheetHasACategoryOfItsOwn()
    {
        var unmapped = EmbeddedTranslationSource
            .FromAssemblyResource(typeof(TextCache).Assembly, "FFXIVSpanishTranslationManager.translations.dat")
            .Load()
            .CountBy(entry => entry.SourceKey!.Sheet)
            .Where(sheet => sheet.Value >= 200
                && !TranslationCategoryCatalog.TryGet(TranslationCategories.DomainOfSheet(sheet.Key), out _))
            .Select(sheet => $"{sheet.Key} ({sheet.Value})");

        Assert.Empty(unmapped);
    }

    [Fact]
    public void ReleasePackage_HasManifestPluginAndResourcesWithoutDalamudSharedAssemblies()
    {
        var resourceNames = typeof(TextCache).Assembly.GetManifestResourceNames();
        Assert.Contains("FFXIVSpanishTranslationManager.translations.dat", resourceNames);
        Assert.Contains("FFXIVSpanishTranslationManager.recommended-game-version.txt", resourceNames);
        Assert.Contains("FFXIVSpanishTranslationManager.translation-milestones.md", resourceNames);
        Assert.DoesNotContain("FFXIVSpanishTranslationManager.legal-and-credits.md", resourceNames);

        var packagePath = ReleasePackagePath();
        using var archive = ZipFile.OpenRead(packagePath);
        var names = archive.Entries.Select(entry => entry.FullName).ToArray();
        Assert.Contains("FFXIVSpanishTranslationManager.dll", names);
        Assert.Contains("FFXIVSpanishTranslationManager.json", names);
        Assert.DoesNotContain(names, name => name is "Dalamud.dll" or "Lumina.dll" or "Lumina.Excel.dll"
            or "Microsoft.Extensions.ObjectPool.dll");
        // A folder inside the ZIP is a leftover such as bin/Release/publish, which would bring
        // back every excluded assembly under another path.
        Assert.DoesNotContain(names, name => name.Contains('/') || name.Contains('\\'));

        // The corpus inside the plugin DLL is already compressed, so the ZIP weighs about as much
        // as that DLL. Much more than that means something was packed twice.
        var pluginDll = archive.GetEntry("FFXIVSpanishTranslationManager.dll")!;
        var packageSize = new FileInfo(packagePath).Length;
        Assert.True(
            packageSize < pluginDll.Length + (8 * 1024 * 1024),
            $"The plugin ZIP is {packageSize} bytes, too large for a {pluginDll.Length}-byte DLL.");

        using var manifest = JsonDocument.Parse(archive.GetEntry("FFXIVSpanishTranslationManager.json")!.Open());
        Assert.Equal("FFXIVSpanishTranslationManager", manifest.RootElement.GetProperty("InternalName").GetString());
        Assert.Equal(15, manifest.RootElement.GetProperty("DalamudApiLevel").GetInt32());
        Assert.True(manifest.RootElement.GetProperty("LoadSync").GetBoolean());
        Assert.True(manifest.RootElement.GetProperty("CanUnloadAsync").GetBoolean());
    }

    /// <summary>Their licenses ask for it: a library added to the package needs its text here too.</summary>
    [Fact]
    public void ReleasePackage_CarriesTheLicenseOfEveryLibraryInside()
    {
        using var archive = ZipFile.OpenRead(ReleasePackagePath());
        var entry = archive.GetEntry("THIRD-PARTY-LICENSES.txt");
        Assert.NotNull(entry);
        using var reader = new StreamReader(entry.Open());
        var licenses = reader.ReadToEnd();

        var libraries = archive.Entries.Select(file => file.FullName)
            .Where(name => name.EndsWith(".dll", StringComparison.Ordinal)
                && !name.StartsWith("FFXIVSpanish", StringComparison.Ordinal)
                && !name.StartsWith("XivSpanish.", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(libraries);
        Assert.All(libraries, library => Assert.Contains($"({library})", licenses));
    }

    [Fact]
    public void ReleasePackage_ManifestAndAssemblyShareOneVersion()
    {
        var assembly = typeof(TextCache).Assembly;
        using var archive = ZipFile.OpenRead(ReleasePackagePath());
        using var manifest = JsonDocument.Parse(archive.GetEntry("FFXIVSpanishTranslationManager.json")!.Open());
        var manifestVersion = manifest.RootElement.GetProperty("AssemblyVersion").GetString();

        // Dalamud compares the manifest with the loaded assembly to decide whether an update is pending.
        Assert.Equal(assembly.GetName().Version!.ToString(), manifestVersion);
    }

    [Fact]
    public void ReleasePackage_ShipsASquareIconDalamudAccepts()
    {
        var packageDirectory = Path.GetDirectoryName(ReleasePackagePath())!;
        using var manifest = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(packageDirectory, "FFXIVSpanishTranslationManager.json")));
        Assert.EndsWith(
            "/src/FFXIVSpanishPatcher.Plugin/images/icon.png",
            manifest.RootElement.GetProperty("IconUrl").GetString(),
            StringComparison.Ordinal);

        // Two copies: beside the DLL for a dev plugin, beside the ZIP for the repository layout.
        var besideDll = Path.Combine(Path.GetDirectoryName(packageDirectory)!, "images", "icon.png");
        var besideZip = Path.Combine(packageDirectory, "images", "icon.png");
        Assert.True(File.Exists(besideDll), $"The icon is missing beside the DLL: {besideDll}");
        Assert.True(File.Exists(besideZip), $"The icon is missing beside the ZIP: {besideZip}");

        // PNG stores width and height big-endian right after the IHDR tag. Dalamud rejects an
        // icon that is not square or is larger than 512 px.
        var header = File.ReadAllBytes(besideDll).AsSpan(0, 24);
        var width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        var height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        Assert.Equal(width, height);
        Assert.InRange(width, 64, 512);
    }

    private static string ReleasePackagePath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FFXIVSpanishPatcher.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var package = Path.Combine(
            directory!.FullName,
            "src",
            "FFXIVSpanishPatcher.Plugin",
            "bin",
            "Release",
            "FFXIVSpanishTranslationManager",
            "latest.zip");
        Assert.True(File.Exists(package), $"No plugin package was built: {package}");
        return package;
    }
}
