using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// Writes the categorized Penumbra v4 tree. Every package has the same ten options; selected
/// domains only control the Multi group's initial bitfield, never which EXD pages are written.
/// </summary>
internal sealed class PenumbraModTreeWriter
{
    private readonly SortedDictionary<string, string> _declared = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, SortedDictionary<string, string>> _filesByDomain;
    private readonly SortedDictionary<string, string> _textures = new(StringComparer.Ordinal);
    private readonly string _stagingPath;

    public PenumbraModTreeWriter(string stagingPath)
    {
        if (Directory.Exists(stagingPath))
        {
            Directory.Delete(stagingPath, recursive: true);
        }

        Directory.CreateDirectory(stagingPath);
        _stagingPath = Path.GetFullPath(stagingPath);
        _filesByDomain = TranslationCategoryCatalog.All.ToDictionary(
            category => category.Domain,
            _ => new SortedDictionary<string, string>(StringComparer.Ordinal),
            StringComparer.OrdinalIgnoreCase);
    }

    public string StagingPath => _stagingPath;

    /// <summary>Patched EXD pages written so far.</summary>
    public int FileCount => _declared.Count - _textures.Count;

    public int TextureCount => _textures.Count;

    public IReadOnlyDictionary<string, string> DeclaredFiles => _declared;

    /// <summary>Writes a patched EXD under its category and records the option-local redirect.</summary>
    public void AddPatchedExd(string exdGamePath, byte[] bytes, string domain)
    {
        if (!TranslationCategoryCatalog.TryGet(domain, out var category))
        {
            throw new InvalidDataException($"unknown translation category: {domain}");
        }

        ValidateGamePath(exdGamePath);
        var modRelative = $"files/categories/{category.Order:D2}-{category.Domain}/{exdGamePath}";
        var destination = ResolveInsideTree(modRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, bytes);

        if (!_declared.TryAdd(exdGamePath, modRelative))
        {
            throw new InvalidDataException($"game path declared by more than one category: {exdGamePath}");
        }

        _filesByDomain[category.Domain].Add(exdGamePath, modRelative);
    }

    /// <summary>Writes a translated texture and records its redirect in the texture group.</summary>
    public void AddTexture(string gamePath, byte[] tex)
    {
        ValidateGamePath(gamePath);
        var modRelative = $"files/textures/{gamePath}";
        var destination = ResolveInsideTree(modRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, tex);

        if (!_declared.TryAdd(gamePath, modRelative))
        {
            throw new InvalidDataException($"game path declared more than once: {gamePath}");
        }

        _textures.Add(gamePath, modRelative);
    }

    /// <summary>Writes only v4 metadata; callers can verify this tree or archive it afterwards.</summary>
    public void WriteTree(PackageMeta meta, IReadOnlyCollection<string>? selectedDomains)
    {
        var options = TranslationCategoryCatalog.All
            .Select(category => new PenumbraModOption(
                category.DisplayName,
                category.Description,
                _filesByDomain[category.Domain]))
            .ToArray();
        var root = PackageModMetaV4.From(meta, options, TranslationCategoryCatalog.BuildDefaultSettings(selectedDomains), _textures);
        WriteJsonAtomically(Path.Combine(_stagingPath, "meta.json"), root);
        TranslationModIdentity.Write(_stagingPath);
    }

    private string ResolveInsideTree(string relativePath)
    {
        var candidate = Path.GetFullPath(Path.Combine(_stagingPath, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var root = _stagingPath.EndsWith(Path.DirectorySeparatorChar)
            ? _stagingPath
            : _stagingPath + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(root, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"payload path escapes staging tree: {relativePath}");
        }

        return candidate;
    }

    private static void ValidateGamePath(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath)
            || gamePath.StartsWith("/", StringComparison.Ordinal)
            || gamePath.Contains(':', StringComparison.Ordinal)
            || gamePath.Contains('\\', StringComparison.Ordinal)
            || gamePath.Split('/').Any(segment => segment is "." or ".." or ""))
        {
            throw new InvalidDataException($"unsafe game path: {gamePath}");
        }
    }

    private static void WriteJsonAtomically(string path, PackageModMetaV4 value)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, PipelineJsonContext.Default.PackageModMetaV4));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}

/// <summary>Archives a previously verified mod tree without changing its manifests or payload.</summary>
internal static class PmpArchiveWriter
{
    public static string Create(string treePath, string outputPath)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }

        using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(treePath, "*", SearchOption.AllDirectories)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            var entryName = Path.GetRelativePath(treePath, file).Replace(Path.DirectorySeparatorChar, '/');
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
        }

        return outputPath;
    }
}

internal sealed class PackageModMetaV4
{
    [JsonPropertyName("FileVersion")] public int FileVersion => 4;
    [JsonPropertyName("Name")] public string Name { get; init; } = string.Empty;
    [JsonPropertyName("Author")] public string Author { get; init; } = string.Empty;
    [JsonPropertyName("Description")] public string Description { get; init; } = string.Empty;
    [JsonPropertyName("Image")] public string Image => string.Empty;
    [JsonPropertyName("Version")] public string Version { get; init; } = "0.0.0";
    [JsonPropertyName("Website")] public string Website { get; init; } = string.Empty;
    [JsonPropertyName("ModTags")] public string[] ModTags => ["translation", "spanish", "castellano", "español", "text", "UI", "ffxiv-spanish-managed"];
    [JsonPropertyName("DefaultData")] public PenumbraModContainer DefaultData => new();
    [JsonPropertyName("Groups")] public IReadOnlyList<PenumbraModGroup> Groups { get; init; } = [];

    /// <summary>Name of the option group that holds translated textures; present only when there are any.</summary>
    public const string TextureGroupName = TranslationCategoryCatalog.TextureGroupName;

    public const string TextureOptionName = TranslationCategoryCatalog.TextureOptionName;

    public static PackageModMetaV4 From(
        PackageMeta meta, IReadOnlyList<PenumbraModOption> options, int defaultSettings, SortedDictionary<string, string> textures)
        => new()
        {
            Name = meta.Name,
            Author = meta.Author,
            Description = meta.Description,
            Version = meta.Version,
            Website = meta.Website,
            Groups =
            [
                new PenumbraModGroup(
                    TranslationCategoryCatalog.GroupName,
                    "Activa las categorías de traducción que quieras aplicar.",
                    defaultSettings,
                    options),
                .. textures.Count == 0
                    ? []
                    : new[]
                    {
                        new PenumbraModGroup(
                            TextureGroupName,
                            "Rótulos y logos del juego traducidos al castellano.",
                            1,
                            [new PenumbraModOption(TextureOptionName, "Sustituye las texturas con texto en inglés por su versión en castellano.", textures)]),
                    },
            ],
        };
}

internal class PenumbraModContainer
{
    public PenumbraModContainer(SortedDictionary<string, string>? files = null)
        => Files = files is { Count: > 0 } ? files : null;

    [JsonPropertyName("Files")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<string, string>? Files { get; }
}

internal sealed class PenumbraModOption(string name, string description, SortedDictionary<string, string> files)
    : PenumbraModContainer(files)
{
    [JsonPropertyName("Name")] public string Name { get; } = name;
    [JsonPropertyName("Description")] public string Description { get; } = description;
}

internal sealed class PenumbraModGroup(string name, string description, int defaultSettings, IReadOnlyList<PenumbraModOption> options)
{
    [JsonPropertyName("Name")] public string Name { get; } = name;
    [JsonPropertyName("Description")] public string Description { get; } = description;
    [JsonPropertyName("Type")] public string Type => "Multi";
    [JsonPropertyName("DefaultSettings")] public int DefaultSettings { get; } = defaultSettings;
    [JsonPropertyName("Options")] public IReadOnlyList<PenumbraModOption> Options { get; } = options;
}
