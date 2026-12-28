using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Common.Component.Excel;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>Reads a game string through a pointer that may already point to freed memory.</summary>
internal static unsafe partial class SafeMemory
{
    private const uint Committed = 0x1000;
    private const uint ReadableAccess = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
    private const uint Guard = 0x100;

    // The user-mode range of a Windows x64 process.
    private const long LowestAddress = 0x10000;
    private const long HighestAddress = 0x7FFF_FFFF_FFFF;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint VirtualQuery(nint address, out MemoryInfo info, nint length);

    // Readable regions already queried on this thread: a query costs tens of microseconds under Wine,
    // and a walk over every loaded row makes thousands. Valid until Forget, called once per frame;
    // other threads see the call through the generation.
    [ThreadStatic]
    private static List<(nint Start, nint End)>? _regions;

    [ThreadStatic]
    private static int _regionsGeneration;

    private static int _generation;

    /// <summary>Forgets, on every thread, the regions known readable, which the game may since have freed.</summary>
    public static void Forget() => Interlocked.Increment(ref _generation);

    /// <summary>Whether <paramref name="size"/> bytes at <paramref name="address"/> are committed and readable.</summary>
    public static bool Readable(nint address, int size)
    {
        // User-mode addresses only; a bad offset tends to give a small number or a non-canonical one.
        if (address < LowestAddress || address > HighestAddress - size)
        {
            return false;
        }

        var at = address;
        while (at < address + size)
        {
            if (ReadableRegionEnd(at) is not { } end)
            {
                return false;
            }

            at = end;
        }

        return true;
    }

    /// <summary>The end of the readable region holding <paramref name="address"/>, or null when it is not readable.</summary>
    private static nint? ReadableRegionEnd(nint address)
    {
        var regions = _regions ??= [];
        var generation = Volatile.Read(ref _generation);
        if (_regionsGeneration != generation)
        {
            regions.Clear();
            _regionsGeneration = generation;
        }

        foreach (var (start, end) in regions)
        {
            if (address >= start && address < end)
            {
                return end;
            }
        }

        if (VirtualQuery(address, out var info, sizeof(MemoryInfo)) == 0
            || info.State != Committed || (info.Protect & ReadableAccess) == 0 || (info.Protect & Guard) != 0)
        {
            return null;
        }

        if (regions.Count >= 64)
        {
            regions.RemoveAt(0);
        }

        regions.Add((info.BaseAddress, info.BaseAddress + info.RegionSize));
        return info.BaseAddress + info.RegionSize;
    }

    /// <summary>
    /// Whether this looks like an Excel sheet: readable, with a short ASCII name where
    /// FFXIVClientStructs puts it. Sheet names are printable ASCII («quest/000/ClsHrv001_00003»).
    /// </summary>
    public static bool IsSheet(byte* sheet)
    {
        if (!Readable((nint)sheet, sizeof(ExcelSheet)) || Text(((ExcelSheet*)sheet)->SheetNameVar.SheetNamePtr.Value, 64) is not { Length: > 0 } name)
        {
            return false;
        }

        foreach (var letter in name)
        {
            if (letter is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The NUL-terminated text at <paramref name="text"/>, or null when the memory is not readable or it is too long.</summary>
    public static byte[]? Text(byte* text, int max = 4096)
    {
        if (text == null || ReadableRegionEnd((nint)text) is not { } regionEnd)
        {
            return null;
        }

        var available = (int)Math.Min(max, (long)regionEnd - (long)text);
        var span = new ReadOnlySpan<byte>(text, available);
        var end = span.IndexOf((byte)0);
        return end < 0 ? null : span[..end].ToArray();
    }
}
