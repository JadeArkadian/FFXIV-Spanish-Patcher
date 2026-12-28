using System.Runtime.InteropServices;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The text each node was last given through SetText, before the node wrapped or shortened it. Main
/// thread only, like SetText.
/// </summary>
internal sealed unsafe class GivenTexts
{
    private const int Capacity = 16384;

    /// <param name="Pointer">Where the text was: a cell, when it came from a row.</param>
    /// <param name="Shown">Hash of what the node showed right after, to tell when it was changed some other way.</param>
    internal readonly record struct Given(nint Pointer, uint Hash, byte[] Text, uint Shown);

    private readonly Dictionary<nint, Given> _byNode = [];

    public int Count => _byNode.Count;

    public void Seen(nint node, byte* text, ReadOnlySpan<byte> shown)
    {
        var given = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text);
        var hash = RowStore.Hash(given);
        var shownHash = RowStore.Hash(shown);
        if (_byNode.TryGetValue(node, out var known) && known.Hash == hash && known.Text.AsSpan().SequenceEqual(given))
        {
            _byNode[node] = known with { Pointer = (nint)text, Shown = shownHash };
            return;
        }

        // shortcut: forgets every node when full, nodes of the windows open then fall back to their shown text.
        if (_byNode.Count >= Capacity)
        {
            _byNode.Clear();
        }

        _byNode[node] = new Given((nint)text, hash, given.ToArray(), shownHash);
    }

    /// <summary>What the node was given, if it still shows what it showed then.</summary>
    public Given? For(nint node, ReadOnlySpan<byte> shown)
        => _byNode.TryGetValue(node, out var given) && given.Shown == RowStore.Hash(shown) ? given : null;
}
