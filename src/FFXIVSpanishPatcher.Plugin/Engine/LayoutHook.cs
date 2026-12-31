using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Gives the game the .uld of a window with its nodes moved, for the windows in <see cref="UldLayouts"/>.
/// The file in memory is changed only while the game makes nodes from it: when it makes the window, and
/// when it repeats a component, such as the rows of a list. Nothing is left behind.
/// A window already open keeps its layout until it opens again.
/// </summary>
internal sealed unsafe class LayoutHook : IDisposable
{
    private delegate void SetupDelegate(AtkUldManager* manager, byte* components, byte* window);

    private delegate AtkResNode* DuplicateDelegate(AtkUldManager* manager, uint nodeId, uint count, uint firstId);

    private readonly IPluginLog _log;
    private readonly IReadOnlyDictionary<string, NodeMove[]> _layouts = UldLayouts.Load();
    private readonly Hook<SetupDelegate> _setupHook;
    private readonly Hook<DuplicateDelegate> _duplicateHook;

    /// <summary>This thread has a file changed already: a call inside another leaves it alone.</summary>
    [ThreadStatic]
    private static bool _changed;

    public LayoutHook(IGameInteropProvider interop, IPluginLog log)
    {
        _log = log;
        _setupHook = interop.HookFromAddress<SetupDelegate>((nint)AtkUldManager.Addresses.SetupFromULDResourceHandle.Value, Setup);
        try
        {
            _duplicateHook = interop.HookFromAddress<DuplicateDelegate>((nint)AtkUldManager.Addresses.DuplicateComponentNode.Value, Duplicate);
        }
        catch
        {
            _setupHook.Dispose();
            throw;
        }

        _setupHook.Enable();
        _duplicateHook.Enable();
    }

    /// <summary>Windows opened with their nodes moved.</summary>
    public int AppliedCount { get; private set; }

    /// <summary>Windows left as they were: a patch changed their layout.</summary>
    public int SkippedCount { get; private set; }

    public void Dispose()
    {
        _duplicateHook.Dispose();
        _setupHook.Dispose();
    }

    private void Setup(AtkUldManager* manager, byte* components, byte* window)
    {
        var moved = Change(manager, opening: true);
        try
        {
            _setupHook.OriginalDisposeSafe(manager, components, window);
        }
        finally
        {
            Restore(manager, moved);
        }
    }

    private AtkResNode* Duplicate(AtkUldManager* manager, uint nodeId, uint count, uint firstId)
    {
        var moved = Change(manager, opening: false);
        try
        {
            return _duplicateHook.OriginalDisposeSafe(manager, nodeId, count, firstId);
        }
        finally
        {
            Restore(manager, moved);
        }
    }

    /// <summary>Moves the nodes in the file the game is about to read; null when there is nothing to put back.</summary>
    private NodeMove[]? Change(AtkUldManager* manager, bool opening)
    {
        try
        {
            var handle = (UldResourceHandle*)manager->UldResourceHandle;
            if (_changed || handle == null || !_layouts.TryGetValue(handle->FileName.ToString(), out var moves))
            {
                return null;
            }

            var applied = UldLayouts.Apply(File(handle), moves);
            _changed = applied;
            if (opening && applied)
            {
                AppliedCount++;
                _log.Information("Layout of {Window} adjusted.", handle->FileName.ToString());
            }
            else if (opening)
            {
                SkippedCount++;
                _log.Warning("The layout of {Window} is not the expected one: left as it is.", handle->FileName.ToString());
            }

            return applied ? moves : null;
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Adjusting the layout of a window failed.");
            return null;
        }
    }

    private static void Restore(AtkUldManager* manager, NodeMove[]? moved)
    {
        if (moved is not null)
        {
            _changed = false;
            UldLayouts.Apply(File((UldResourceHandle*)manager->UldResourceHandle), moved, back: true);
        }
    }

    /// <summary>Asked as the game does: the handle's Data field is an object that owns the bytes, not the bytes.</summary>
    private static Span<byte> File(UldResourceHandle* handle)
    {
        var data = handle->GetData();
        return data == null ? default : new Span<byte>(data, checked((int)handle->GetLength()));
    }
}
