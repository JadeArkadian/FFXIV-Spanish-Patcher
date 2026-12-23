using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Resources;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>
/// Dalamud entry point. It receives Dalamud's services, builds the manager's parts and connects
/// them to Dalamud's window and command hooks; the work lives in
/// <see cref="TranslationManagerSession"/> and the drawing in <see cref="TranslationManagerWindow"/>.
/// </summary>
public sealed class Plugin : IAsyncDalamudPlugin
{
    private const string OpenCommandName = "/ffxives";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static INotificationManager NotificationManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static INamePlateGui NamePlates { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

    private readonly TranslationManagerSession _session;
    private readonly TranslationManagerWindow _window;

    public Plugin()
    {
        var dalamud = new DalamudServices(
            PluginInterface,
            DataManager,
            Log,
            CommandManager,
            Framework,
            TextureProvider,
            NotificationManager,
            SigScanner,
            Interop,
            DtrBar,
            ClientState,
            Condition,
            NamePlates,
            Objects,
            GameConfig);
        _session = new TranslationManagerSession(dalamud, new TranslationManagerNotifications(dalamud));
        _window = new TranslationManagerWindow(dalamud, _session, OpenReport);

        CommandManager.AddHandler(OpenCommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = Strings.CommandHelp,
        });
        PluginInterface.UiBuilder.Draw += _window.Draw;
        PluginInterface.UiBuilder.Draw += _window.DrawWelcome;
        PluginInterface.UiBuilder.OpenConfigUi += _window.Open;
        PluginInterface.UiBuilder.OpenMainUi += _window.Open;
    }

    private void OnCommand(string command, string arguments)
    {
        if (!TranslationReportLink.IsReportCommand(arguments))
        {
            _window.Open();
            return;
        }

        OpenReport();
    }

    private void OpenReport()
        => Util.OpenLink(TranslationReportLink.Build(
            _session.PluginVersion,
            GameVersionReader.TryRead(DataManager.GameData.DataPath.FullName),
            ClientState.TerritoryType));

    /// <summary>Checks that Dalamud-owned game data is readable without taking ownership of it.</summary>
    public Task LoadAsync(CancellationToken cancellationToken) => _session.LoadAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        PluginInterface.UiBuilder.Draw -= _window.Draw;
        PluginInterface.UiBuilder.Draw -= _window.DrawWelcome;
        PluginInterface.UiBuilder.OpenConfigUi -= _window.Open;
        PluginInterface.UiBuilder.OpenMainUi -= _window.Open;
        CommandManager.RemoveHandler(OpenCommandName);
        _window.Dispose();
        await _session.DisposeAsync().ConfigureAwait(false);
    }
}
