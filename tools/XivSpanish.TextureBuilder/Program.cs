using FFXIVSpanishPatcher.Pipeline;
using Lumina.Data;
using XivSpanish.GameData;
using XivSpanish.TextureBuilder;

// Exports the .psd texture sources versioned in FFXIV-Spanish to the texture distribution
// repository: export [--upstream DIR] [--game DIR] [--out DIR]. Like BlobBuilder's sync, the
// defaults are the sibling checkouts (../FFXIV-Spanish, ../FFXIV-Spanish-Textures) and the game is
// auto-detected. A source at
// data/textures/psd/ui/icon/124000/en/124308_hr1.psd becomes
// <out>/tex/ui/icon/124000/en/124308_hr1.tex.zst (plus its half-size low-resolution twin); size and
// header come from the game texture at that path in the local install. Only new or changed sources
// are encoded; <out>/manifest.json is rewritten to match.
if (args.FirstOrDefault() != "export")
{
    Console.Error.WriteLine("usage: texture-builder export [--upstream <FFXIV-Spanish dir>] [--game <FFXIV game dir>] [--out <FFXIV-Spanish-Textures dir>]");
    return 2;
}

var repoRoot = new DirectoryInfo(AppContext.BaseDirectory);
while (repoRoot is not null && !File.Exists(Path.Combine(repoRoot.FullName, "FFXIVSpanishPatcher.slnx")))
{
    repoRoot = repoRoot.Parent;
}

var siblings = repoRoot?.Parent?.FullName ?? "..";
var sources = Path.Combine(Option("--upstream") ?? Path.Combine(siblings, "FFXIV-Spanish"), "data/textures/psd");
if (!Directory.Exists(sources))
{
    Console.Error.WriteLine($"Texture sources not found: {Path.GetFullPath(sources)}");
    return 1;
}

var outDir = Option("--out") ?? Path.Combine(siblings, "FFXIV-Spanish-Textures");
if (!Directory.Exists(outDir))
{
    // A typo or a missing checkout must not grow a fresh, full export somewhere unexpected.
    Console.Error.WriteLine($"Output directory not found: {Path.GetFullPath(outDir)}");
    return 1;
}

var gamePath = Option("--game")
    ?? GameLocator.TryFindGamePathFromXivLauncherConfig()
    ?? GameLocator.TryFindGamePathFromXlCore();
if (GameLocator.ResolveSqpackPath(gamePath) is not { } sqpack)
{
    Console.Error.WriteLine(gamePath is null
        ? "FFXIV install not detected; pass --game <FFXIV game dir>."
        : $"Not an FFXIV install: {gamePath}");
    return 1;
}

Console.Error.WriteLine($"{Path.GetFullPath(sources)} -> {Path.GetFullPath(outDir)} (game: {sqpack})");
var game = new Lumina.GameData(sqpack, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
var summary = TextureExporter.Run(
    sources, outDir, path => game.FileExists(path) ? game.GetFile<FileResource>(path)!.Data : null, Console.Error.WriteLine, Console.Error.WriteLine);
Console.WriteLine($"{summary.Exported} exported, {summary.Unchanged} unchanged, {summary.Removed} removed, {summary.Failed} skipped");
return summary.Failed == 0 ? 0 : 1;

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
