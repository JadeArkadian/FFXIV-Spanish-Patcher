using System.Buffers.Binary;
using FFXIVSpanishPatcher.Plugin.Engine;
using Lumina.Data;
using XivSpanish.GameData;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

public sealed class UldLayoutsTests
{
    private static readonly NodeMove[] Moves =
    [
        new(2, new(5, -3, 100, 20), new(30, 22, 140, 20)),
        new(3, new(0, 0, 50, 18), new(0, 0, 60, 18)),
    ];

    [Fact]
    public void Moves_the_nodes_and_leaves_them_as_they_were()
    {
        var original = Uld((1, new(0, 0, 500, 600)), (2, Moves[0].From), (3, Moves[1].From));
        var uld = original.ToArray();

        Assert.True(UldLayouts.Apply(uld, Moves));
        Assert.Equal(Uld((1, new(0, 0, 500, 600)), (2, Moves[0].To), (3, Moves[1].To)), uld);

        Assert.True(UldLayouts.Apply(uld, Moves, back: true));
        Assert.Equal(original, uld);
    }

    [Fact]
    public void Writes_nothing_when_a_node_is_missing_or_elsewhere()
    {
        foreach (var original in new[] { Uld((2, Moves[0].From)), Uld((2, Moves[0].From), (3, new(1, 0, 50, 18))) })
        {
            var uld = original.ToArray();
            Assert.False(UldLayouts.Apply(uld, Moves));
            Assert.Equal(original, uld);
        }
    }

    [Fact]
    public void Survives_a_file_cut_short_or_of_another_kind()
    {
        var uld = Uld((2, Moves[0].From), (3, Moves[1].From));
        for (var length = 0; length < uld.Length - 60; length++)
        {
            Assert.False(UldLayouts.Apply(uld.AsSpan(0, length), Moves));
        }

        uld[0] = 0;
        Assert.False(UldLayouts.Apply(uld, Moves));
    }

    /// <summary>Opt-in: needs a local game (FFXIV_GAME_DIR). After a patch it names the windows to measure again.</summary>
    [Fact]
    public void Every_layout_matches_the_installed_game()
    {
        var gamePath = Environment.GetEnvironmentVariable("FFXIV_GAME_DIR");
        Assert.SkipWhen(gamePath is null, "FFXIV_GAME_DIR is not set");
        var game = GameLocator.Open(gamePath);
        Assert.Empty(UldLayouts.All.Where(layout => !UldLayouts.Apply(game.GetFile<FileResource>(layout.Key)!.Data.ToArray(), layout.Value)).Select(layout => layout.Key));

        // FFXIVClientStructs' signature for AtkUldManager.SetupFromULDResourceHandle, which the plugin gets from Dalamud.
        var code = File.ReadAllBytes(Path.Combine(gamePath!, "ffxiv_dx11.exe"));
        Assert.NotNull(GameCode.FindOnce(code, "E8 ?? ?? ?? ?? F6 83 ?? ?? ?? ?? ?? 75 17"));
    }

    /// <summary>A made-up .uld with one widget and these nodes, 88 bytes each and the last one longer.</summary>
    private static byte[] Uld(params (uint Id, NodeBox Box)[] nodes)
    {
        const int window = 32, list = window + 36, first = list + 32;
        var uld = new byte[first + 88 * nodes.Length + 24];
        "uldh0100"u8.CopyTo(uld);
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(8), 16);
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(12), window);
        "atkh0100"u8.CopyTo(uld.AsSpan(window));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(window + 24), list - window);
        "wdhd0100"u8.CopyTo(uld.AsSpan(list));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(list + 8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(uld.AsSpan(first - 4), (ushort)nodes.Length);
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = uld.AsSpan(first + 88 * i);
            var (id, box) = nodes[i];
            BinaryPrimitives.WriteUInt32LittleEndian(node, id);
            BinaryPrimitives.WriteUInt16LittleEndian(node[24..], (ushort)(i == nodes.Length - 1 ? 112 : 88));
            BinaryPrimitives.WriteInt16LittleEndian(node[44..], box.X);
            BinaryPrimitives.WriteInt16LittleEndian(node[46..], box.Y);
            BinaryPrimitives.WriteUInt16LittleEndian(node[48..], box.Width);
            BinaryPrimitives.WriteUInt16LittleEndian(node[50..], box.Height);
        }

        return uld;
    }
}
