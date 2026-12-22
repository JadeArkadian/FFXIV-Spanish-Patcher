using System.Buffers.Binary;
using Dalamud.Plugin.Services;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Everything the plugin reads from the game's code that FFXIVClientStructs does not give: the
/// functions it finds by signature and the layouts it reads from their instructions. After a patch,
/// the installed-game test checks all of it against the new executable without starting the game.
/// Addresses and their meaning are documented in docs/evolucion-plugin-directo/MECANISMO.md.
/// </summary>
internal static class GameCode
{
    // Field offsets inside the code are wildcards: a patch that moves a field still finds the function.
    public const string StoreTable = "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 44 8B 49 ?? 33 C0 49 8B F0 48 8B FA";
    public const string StoreRing = "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 20 48 8B 59 ?? 48 8D 41 ?? 45 33 F6";
    public const string Clear = "40 56 48 83 EC 20 0F B6 01";
    public const string Macro = "48 89 5C 24 08 4C 89 4C 24 20 4C 89 44 24 18 55 56 57 41 54 41 55 41 56 41 57 48 83 EC 30 0F B6 02";

    public const string ObjectName = "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 20 8B D9 41 8B E9 48 8B 0D ?? ?? ?? ?? 45 8B F0 8B F2 E8";

    // ExcelModule's lookup of the n-th loaded sheet: «lea r10,[rcx+lists] / xor ecx,ecx / lea r8,[r10+count]».
    public const string SheetList = "4C 8D 91 ?? ?? ?? ?? 33 C9 4D 8D 42 ??";

    // TextureResourceHandle's constructor storing its vtable: «call base ctor / and [rbx+0x100],... /
    // lea rax,[vtable] / mov [rbx],rax». The vtable is not in FFXIVClientStructs.
    public const string TextureHandleTable = "48 89 44 24 20 E8 ?? ?? ?? ?? 81 A3 00 01 00 00 00 00 00 F8 48 8D 05 ?? ?? ?? ?? 48 89 03";

    /// <summary>Where <see cref="TextureHandleTable"/>'s «lea rax,[vtable]» keeps its displacement, and the next instruction.</summary>
    public const int TextureHandleTableDisplacement = 23;

    /// <summary>The destructor in the vtable of a resource (virtual function 0).</summary>
    public const int ResourceDestructorSlot = 0;

    /// <summary>ResourceHandle.Read in the vtable (FFXIVClientStructs: virtual function 32): a texture is made here.</summary>
    public const int ResourceReadSlot = 32;

    /// <summary>ResourceHandle.Load in the vtable (FFXIVClientStructs: virtual function 33).</summary>
    public const int ResourceLoadSlot = 33;

    /// <summary>Every function above, for the check against an installed game.</summary>
    public static readonly (string Name, string Signature)[] Functions =
    [
        ("table StoreRow", StoreTable), ("ring StoreRow", StoreRing), ("ExcelRow.Clear", Clear),
        ("macro formatting", Macro), ("object name", ObjectName),
        ("loaded sheets", SheetList), ("TextureResourceHandle table", TextureHandleTable),
    ];

    // shortcut: memory FFXIVClientStructs does not map, fixed by hand; the checks where each is used
    // stop that part of the plugin when a patch moves it. Upgrade when ClientStructs maps them.

    /// <summary>RaptureAtkModule.NamePlateInfo: the id of the title shown, a Title row or <see cref="NoTitle"/>.</summary>
    public const int NamePlateTitleId = 0x248;

    /// <summary>The title id that makes the game look the title up again.</summary>
    public const ushort NoTitle = 0xFFFF;

    /// <summary>Above this a title id is no Title row: the offset moved.</summary>
    public const ushort MaxTitleId = 0x2000;

    /// <summary>AgentActionDetail's refresh flag, 0 or 1; 0x69 is the next field ClientStructs knows.</summary>
    public const int ActionDetailRefresh = 0x68;

    /// <summary>
    /// Virtual functions of the allocator ExcelRow.Clear frees rows with: allocate (size, 0) and free.
    /// Clear's own «call [rax+10h]» is the free.
    /// </summary>
    public const int AllocateSlot = 1;

    public const int FreeSlot = 2;

    /// <summary>How many bytes from a function's start its layout is read from.</summary>
    public const int Window = 0x100;

#if DEBUG
    /// <summary>Debug builds only: the checks named in ConfigDirectory/faults.txt fail on purpose.</summary>
    internal static IReadOnlySet<string> Faults { get; set; } = new HashSet<string>();

    internal static bool Fault(string name) => Faults.Contains(name);
#else
    internal static bool Fault(string name) => false;
#endif

    public static nint Single(ISigScanner scanner, string signature, string name)
        => !Fault(name) && scanner.ScanAllText(signature) is [var address]
            ? address
            : throw new InvalidOperationException($"No single match for {name}.");

    /// <summary>
    /// Where the table resolver keeps its pages and rows. Not in FFXIVClientStructs: read from the
    /// code of its own StoreRow, so a patch that moves them is followed. Each slot is five pointers
    /// («lea rcx,[rax+rax*4]» then «[rax+rcx*8]», both part of the patterns), the descriptor some
    /// pointers in and the row one pointer in.
    /// </summary>
    internal readonly record struct TableLayout(int Blocks, int Pages, int PageSize, int Used, int Slots, int SlotDescriptor, int SlotRow)
    {
        public const int SlotSize = 5 * 8;
    }

    /// <param name="code">The first bytes of the table's StoreRow.</param>
    internal static TableLayout? ReadTableLayout(ReadOnlySpan<byte> code)
    {
        return !Fault("TableLayout") && FindOnce(code, "44 8B 49 ??") is { } blocks                                     // mov r9d,[rcx+blocks]
            && FindOnce(code, "4C 8B 59 ??") is { } pages                                      // mov r11,[rcx+pages]
            && FindOnce(code, "48 69 D9 ?? ?? ?? ??") is { } pageSize                          // imul rbx,rcx,pageSize
            && FindOnce(code, "8B 43 ?? 48 8D 0C 80 48 8B 43 ?? 48 8D 49 ??") is { } slots    // used, slots, descriptor
            && FindOnce(code, "48 89 74 C8 ??") is { } row                                     // mov [rax+rcx*8+row],rsi
            ? new TableLayout(code[blocks + 3], code[pages + 3], BinaryPrimitives.ReadInt32LittleEndian(code[(pageSize + 3)..]),
                code[slots + 2], code[slots + 10], code[slots + 14] * 8, code[row + 4])
            : null;
    }

    /// <summary>
    /// The loaded sheets, kept by name hash in ExcelModule: <see cref="Lists"/> bytes in, as many lists
    /// as <see cref="Buckets"/> of <see cref="Stride"/> bytes each, each with its first sheet at
    /// <see cref="First"/> and its length at <see cref="Count"/>. Not in FFXIVClientStructs.
    /// </summary>
    internal readonly record struct SheetListLayout(int Lists, int Buckets, int Stride, int First, int Count);

    /// <param name="code">The first bytes of the n-th loaded sheet lookup.</param>
    internal static SheetListLayout? ReadSheetListLayout(ReadOnlySpan<byte> code)
    {
        return !Fault("SheetListLayout") && FindOnce(code, SheetList) is { } lists
            && FindOnce(code, "49 83 C0 ?? 83 F9 ??") is { } loop                              // add r8,stride / cmp ecx,buckets
            && FindOnce(code, "4E 8B 44 11 ??") is { } first                                   // mov r8,[rcx+r10+first]
            ? new SheetListLayout(BinaryPrimitives.ReadInt32LittleEndian(code[(lists + 3)..]), code[loop + 6], code[loop + 3],
                code[first + 4], code[lists + 12])
            : null;
    }

    /// <summary>
    /// Where ExcelRow.Clear loads the allocator it frees rows with: «mov rcx,[allocator] / mov rax,[rcx]
    /// / call [rax+10h]». Returns the offset of the load, whose last four bytes point at the allocator.
    /// </summary>
    internal static int? ReadAllocatorLoad(ReadOnlySpan<byte> clear)
        => Fault("AllocatorLoad") ? null : FindOnce(clear, "48 8B 0D ?? ?? ?? ?? 48 8B 01 FF 50 10");

    /// <summary>
    /// Where AtkUldManager.SetupText, which FFXIVClientStructs finds, calls the game's lookup of a
    /// label by TextId (TextModuleInterface::GetTextLabelByID): «movzx r8d,[node+SheetType] / mov rcx,
    /// [stage+text module] / call». Returns the callee's offset from SetupText's start.
    /// </summary>
    internal static int? ReadLabelCall(ReadOnlySpan<byte> setupText)
        => !Fault("LabelCall") && FindOnce(setupText, "44 0F B6 87 ?? ?? ?? ?? 48 8B 48 ?? E8 ?? ?? ?? ??") is { } at
            ? at + 17 + BinaryPrimitives.ReadInt32LittleEndian(setupText[(at + 13)..])
            : null;

    /// <summary>Where the only match of <paramref name="pattern"/> starts, or null when there is none or more than one.</summary>
    internal static int? FindOnce(ReadOnlySpan<byte> code, string pattern)
    {
        var bytes = pattern.Split(' ').Select(token => token == "??" ? -1 : Convert.ToInt32(token, 16)).ToArray();
        int? found = null;
        for (var i = 0; i + bytes.Length <= code.Length; i++)
        {
            var j = 0;
            while (j < bytes.Length && (bytes[j] < 0 || code[i + j] == bytes[j]))
            {
                j++;
            }

            if (j == bytes.Length)
            {
                if (found is not null)
                {
                    return null;
                }

                found = i;
            }
        }

        return found;
    }
}
