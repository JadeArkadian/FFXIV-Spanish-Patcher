using System.Buffers.Binary;
using FFXIVSpanishPatcher.Pipeline;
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
        new(3, new(7, 8, 90, 10), new(7, 8, 95, 10), Component: RowId),
    ];

    /// <summary>The second component, after one with a node of the same id.</summary>
    private const uint RowId = 1002;

    [Fact]
    public void Moves_the_nodes_and_leaves_them_as_they_were()
    {
        var original = Uld(null, (1, new(0, 0, 500, 600)), (2, Moves[0].From), (3, Moves[1].From));
        var uld = original.ToArray();

        Assert.True(UldLayouts.Apply(uld, Moves));
        Assert.Equal(Uld(Moves[2].To, (1, new(0, 0, 500, 600)), (2, Moves[0].To), (3, Moves[1].To)), uld);

        Assert.True(UldLayouts.Apply(uld, Moves, back: true));
        Assert.Equal(original, uld);
    }

    [Fact]
    public void Writes_nothing_when_a_node_is_missing_or_elsewhere()
    {
        foreach (var original in new[]
        {
            Uld(null, (2, Moves[0].From)),
            Uld(null, (2, Moves[0].From), (3, new(1, 0, 50, 18))),
            Uld(new(0, 0, 90, 10), (2, Moves[0].From), (3, Moves[1].From)),
        })
        {
            var uld = original.ToArray();
            Assert.False(UldLayouts.Apply(uld, Moves));
            Assert.Equal(original, uld);
        }
    }

    [Fact]
    public void Survives_a_file_cut_short_or_of_another_kind()
    {
        var uld = Uld(null, (2, Moves[0].From), (3, Moves[1].From));
        for (var length = 0; length < uld.Length - 60; length++)
        {
            Assert.False(UldLayouts.Apply(uld.AsSpan(0, length), Moves));
        }

        uld[0] = 0;
        Assert.False(UldLayouts.Apply(uld, Moves));
    }

    [Fact]
    public void The_layouts_the_plugin_carries_can_be_read()
        => Assert.All(UldLayouts.Load(), layout => Assert.NotEmpty(layout.Value));

    /// <summary>Opt-in: needs a local game (FFXIV_GAME_DIR). After a patch it names the windows to measure again.</summary>
    [Fact]
    public void Every_layout_matches_the_installed_game()
    {
        var gamePath = Environment.GetEnvironmentVariable("FFXIV_GAME_DIR");
        Assert.SkipWhen(gamePath is null, "FFXIV_GAME_DIR is not set");
        var game = GameLocator.Open(gamePath);
        Assert.Empty(UldLayouts.Load().Where(layout => !UldLayouts.Apply(game.GetFile<FileResource>(layout.Key)!.Data.ToArray(), layout.Value)).Select(layout => layout.Key));

        // FFXIVClientStructs' signatures for AtkUldManager.SetupFromULDResourceHandle and
        // DuplicateComponentNode, which the plugin gets from Dalamud.
        var code = File.ReadAllBytes(Path.Combine(gamePath!, "ffxiv_dx11.exe"));
        Assert.NotNull(GameCode.FindOnce(code, "E8 ?? ?? ?? ?? F6 83 ?? ?? ?? ?? ?? 75 17"));
        Assert.NotNull(GameCode.FindOnce(code, "E8 ?? ?? ?? ?? 40 38 7D 2C"));
    }

    /// <summary>A made-up .uld with two components of one node, the second one's at <paramref name="row"/>, and one widget with these nodes.</summary>
    private static byte[] Uld(NodeBox? row, params (uint Id, NodeBox Box)[] nodes)
    {
        const int components = 16, componentList = components + 36, component = 32 + 112;
        const int window = componentList + 16 + 2 * component, list = window + 36, first = list + 32;
        var uld = new byte[first + 88 * nodes.Length + 24];
        "uldh0100"u8.CopyTo(uld);
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(8), components);
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(12), window);
        "atkh0100"u8.CopyTo(uld.AsSpan(components));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(components + 16), componentList - components);
        "cohd0100"u8.CopyTo(uld.AsSpan(componentList));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(componentList + 8), 2);
        for (var i = 0; i < 2; i++)
        {
            var header = uld.AsSpan(componentList + 16 + i * component);
            BinaryPrimitives.WriteUInt32LittleEndian(header, 1001 + (uint)i);
            BinaryPrimitives.WriteInt32LittleEndian(header[8..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(header[12..], component);
            BinaryPrimitives.WriteUInt16LittleEndian(header[14..], 32);
            WriteNode(header[32..], 3, i == 0 ? new(1, 1, 1, 1) : row ?? Moves[2].From, 112);
        }

        "atkh0100"u8.CopyTo(uld.AsSpan(window));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(window + 24), list - window);
        "wdhd0100"u8.CopyTo(uld.AsSpan(list));
        BinaryPrimitives.WriteInt32LittleEndian(uld.AsSpan(list + 8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(uld.AsSpan(first - 4), (ushort)nodes.Length);
        for (var i = 0; i < nodes.Length; i++)
        {
            WriteNode(uld.AsSpan(first + 88 * i), nodes[i].Id, nodes[i].Box, (ushort)(i == nodes.Length - 1 ? 112 : 88));
        }

        return uld;
    }

    private static void WriteNode(Span<byte> node, uint id, NodeBox box, ushort size)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(node, id);
        BinaryPrimitives.WriteUInt16LittleEndian(node[24..], size);
        BinaryPrimitives.WriteInt16LittleEndian(node[44..], box.X);
        BinaryPrimitives.WriteInt16LittleEndian(node[46..], box.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(node[48..], box.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(node[50..], box.Height);
    }
}
