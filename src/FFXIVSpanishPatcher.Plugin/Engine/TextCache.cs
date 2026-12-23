using System.Diagnostics;
using Dalamud.Plugin.Services;
using FFXIVSpanishPatcher.Pipeline;
using Lumina;
using XivSpanish.GameData;
using XivSpanish.Packager;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The Spanish texts file (texts.bin): built once per plugin, game and corpus version by running the
/// same pipeline as the mod and keeping only the cells it changed.
/// </summary>
internal static class TextCache
{
    public const string FileName = "texts.bin";

    public const int FormatVersion = 2;

    /// <summary>Building usually takes less than a minute.</summary>
    private static readonly TimeSpan OtherClientWait = TimeSpan.FromMinutes(5);

    /// <summary>The plugin version is part of it: a Pipeline change with the same corpus changes the output.</summary>
    public static string Stamp(string pluginVersion, string? gameVersion, string corpusSha256)
        => $"{FormatVersion}|{pluginVersion}|{gameVersion}|{corpusSha256}";

    /// <summary>The file if it exists, is whole and carries this stamp; otherwise null. Never throws.</summary>
    public static SpanishTextFile? TryOpen(string path, string stamp)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        SpanishTextFile? file = null;
        try
        {
            file = new SpanishTextFile(path);
            if (file.Stamp != stamp)
            {
                return null;
            }

            var opened = file;
            file = null;
            return opened;
        }
        catch (Exception)
        {
            // Unreadable, truncated or of another format: the caller builds it again.
            return null;
        }
        finally
        {
            file?.Dispose();
        }
    }

    public static void Build(IDataManager data, string workDirectory, string stamp, string outputPath, CancellationToken cancellation,
        IProgress<PipelineEvent>? progress = null)
        => Build(data.GameData, workDirectory, stamp, outputPath, cancellation, progress);

    /// <summary>
    /// Writes <paramref name="outputPath"/> through a temporary file; the pipeline's work folders never stay.
    /// Another game client may be building in the same folder: this one waits and uses its texts.
    /// </summary>
    internal static void Build(GameData game, string workDirectory, string stamp, string outputPath, CancellationToken cancellation,
        IProgress<PipelineEvent>? progress = null)
    {
        var tree = Path.Combine(workDirectory, "tree");
        var staging = Path.Combine(workDirectory, "staging");
        using var building = Lock(workDirectory, cancellation);
        using (var ready = TryOpen(outputPath, stamp))
        {
            if (ready is not null)
            {
                return;
            }
        }

        try
        {
            SpanishTextFile.Build(tree, BuildTree(game, workDirectory, cancellation, progress), stamp, outputPath);
        }
        finally
        {
            Delete(tree);
            Delete(staging);
        }
    }

    /// <summary>Runs the pipeline into <paramref name="workDirectory"/>/tree; returns the game's own pages to compare it with.</summary>
    internal static IBaseExdSource BuildTree(GameData game, string workDirectory, CancellationToken cancellation,
        IProgress<PipelineEvent>? progress = null)
    {
        var tree = Path.Combine(workDirectory, "tree");
        Delete(tree);
        var resolver = new ExdResolver(game);
        var source = new ClientExdSource(resolver);
        var result = new PatchPipeline(
            EmbeddedTranslationSource.FromAssemblyResource(typeof(TextCache).Assembly, "FFXIVSpanishTranslationManager.translations.dat"),
            new Backends(resolver, source)).Run(
            new PatchRequest
            {
                TreeOutputPath = tree,
                StagingPath = Path.Combine(workDirectory, "staging"),
                CompatibilityMode = PatchCompatibilityMode.BestEffortVersionMismatch,
                MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
            },
            progress,
            cancellation);
        if (!result.Success)
        {
            throw new InvalidOperationException($"The pipeline ended with {result.Outcome}.");
        }

        return source;
    }

    /// <summary>The system frees it if the client that holds it dies. The empty file stays: deleting it could let two in.</summary>
    private static FileStream Lock(string workDirectory, CancellationToken cancellation)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(Path.Combine(workDirectory, "texts.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Directory.Exists(workDirectory) && Stopwatch.GetElapsedTime(started) < OtherClientWait)
            {
                cancellation.WaitHandle.WaitOne(250);
                cancellation.ThrowIfCancellationRequested();
            }
        }
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>Shares one resolver between the pipeline and the comparison with the game's pages.</summary>
    private sealed class Backends(ExdResolver resolver, IBaseExdSource source) : IPatchBackendFactory
    {
        public IPatchBackend Open(PatchRequest request) => new DalamudPatchBackend(resolver, source);
    }
}
