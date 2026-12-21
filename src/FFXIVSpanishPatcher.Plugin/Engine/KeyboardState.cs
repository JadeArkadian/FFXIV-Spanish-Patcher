using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>The raw state of the key that shows the original, read once per frame.</summary>
internal static partial class KeyboardState
{
    public static bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>A key held while the game is in the background belongs to another window.</summary>
    public static unsafe bool GameFocused()
    {
        var framework = Framework.Instance();
        return framework != null && !framework->WindowInactive;
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);
}
