using System.Text;
using System.Text.Json;
using XivSpanish.Translation;
using ZstdSharp;

namespace XivSpanish.BlobBuilder;

/// <summary>
/// Regenerates the embedded translation blob. Two subcommands, mirroring the old Python scripts:
/// <list type="bullet">
/// <item><c>sync   [--upstream DIR] [--build]</c> — copy the raw JSONL corpus from the upstream
/// FFXIV-Spanish repo into <c>data/translations/jsonl</c> (git-ignored); <c>--build</c> also runs
/// build.</item>
/// <item><c>build  [--source DIR] [--output FILE]</c> — filter to packageable rows, project them to
/// the fields the runtime reads, and Zstandard-compress into <c>data/translations.dat</c>.</item>
/// </list>
/// Cross-platform: it reuses the trimmed <see cref="TranslationEntry"/> model, which keeps a row's
/// <c>source</c> only as its fingerprint (so <see cref="TranslationBlob"/> IS the field projection:
/// the English text never reaches the blob), and ZstdSharp.Port.
/// </summary>
internal static class Program
{
    private const string RecommendedGameVersionPath = "data/recommended-game-version.txt";

    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    private static int Main(string[] args)
    {
        try
        {
            return (args.FirstOrDefault()) switch
            {
                "sync" => Sync(args[1..]),
                "build" => Build(args[1..]),
                "overlay" => Overlay(args[1..]),
                _ => Usage(),
            };
        }
        catch (BlobBuilderError error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            "usage: blob-builder <command>\n" +
            "  sync    [--upstream DIR] [--build]   copy raw corpus from upstream FFXIV-Spanish\n" +
            "  build   [--source DIR] [--output FILE] [--game-version FILE]  regenerate data/translations.dat (Zstandard)\n" +
            "  overlay [--blob FILE] [--dir DIR] [--output FILE]   apply this fork's reviewed rows (data/translations/overlay) to the blob");
        return 2;
    }

    /// <summary>
    /// Applies <c>data/translations/overlay/*.jsonl</c> to the blob in place. Idempotent: run it
    /// again after taking a new blob from upstream.
    /// </summary>
    private static int Overlay(string[] args)
    {
        var repoRoot = FindRepoRoot();
        var blob = OptionValue(args, "--blob") ?? Path.Combine(repoRoot.FullName, "data", "translations.dat");
        var directory = OptionValue(args, "--dir") ?? Path.Combine(repoRoot.FullName, "data", "translations", "overlay");
        var output = OptionValue(args, "--output") ?? blob;
        if (!File.Exists(blob))
        {
            throw new BlobBuilderError($"Blob not found: {blob}. Run `git lfs pull` first.");
        }

        if (!Directory.Exists(directory))
        {
            throw new BlobBuilderError($"Overlay directory not found: {directory}");
        }

        var overlay = TranslationOverlay.ReadDirectory(directory);
        var corpus = TranslationBlobFile.Read(blob);
        var (entries, report) = TranslationOverlay.Apply(corpus, overlay);
        foreach (var warning in report.Warnings)
        {
            Console.Error.WriteLine("warning: " + warning);
        }

        if (report.Added == 0 && report.Replaced == 0 && Path.GetFullPath(output) == Path.GetFullPath(blob))
        {
            Console.WriteLine($"Overlay already applied: {report.Unchanged} row(s) unchanged; {blob} left as it was.");
            return 0;
        }

        TranslationBlobFile.Write(output, entries);
        Console.WriteLine(
            $"Wrote {output}: {entries.Count} rows; overlay added {report.Added}, replaced {report.Replaced}, " +
            $"left {report.Unchanged} unchanged ({overlay.Count} overlay rows).");
        return 0;
    }

    private static int Sync(string[] args)
    {
        var repoRoot = FindRepoRoot();
        var upstream = new DirectoryInfo(OptionValue(args, "--upstream")
            ?? Path.Combine(repoRoot.Parent!.FullName, "FFXIV-Spanish"));
        var runBuild = args.Contains("--build");

        if (!upstream.Exists)
        {
            throw new BlobBuilderError($"Upstream repo not found: {upstream.FullName}");
        }

        var src = new DirectoryInfo(Path.Combine(upstream.FullName, "data", "translations", "jsonl"));
        if (!src.Exists)
        {
            throw new BlobBuilderError($"Upstream corpus not found: {src.FullName}");
        }

        var dst = new DirectoryInfo(Path.Combine(repoRoot.FullName, "data", "translations", "jsonl"));
        if (dst.Exists)
        {
            dst.Delete(recursive: true);
        }

        dst.Create();

        var count = 0;
        foreach (var file in src.EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(src.FullName, file.FullName);
            var target = Path.Combine(dst.FullName, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            file.CopyTo(target, overwrite: true);
            count++;
        }

        Console.WriteLine($"Synced {count} .jsonl files from upstream into data/translations/jsonl");
        var versionFile = new FileInfo(Path.Combine(upstream.FullName, "data", "snapshots", "GAME_VERSION"));
        WriteRecommendedGameVersion(repoRoot, ReadRequiredGameVersion(versionFile));
        return runBuild ? Build(["--game-version", versionFile.FullName]) : 0;
    }

    private static int Build(string[] args)
    {
        var repoRoot = FindRepoRoot();
        var source = new DirectoryInfo(OptionValue(args, "--source")
            ?? Path.Combine(repoRoot.FullName, "data", "translations", "jsonl"));
        var output = OptionValue(args, "--output")
            ?? Path.Combine(repoRoot.FullName, "data", "translations.dat");
        var gameVersionFile = ResolveGameVersionFile(args, repoRoot);

        if (!source.Exists)
        {
            throw new BlobBuilderError($"Translation source not found: {source.FullName}. Run `sync` first.");
        }

        var files = source.EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
            .OrderBy(f => f.FullName, StringComparer.Ordinal)
            .ToList();
        if (files.Count == 0)
        {
            throw new BlobBuilderError($"No .jsonl files found under {source.FullName}.");
        }

        var packageable = new List<TranslationEntry>();
        var notPackaged = new List<TranslationEntry>();
        var byStatus = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int droppedStatus = 0, droppedIncomplete = 0;

        foreach (var file in files)
        {
            foreach (var raw in File.ReadLines(file.FullName))
            {
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                TranslationEntry? entry;
                try
                {
                    entry = JsonSerializer.Deserialize<TranslationEntry>(line, ReadOptions);
                }
                catch (JsonException exception)
                {
                    throw new BlobBuilderError($"Invalid JSON in {file.FullName}: {exception.Message}");
                }

                if (entry is null)
                {
                    continue;
                }

                var status = entry.Status?.ToLowerInvariant() ?? "(none)";
                byStatus[status] = byStatus.GetValueOrDefault(status) + 1;

                if (!PackageableEntry.HasStatus(entry, PackageableEntry.DefaultStatuses))
                {
                    droppedStatus++;
                    notPackaged.Add(entry);
                    continue;
                }

                if (!PackageableEntry.HasContent(entry))
                {
                    droppedIncomplete++;
                    continue;
                }

                packageable.Add(entry);
            }
        }

        // A row the corpus lists without approving still ships, with no target, when its text is
        // approved in another column of its sheet: it stops the pipeline from filling that column
        // from the approved one (MKDSupportJob.NameEnglish stays English while Name is translated).
        var approved = packageable
            .Select(entry => (entry.SourceKey!.Sheet.ToUpperInvariant(), entry.Fingerprint))
            .ToHashSet();
        var guards = notPackaged
            .Where(entry => entry.SourceKey is { } key
                && !string.IsNullOrWhiteSpace(key.Field)
                && approved.Contains((key.Sheet.ToUpperInvariant(), entry.Fingerprint)))
            .ToList();
        foreach (var guard in guards)
        {
            guard.Target = string.Empty;
        }

        packageable.AddRange(guards);

        // Source fingerprints, then one JSON line per row (UTF-8, no BOM), Zstandard-compressed at level 19.
        using var payload = new MemoryStream();
        TranslationBlob.Write(payload, packageable);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using var compressor = new Compressor(level: 19);
        File.WriteAllBytes(output, compressor.Wrap(payload.GetBuffer().AsSpan(0, (int)payload.Length)).ToArray());

        var recommendedVersion = ReadOptionalGameVersion(gameVersionFile);
        if (recommendedVersion is not null)
        {
            WriteRecommendedGameVersion(repoRoot, recommendedVersion);
        }

        var sizeMb = new FileInfo(output).Length / (1024.0 * 1024.0);
        var detail = string.Join(", ", byStatus.OrderByDescending(p => p.Value).Select(p => $"{p.Key}={p.Value}"));
        Console.WriteLine(
            $"Wrote {output}: {packageable.Count - guards.Count} packageable entries + {guards.Count} guard rows ({sizeMb:0.00} MB compressed) from " +
            $"{files.Count} files; dropped {droppedStatus} by status + {droppedIncomplete} " +
            $"empty-target/incomplete-key. Corpus by status: {detail}.");
        return 0;
    }

    private static string? OptionValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static FileInfo ResolveGameVersionFile(string[] args, DirectoryInfo repoRoot)
    {
        var explicitPath = OptionValue(args, "--game-version");
        return new FileInfo(explicitPath
            ?? Path.Combine(repoRoot.Parent!.FullName, "FFXIV-Spanish", "data", "snapshots", "GAME_VERSION"));
    }

    private static string ReadRequiredGameVersion(FileInfo file)
    {
        if (!file.Exists)
        {
            throw new BlobBuilderError($"Game version file not found: {file.FullName}");
        }

        var version = File.ReadAllText(file.FullName).Trim();
        if (version.Length == 0)
        {
            throw new BlobBuilderError($"Game version file is empty: {file.FullName}");
        }

        return version;
    }

    private static string? ReadOptionalGameVersion(FileInfo file)
    {
        if (!file.Exists)
        {
            Console.Error.WriteLine($"Game version file not found; keeping existing embedded recommendation if any: {file.FullName}");
            return null;
        }

        return ReadRequiredGameVersion(file);
    }

    private static void WriteRecommendedGameVersion(DirectoryInfo repoRoot, string version)
    {
        var output = Path.Combine(repoRoot.FullName, RecommendedGameVersionPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, version + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"Wrote {RecommendedGameVersionPath}: {version}");
    }

    /// <summary>Walks up from the running assembly to the repo root (the dir with the .slnx).</summary>
    private static DirectoryInfo FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FFXIVSpanishPatcher.slnx")))
        {
            dir = dir.Parent;
        }

        return dir ?? throw new BlobBuilderError("Could not locate repo root (FFXIVSpanishPatcher.slnx).");
    }
}

internal sealed class BlobBuilderError(string message) : Exception(message);
