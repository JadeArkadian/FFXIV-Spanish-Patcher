using System.Buffers.Binary;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>A node's place inside its parent, as a .uld keeps it.</summary>
internal readonly record struct NodeBox(short X, short Y, ushort Width, ushort Height);

/// <summary>A node of a window moved or resized so its Spanish text fits; <paramref name="From"/> is what the game ships.</summary>
internal readonly record struct NodeMove(uint NodeId, NodeBox From, NodeBox To);

/// <summary>
/// The windows whose layout has no room for the Spanish text, and how their nodes move. The change is
/// made on the game's own .uld as it is read from memory: no game file is touched or shipped.
/// </summary>
internal static class UldLayouts
{
    // A .uld: header, then the "atkh" with the components and the one with the window. The second one's
    // widget list is a "wdhd" with its count, and each widget its nodes, one after another.
    private const int ComponentsAt = 8;
    private const int WindowAt = 12;
    private const int WidgetListAt = 24;
    private const int ListHeaderSize = 16;
    private const int WidgetHeaderSize = 16;
    private const int NodeSizeAt = 24;
    private const int NodeBoxAt = 44;
    private const int NodeBoxSize = 8;

    public static readonly IReadOnlyDictionary<string, NodeMove[]> All = new Dictionary<string, NodeMove[]>(StringComparer.Ordinal)
    {
        // The squadron: «Rango del escuadrón» and «Atributos del escuadrón» do not fit side by side with
        // the member count (nodes 4 and 5) in their row, so the count goes down to the next one.
        ["ui/uld/GcArmyMemberList.uld"] =
        [
            new(7, new(18, 0, 150, 44), new(18, 0, 176, 44)),
            new(3, new(0, 0, 249, 18), new(30, 0, 290, 18)),
            new(4, new(255, 1, 62, 16), new(255, 26, 62, 16)),
            new(5, new(252, -3, 70, 22), new(252, 22, 70, 22)),
        ],
    };

    /// <summary>Where the components start, the first of the two pointers the game reads a .uld with.</summary>
    public static int? ComponentsOffset(ReadOnlySpan<byte> uld)
        => uld.Length >= WindowAt + 4 && uld.StartsWith("uldh"u8) ? BinaryPrimitives.ReadInt32LittleEndian(uld[ComponentsAt..]) : null;

    /// <summary>
    /// Moves the nodes; <paramref name="back"/> leaves them as they were. All or none: false, and nothing
    /// written, when a node is missing or is not where the move expects it, as after a patch.
    /// </summary>
    public static bool Apply(Span<byte> uld, IReadOnlyList<NodeMove> moves, bool back = false)
    {
        var places = new int[moves.Count];
        for (var i = 0; i < places.Length; i++)
        {
            if (FindBox(uld, moves[i].NodeId) is not { } at || Read(uld[at..]) != (back ? moves[i].To : moves[i].From))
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

    /// <summary>Where the box of a node of the window starts. The window is the first widget; no other is looked at.</summary>
    private static int? FindBox(ReadOnlySpan<byte> uld, uint nodeId)
    {
        if (ComponentsOffset(uld) is null)
        {
            return null;
        }

        long window = BinaryPrimitives.ReadUInt32LittleEndian(uld[WindowAt..]);
        if (window + WidgetListAt + 4 > uld.Length)
        {
            return null;
        }

        var list = window + BinaryPrimitives.ReadUInt32LittleEndian(uld[(int)(window + WidgetListAt)..]);
        var node = list + ListHeaderSize + WidgetHeaderSize;
        if (node > uld.Length || !uld[(int)list..].StartsWith("wdhd"u8))
        {
            return null;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(uld[(int)(node - 4)..]);
        for (; count > 0 && node + NodeBoxAt + NodeBoxSize <= uld.Length; count--)
        {
            var header = uld[(int)node..];
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) == nodeId)
            {
                return (int)node + NodeBoxAt;
            }

            node += BinaryPrimitives.ReadUInt16LittleEndian(header[NodeSizeAt..]);
        }

        return null;
    }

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
