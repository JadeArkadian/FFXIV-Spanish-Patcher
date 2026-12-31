using System.Buffers.Binary;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The windows whose layout has no room for the Spanish text, and how their nodes move. The change is
/// made on the game's own .uld as it is read from memory: no game file is touched or shipped.
/// </summary>
internal static class UldLayouts
{
    // A .uld: header, then the "atkh" with the components and the one with the window. The first one has
    // a "cohd" list of components, the second a "wdhd" list of one widget; each has its nodes, one after another.
    private const int ComponentsAt = 8;
    private const int WindowAt = 12;
    private const int ComponentListAt = 16;
    private const int WidgetListAt = 24;
    private const int ListCountAt = 8;
    private const int ListHeaderSize = 16;
    private const int ComponentNodeCountAt = 8;
    private const int ComponentSizeAt = 12;
    private const int ComponentNodesAt = 14;
    private const int WidgetNodeCountAt = 12;
    private const int WidgetHeaderSize = 16;
    private const int NodeSizeAt = 24;
    private const int NodeBoxAt = 44;
    private const int NodeBoxSize = 8;

    private const string Resource = "FFXIVSpanishTranslationManager.ui-layouts.dat";

    /// <summary>
    /// The layouts the plugin carries, by the path of their .uld. They come from FFXIV-Spanish
    /// (data/ui-layouts.json) with the texts they make room for.
    /// </summary>
    public static IReadOnlyDictionary<string, NodeMove[]> Load()
    {
        using var stream = typeof(UldLayouts).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"Missing resource: {Resource}");
        return UiLayoutBlob.Read(stream);
    }

    /// <summary>
    /// Moves the nodes; <paramref name="back"/> leaves them as they were. All or none: false, and nothing
    /// written, when a node is missing or is not where the move expects it, as after a patch.
    /// </summary>
    public static bool Apply(Span<byte> uld, IReadOnlyList<NodeMove> moves, bool back = false)
    {
        var places = new int[moves.Count];
        for (var i = 0; i < places.Length; i++)
        {
            if (FindBox(uld, moves[i]) is not { } at || Read(uld[at..]) != (back ? moves[i].To : moves[i].From))
            {
                return false;
            }

            places[i] = at;
        }

        for (var i = 0; i < places.Length; i++)
        {
            Write(uld[places[i]..], back ? moves[i].From : moves[i].To);
        }

        return true;
    }

    /// <summary>Where the box of a node starts. The window is the first widget; no other is looked at.</summary>
    private static int? FindBox(ReadOnlySpan<byte> uld, NodeMove move)
    {
        if (!uld.StartsWith("uldh"u8))
        {
            return null;
        }

        var inWindow = move.Component == 0;
        if (UInt(uld, inWindow ? WindowAt : ComponentsAt) is not { } part
            || UInt(uld, part + (inWindow ? WidgetListAt : ComponentListAt)) is not { } offset
            || UInt(uld, part + offset + ListCountAt) is not { } entries
            || !uld[(int)(part + offset)..].StartsWith(inWindow ? "wdhd"u8 : "cohd"u8))
        {
            return null;
        }

        var entry = part + offset + ListHeaderSize;
        if (inWindow)
        {
            return entries > 0 && UShort(uld, entry + WidgetNodeCountAt) is { } nodes ? FindNode(uld, entry + WidgetHeaderSize, nodes, move.NodeId) : null;
        }

        for (; entries > 0 && UShort(uld, entry + ComponentNodesAt) is { } first; entries--)
        {
            if (UInt(uld, entry) == move.Component)
            {
                return FindNode(uld, entry + first, UInt(uld, entry + ComponentNodeCountAt)!.Value, move.NodeId);
            }

            entry += UShort(uld, entry + ComponentSizeAt)!.Value;
        }

        return null;
    }

    private static int? FindNode(ReadOnlySpan<byte> uld, long node, long count, uint nodeId)
    {
        for (; count > 0 && node + NodeBoxAt + NodeBoxSize <= uld.Length; count--)
        {
            if (UInt(uld, node) == nodeId)
            {
                return (int)node + NodeBoxAt;
            }

            // A node without a size would never end.
            if (UShort(uld, node + NodeSizeAt) is not ({ } size and > 0))
            {
                return null;
            }

            node += size;
        }

        return null;
    }

    private static long? UInt(ReadOnlySpan<byte> uld, long at) => at + 4 <= uld.Length ? BinaryPrimitives.ReadUInt32LittleEndian(uld[(int)at..]) : null;

    private static int? UShort(ReadOnlySpan<byte> uld, long at) => at + 2 <= uld.Length ? BinaryPrimitives.ReadUInt16LittleEndian(uld[(int)at..]) : null;

    private static NodeBox Read(ReadOnlySpan<byte> at) => new(
        BinaryPrimitives.ReadInt16LittleEndian(at), BinaryPrimitives.ReadInt16LittleEndian(at[2..]),
        BinaryPrimitives.ReadUInt16LittleEndian(at[4..]), BinaryPrimitives.ReadUInt16LittleEndian(at[6..]));

    private static void Write(Span<byte> at, NodeBox box)
    {
        BinaryPrimitives.WriteInt16LittleEndian(at, box.X);
        BinaryPrimitives.WriteInt16LittleEndian(at[2..], box.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(at[4..], box.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(at[6..], box.Height);
    }
}
