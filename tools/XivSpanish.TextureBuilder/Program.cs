using Lumina.Data;
using XivSpanish.TextureBuilder;

// Exports the .psd texture sources versioned in FFXIV-Spanish to the texture distribution
// repository: export --game DIR --out DIR [--upstream DIR]. A source at
// data/textures/psd/ui/icon/124000/en/124308_hr1.psd becomes
// <out>/tex/ui/icon/124000/en/124308_hr1.tex.zst (plus its half-size low-resolution twin); size and
// header come from the game texture at that path in the local install. Only new or changed sources
// are encoded; <out>/manifest.json is rewritten to match.
if (args.FirstOrDefault() != "export" || Option("--game") is not { } gamePath || Option("--out") is not { } outDir)
{
    Console.Error.WriteLine("usage: texture-builder export --game <FFXIV game dir> --out <DIR> [--upstream <FFXIV-Spanish dir>]");
    return 2;
}

var sources = Path.Combine(Option("--upstream") ?? "../FFXIV-Spanish", "data/textures/psd");
if (!Directory.Exists(sources))
{
    Console.Error.WriteLine($"Texture sources not found: {Path.GetFullPath(sources)}");
    return 1;
}

var sqpack = Path.Combine(gamePath, "sqpack");
var game = new Lumina.GameData(Directory.Exists(sqpack) ? sqpack : gamePath, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
var summary = TextureExporter.Run(
    sources, outDir, path => game.FileExists(path) ? game.GetFile<FileResource>(path)!.Data : null, Console.Error.WriteLine);
Console.WriteLine($"{summary.Exported} exported, {summary.Unchanged} unchanged, {summary.Removed} removed, {summary.Failed} skipped");
return summary.Failed == 0 ? 0 : 1;

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}
