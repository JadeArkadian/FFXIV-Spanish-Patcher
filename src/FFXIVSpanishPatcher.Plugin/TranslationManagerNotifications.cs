using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Textures;
using Dalamud.Interface;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>
/// Dalamud notifications raised while the window may be closed. Each one asks the user to do
/// something, so none expires or hides with the game UI: it stays until clicked or dismissed.
/// Clicking one opens the plugin installer.
/// </summary>
internal sealed class TranslationManagerNotifications(DalamudServices dalamud)
{
    private IActiveNotification? _pluginUpdate;

    public void DismissPluginUpdate()
    {
        _pluginUpdate?.DismissNow();
        _pluginUpdate = null;
    }

    /// <summary>Raised once per load, at startup. Clicking it goes straight to the update.</summary>
    public void ShowPluginUpdate(Version installed, Version published)
    {
        _pluginUpdate?.DismissNow();
        _pluginUpdate = Show(
            "Nueva versión disponible",
            $"Hay una versión nueva del gestor de traducción: {PluginUpdateCheck.Display(published)} "
            + $"(tienes la {PluginUpdateCheck.Display(installed)}). Haz clic aquí para actualizarla.",
            NotificationType.Warning,
            () => dalamud.PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.UpdateablePlugins));
    }

    private IActiveNotification Show(string title, string content, NotificationType type, Action onClick)
    {
        var notification = dalamud.NotificationManager.AddNotification(new Notification
        {
            Title = title,
            Content = content,
            Type = type,
            Icon = new CrystalNotificationIcon(dalamud.TextureProvider.GetFromManifestResource(
                typeof(Plugin).Assembly,
                "FFXIVSpanishTranslationManager.logo-git.png")),
            InitialDuration = TimeSpan.MaxValue,
            // The update notice appears over the opening screens, where the game UI counts as hidden.
            RespectUiHidden = false,
        });
        notification.Click += _ =>
        {
            onClick();
            notification.DismissNow();
        };
        return notification;
    }

    private sealed class CrystalNotificationIcon(ISharedImmediateTexture texture) : INotificationIcon
    {
        private static readonly Vector2 CrystalUvMin = new(108f / 512f, 21f / 512f);
        private static readonly Vector2 CrystalUvMax = new(416f / 512f, 329f / 512f);

        public bool DrawIcon(Vector2 minCoord, Vector2 maxCoord, Vector4 color)
        {
            var wrap = texture.GetWrapOrEmpty();
            if (wrap.Handle == nint.Zero)
            {
                return false;
            }

            ImGui.GetWindowDrawList().AddImage(
                wrap.Handle,
                minCoord,
                maxCoord,
                CrystalUvMin,
                CrystalUvMax,
                uint.MaxValue);
            return true;
        }
    }
}
