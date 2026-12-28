using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

/// <summary>Opt-in: needs a local game (FFXIV_GAME_DIR).</summary>
public sealed class InstalledGameTests
{
    /// <summary>The cache carries exactly what the pipeline changes, in every row of every page.</summary>
    [Fact]
    public void Every_page_of_the_mod_survives_load_switch_and_unload()
    {
        var gamePath = Environment.GetEnvironmentVariable("FFXIV_GAME_DIR");
        Assert.SkipWhen(gamePath is null, "FFXIV_GAME_DIR is not set");
        var directory = Directory.CreateTempSubdirectory("directo-real-").FullName;
        try
        {
            var source = TextCache.BuildTree(GameLocator.Open(gamePath), directory, CancellationToken.None);
            var tree = Path.Combine(directory, "tree");
            var cache = Path.Combine(directory, "texts.bin");
            SpanishTextFile.Build(tree, source, "real", cache);

            using var texts = new SpanishTextFile(cache);
            using var game = new FakeGame();
            var rows = new RowStore(game);
            var all = new List<(nint Row, uint Id, byte[] English, uint At, byte[] Spanish, uint SpanishAt, ExdLayout Layout)>();
            foreach (var path in Directory.EnumerateFiles(tree, "*.exd", SearchOption.AllDirectories))
            {
                var relative = path.Replace('\\', '/');
                relative = relative[(relative.IndexOf("/exd/", StringComparison.Ordinal) + 1)..];
                var stem = relative["exd/".Length..^".exd".Length];
                stem = stem.EndsWith("_en", StringComparison.Ordinal) ? stem[..^3] : stem;
                var name = stem[..stem.LastIndexOf('_')].ToLowerInvariant();
                var layout = source.ReadStringLayout(name)!.Value;
                var columns = layout.StringColumnOffsets.Select(column => (ushort)column).ToArray();
                var english = source.ReadBaseExd(relative)!;
                var spanish = File.ReadAllBytes(path);
                var spanishAt = Enumerable.Range(0, ExdPage.ReadRowCount(spanish)).Select(i => ExdPage.ReadIndexEntry(spanish, i)).ToDictionary(entry => entry.RowId, entry => entry.Offset);
                var sheet = texts.Find(name);
                for (var i = 0; i < ExdPage.ReadRowCount(english); i++)
                {
                    var (id, offset) = ExdPage.ReadIndexEntry(english, i);
                    if (ExdPage.TryReadRow(english, layout.FixedDataSize, id, offset) is not { IsSupported: true })
                    {
                        continue;
                    }

                    var row = game.Load(english, offset, layout);
                    if (sheet is not null && sheet.TryGet(id, out var cells))
                    {
                        rows.Adopt(row, layout.FixedDataSize, columns, sheet, cells, releaseOld: true);
                    }

                    all.Add((row, id, english, offset, spanish, spanishAt[id], layout));
                }
            }

            Assert.Equal(texts.CellCount, rows.CellCount);
            Check(spanish: true);
            rows.Show(original: true);
            Check(spanish: false);
            rows.Show(original: false);
            Check(spanish: true);
            foreach (var item in all)
            {
                game.Unload(item.Row, rows);
            }

            Assert.Equal((0, 0, 0), (game.LiveBlocks, rows.RowCount, rows.CellCount));

            void Check(bool spanish)
            {
                foreach (var item in all)
                {
                    var page = spanish ? item.Spanish : item.English;
                    var info = ExdPage.TryReadRow(page, item.Layout.FixedDataSize, item.Id, spanish ? item.SpanishAt : item.At)!.Value;
                    foreach (var column in item.Layout.StringColumnOffsets)
                    {
                        var expected = ExdPage.NulTerminatedSpan(
                            page.AsSpan(info.StringStart, info.StringLength),
                            (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(info.FixedStart + column)));
                        if (!expected.SequenceEqual(FakeGame.Read(item.Row, column)))
                        {
                            Assert.Fail($"Row {item.Id}, column {column}");
                        }
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
