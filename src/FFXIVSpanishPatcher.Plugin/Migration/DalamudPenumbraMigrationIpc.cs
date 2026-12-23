using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace FFXIVSpanishPatcher.Plugin.Migration;

/// <summary>Penumbra's public IPC v5, by name. Every call may throw when Penumbra is not loaded.</summary>
internal sealed class DalamudPenumbraMigrationIpc : IPenumbraMigrationIpc, IDisposable
{
    // The option groups of the old mods: their data, in Spanish. Only mods with textures have the second.
    private const string CategoryGroup = "Categorías de traducción";
    private const string TextureGroup = "Texturas";

    // ApiCollectionType.Default: the Base collection.
    private const byte BaseCollection = 0xE0;

    private readonly ICallGateSubscriber<(int Breaking, int Features)> _apiVersion;
    private readonly ICallGateSubscriber<string> _modDirectory;
    private readonly ICallGateSubscriber<Dictionary<string, string>> _modList;
    private readonly ICallGateSubscriber<byte, (Guid Id, string Name)?> _collection;
    private readonly ICallGateSubscriber<string, string, IReadOnlyDictionary<string, (string[] Options, int Type)>?> _availableSettings;
    private readonly ICallGateSubscriber<Guid, string, string, bool, (int Result, (bool Enabled, int Priority, Dictionary<string, List<string>> Options, bool Inherited)? Settings)> _currentSettings;
    private readonly ICallGateSubscriber<string, string, int> _deleteMod;
    private readonly ICallGateSubscriber<object?> _initialized;

    public DalamudPenumbraMigrationIpc(IDalamudPluginInterface pluginInterface)
    {
        _apiVersion = pluginInterface.GetIpcSubscriber<(int Breaking, int Features)>("Penumbra.ApiVersion.V5");
        _modDirectory = pluginInterface.GetIpcSubscriber<string>("Penumbra.GetModDirectory");
        _modList = pluginInterface.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList");
        _collection = pluginInterface.GetIpcSubscriber<byte, (Guid Id, string Name)?>("Penumbra.GetCollection");
        _availableSettings = pluginInterface.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[] Options, int Type)>?>("Penumbra.GetAvailableModSettings.V5");
        _currentSettings = pluginInterface.GetIpcSubscriber<Guid, string, string, bool, (int Result, (bool Enabled, int Priority, Dictionary<string, List<string>> Options, bool Inherited)? Settings)>("Penumbra.GetCurrentModSettings.V5");
        _deleteMod = pluginInterface.GetIpcSubscriber<string, string, int>("Penumbra.DeleteMod.V5");
        _initialized = pluginInterface.GetIpcSubscriber<object?>("Penumbra.Initialized");
        _initialized.Subscribe(OnInitialized);
    }

    public event Action? Initialized;

    public bool Available
    {
        get
        {
            try
            {
                return _apiVersion.InvokeFunc().Breaking == 5;
            }
            catch (IpcNotReadyError)
            {
                return false;
            }
        }
    }

    public string? ModDirectory() => _modDirectory.InvokeFunc();

    public IReadOnlyDictionary<string, string> Mods() => _modList.InvokeFunc();

    public CategoryOptions? Categories(string modDirectory)
    {
        if (_availableSettings.InvokeFunc(modDirectory, string.Empty) is not { } available
            || _collection.InvokeFunc(BaseCollection) is not { } collection)
        {
            return null;
        }

        // Effective settings, inheritance included; 0 is Success.
        var (result, settings) = _currentSettings.InvokeFunc(collection.Id, modDirectory, string.Empty, false);
        if (result != 0 || settings is not { } current)
        {
            return null;
        }

        return OptionsOf(available, current.Options);
    }

    internal static CategoryOptions? OptionsOf(
        IReadOnlyDictionary<string, (string[] Options, int Type)> available, IReadOnlyDictionary<string, List<string>> enabled)
        => available.TryGetValue(CategoryGroup, out var categories)
            ? new CategoryOptions(
                [.. categories.Options, .. available.GetValueOrDefault(TextureGroup).Options ?? []],
                [.. enabled.GetValueOrDefault(CategoryGroup) ?? [], .. enabled.GetValueOrDefault(TextureGroup) ?? []])
            : null;

    // 0 is Success.
    public bool DeleteMod(string modDirectory, string modName) => _deleteMod.InvokeFunc(modDirectory, modName) == 0;

    public void Dispose() => _initialized.Unsubscribe(OnInitialized);

    private void OnInitialized() => Initialized?.Invoke();
}
