using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZstdSharp;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>A node's place inside its parent, as a .uld keeps it.</summary>
public readonly record struct NodeBox(short X, short Y, ushort Width, ushort Height);

/// <summary>
/// A node moved or resized so its Spanish text fits; <paramref name="From"/> is what the game ships.
/// The node is the window's own, or one of the component with that id, such as the row of a list.
/// </summary>
public readonly record struct NodeMove(uint NodeId, NodeBox From, NodeBox To, uint Component = 0);

/// <summary>
/// <c>ui-layouts.dat</c>, the window layouts the plugin embeds: a magic, the window count and, per
/// window, the path of its .uld and its moves, all Zstandard-compressed. FFXIV-Spanish keeps them as
/// JSON (<c>data/ui-layouts.json</c>), with notes that stay there.
/// </summary>
public static class UiLayoutBlob
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static ReadOnlySpan<byte> Magic => "XSL1"u8;

    /// <summary>The JSON of FFXIV-Spanish. Throws when anything is missing: a node half read would be moved wrong.</summary>
    public static IReadOnlyDictionary<string, NodeMove[]> ReadJson(Stream json)
        => JsonSerializer.Deserialize<LayoutEntry[]>(json, Options)!.ToDictionary(
            layout => layout.Path,
            layout => layout.Moves.Select(move => new NodeMove(move.Node, Box(move.From), Box(move.To), move.Component)).ToArray(),
            StringComparer.Ordinal);

    public static byte[] Write(IReadOnlyDictionary<string, NodeMove[]> layouts)
    {
        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.UTF8);
        writer.Write(Magic);
        writer.Write(layouts.Count);
        foreach (var (path, moves) in layouts)
        {
            writer.Write(path);
            writer.Write(moves.Length);
            foreach (var move in moves)
            {
                writer.Write(move.Component);
                writer.Write(move.NodeId);
                WriteBox(writer, move.From);
                WriteBox(writer, move.To);
            }
        }

        writer.Flush();
        using var compressor = new Compressor(level: 19);
        return compressor.Wrap(payload.ToArray()).ToArray();
    }

    public static IReadOnlyDictionary<string, NodeMove[]> Read(Stream compressed)
    {
        using var zstandard = new DecompressionStream(compressed);
        using var reader = new BinaryReader(zstandard, Encoding.UTF8);
        if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
        {
            throw new InvalidDataException("The window layouts are not in the expected format.");
        }

        var layouts = new Dictionary<string, NodeMove[]>(StringComparer.Ordinal);
        for (var windows = reader.ReadInt32(); windows > 0; windows--)
        {
            var path = reader.ReadString();
            var moves = new List<NodeMove>();
            for (var count = reader.ReadInt32(); count > 0; count--)
            {
                var component = reader.ReadUInt32();
                moves.Add(new NodeMove(reader.ReadUInt32(), ReadBox(reader), ReadBox(reader), component));
            }

            layouts.Add(path, [.. moves]);
        }

        return layouts;
    }

    private static void WriteBox(BinaryWriter writer, NodeBox box)
    {
        writer.Write(box.X);
        writer.Write(box.Y);
        writer.Write(box.Width);
        writer.Write(box.Height);
    }

    private static NodeBox ReadBox(BinaryReader reader) => new(reader.ReadInt16(), reader.ReadInt16(), reader.ReadUInt16(), reader.ReadUInt16());

    private static NodeBox Box(int[] box) => box is [var x, var y, var width, var height]
        ? new(checked((short)x), checked((short)y), checked((ushort)width), checked((ushort)height))
        : throw new JsonException("A box is [x, y, width, height].");

    private sealed record LayoutEntry([property: JsonRequired] string Path, [property: JsonRequired] MoveEntry[] Moves);

    private sealed record MoveEntry([property: JsonRequired] uint Node, [property: JsonRequired] int[] From, [property: JsonRequired] int[] To, uint Component = 0);
}
