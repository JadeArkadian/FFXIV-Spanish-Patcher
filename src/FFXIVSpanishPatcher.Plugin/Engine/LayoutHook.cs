using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Gives the game the .uld of a window with its nodes moved, for the windows in <see cref="UldLayouts"/>.
/// The file in memory is changed only while the game makes the window from it, so nothing is left behind.
/// A window already open keeps its layout until it opens again.
/// </summary>
internal sealed unsafe class LayoutHook : IDisposable
{
    private delegate void SetupDelegate(AtkUldManager* manager, byte* components, byte* window);

    private readonly IPluginLog _log;
    private readonly Hook<SetupDelegate> _hook;

    public LayoutHook(IGameInteropProvider interop, IPluginLog log)
    {
        _log = log;
        _hook = interop.HookFromAddress<SetupDelegate>((nint)AtkUldManager.Addresses.SetupFromULDResourceHandle.Value, Setup);
        _hook.Enable();
    }

    /// <summary>Windows opened with their nodes moved.</summary>
    public int AppliedCount { get; private set; }

    /// <summary>Windows left as they were: a patch changed their layout.</summary>
    public int SkippedCount { get; private set; }

    public void Dispose() => _hook.Dispose();

    private void Setup(AtkUldManager* manager, byte* components, byte* window)
    {
        NodeMove[]? moved = null;
        Span<byte> uld = default;
        try
        {
            var handle = (UldResourceHandle*)manager->UldResourceHandle;
            if (handle != null && UldLayouts.All.TryGetValue(handle->FileName.ToString(), out var moves))
            {
                // Asked as the game does: the handle's Data field is an object that owns the bytes, not the bytes.
                var data = handle->GetData();
                uld = data == null ? default : new Span<byte>(data, checked((int)handle->GetLength()));

                // The pointers the game reads with must be into this very file.
                var known = UldLayouts.ComponentsOffset(uld) is { } offset && data + offset == components;
                if (known && UldLayouts.Apply(uld, moves))
                {
                    moved = moves;
                    AppliedCount++;
                    _log.Information("Layout of {Window} adjusted.", handle->FileName.ToString());
                }
                else
                {
                    SkippedCount++;
                    _log.Warning("The layout of {Window} is left as it is: {Reason}.", handle->FileName.ToString(), known ? "its nodes are not where expected" : "its file is not where the game reads it");
                }
            }
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Adjusting the layout of a window failed.");
        }

        try
        {
            _hook.OriginalDisposeSafe(manager, components, window);
        }
        finally
        {
            if (moved is not null)
            {
                UldLayouts.Apply(uld, moved, back: true);
            }
        }
    }
}
