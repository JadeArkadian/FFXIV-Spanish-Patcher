using Lumina;
using Lumina.Data;

namespace XivSpanish.TextureBuilder;

/// <summary>
/// Exports the .psd texture sources versioned in FFXIV-Spanish to compressed game textures:
/// <c>export --upstream DIR --game DIR --out DIR</c>. A source at
/// <c>data/textures/psd/ui/icon/124000/en/124308_hr1.psd</c> becomes
/// <c>&lt;out&gt;/tex/ui/icon/124000/en/124308_hr1.tex.zst</c>; its size and header come from the game
/// texture at that path in the local install.
/// </summary>
internal static class Program
{
    private const string SourceRoot = "data/textures/psd";

    private static int Main(string[] args)
    {
        if (args.FirstOrDefault() != "export" || Option(args, "--game") is not { } gamePath || Option(args, "--out") is not { } outDir)
        {
            Console.Error.WriteLine("usage: texture-builder export --game <FFXIV game dir> --out <DIR> [--upstream <FFXIV-Spanish dir>]");
            return 2;
        }

        var sources = new DirectoryInfo(Path.Combine(Option(args, "--upstream") ?? "../FFXIV-Spanish", SourceRoot));
        if (!sources.Exists)
        {
            Console.Error.WriteLine($"Texture sources not found: {sources.FullName}");
            return 1;
        }

        var sqpack = Path.Combine(gamePath, "sqpack");
        var game = new Lumina.GameData(Directory.Exists(sqpack) ? sqpack : gamePath, new LuminaOptions { PanicOnSheetChecksumMismatch = false });
        int built = 0, failed = 0;
        long rawBytes = 0, packedBytes = 0;
        foreach (var psd in sources.EnumerateFiles("*.psd", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.Ordinal))
        {
            var gameFile = Path.ChangeExtension(Path.GetRelativePath(sources.FullName, psd.FullName), ".tex").Replace('\\', '/');
            try
            {
                if (!game.FileExists(gameFile))
                {
                    throw new InvalidDataException($"{gameFile}: no such texture in the game.");
                }

                var vanilla = game.GetFile<FileResource>(gameFile)!.Data;
                var tex = TexFile.Build(PsdComposite.Read(File.ReadAllBytes(psd.FullName)), vanilla, gameFile);
                var packed = TexFile.Compress(tex);
                var target = Path.Combine(outDir, "tex", gameFile + ".zst");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, packed);
                built++;
                rawBytes += tex.Length;
                packedBytes += packed.Length;
            }
            catch (Exception error) when (error is InvalidDataException or IOException)
            {
                failed++;
                Console.Error.WriteLine($"SKIP {error.Message}");
            }
        }

        Console.WriteLine($"{built} textures exported, {failed} skipped; {rawBytes / 1048576.0:F1} MiB as .tex, {packedBytes / 1048576.0:F1} MiB compressed");
        return failed == 0 ? 0 : 1;
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
