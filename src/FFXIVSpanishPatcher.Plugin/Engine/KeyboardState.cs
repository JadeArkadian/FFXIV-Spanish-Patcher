using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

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

    /// <summary>The player is writing in the game itself, such as in the chat. If a patch hides this, the key still works.</summary>
    public static unsafe bool TypingInGame()
    {
        var module = RaptureAtkModule.Instance();
        return module != null && AtkModule.Addresses.IsTextInputActive.Value != 0 && module->IsTextInputActive();
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);
}
