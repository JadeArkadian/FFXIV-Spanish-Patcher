using System.Buffers.Binary;
using System.Runtime.InteropServices;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;
using XivSpanish.GameData;

namespace FFXIVSpanishPatcher.Plugin.Tests.Engine;

/// <summary>Creates and frees rows the way the game does: one block per row, texts after the fixed data.</summary>
internal sealed unsafe class FakeGame : IGameHeap, IDisposable
{
    private readonly HashSet<nint> _blocks = [];

    public int LiveBlocks => _blocks.Count;

    public nint Allocate(int size)
    {
        var block = (nint)NativeMemory.Alloc((nuint)size);
        _blocks.Add(block);
        return block;
    }

    public void Free(nint block)
    {
        // Freeing twice, or something the game never allocated, is the crash this fake must catch.
        if (!_blocks.Remove(block))
        {
            throw new InvalidOperationException("Freed twice, or never allocated.");
        }

        NativeMemory.Fill((void*)block, 1, 0xDD);
        NativeMemory.Free((void*)block);
    }

    /// <summary>Same steps as ExcelRow::Parse_v3.</summary>
    public nint Load(byte[] page, uint offset, ExdLayout layout)
    {
        var info = ExdPage.TryReadRow(page, layout.FixedDataSize, 0, offset)!.Value;
        var texts = layout.StringColumnOffsets.Select(column => ExdPage.ReadNulTerminatedBytes(
            page.AsSpan(info.StringStart, info.StringLength),
            (int)BinaryPrimitives.ReadUInt32BigEndian(page.AsSpan(info.FixedStart + column)))).ToArray();
        var data = (byte*)Allocate(layout.FixedDataSize + texts.Sum(text => text.Length + 1));
        page.AsSpan(info.FixedStart, layout.FixedDataSize).CopyTo(new Span<byte>(data, layout.FixedDataSize));
        var position = layout.FixedDataSize;
        for (var i = 0; i < texts.Length; i++)
        {
            var column = layout.StringColumnOffsets[i];
            texts[i].CopyTo(new Span<byte>(data + position, texts[i].Length));
            data[position + texts[i].Length] = 0;
            *(uint*)(data + column) = (uint)(position - column) | ((uint)RowStore.GameHash(texts[i]) << 24);
            position += texts[i].Length + 1;
        }

        var row = (nint*)Allocate(16);
        row[0] = (nint)data;
        return (nint)row;
    }

    public static byte[] Read(nint row, int column)
    {
        var cell = *(byte**)row + column;
        var text = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(cell + (*(uint*)cell & 0xFFFFFF)).ToArray();
        Assert.Equal(RowStore.GameHash(text), (byte)(*(uint*)cell >> 24));
        return text;
    }

    public static nint Pointer(nint row, int column)
    {
        var cell = *(byte**)row + column;
        return (nint)(cell + (*(uint*)cell & 0xFFFFFF));
    }

    /// <summary>Same order as the hook on ExcelRow::Clear: forget first, free afterwards.</summary>
    public void Unload(nint row, RowStore rows)
    {
        rows.Forget(row);
        Free(*(nint*)row);
        Free(row);
    }

    public void Dispose()
    {
        foreach (var block in _blocks)
        {
            NativeMemory.Free((void*)block);
        }
    }
}
