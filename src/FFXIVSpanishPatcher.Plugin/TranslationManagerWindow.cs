using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using FFXIVSpanishPatcher.Plugin.Resources;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>
/// The manager's ImGui window. It shows the session's state and forwards the user's clicks to it;
/// it performs no filesystem or game work itself.
/// </summary>
/// <remarks>
/// Layout rule: nothing has a hand-picked height. The window sizes itself to its content and every
/// card wraps exactly what it holds, so the window is as large as it needs and no larger, at any
/// interface scale.
/// </remarks>
internal sealed partial class TranslationManagerWindow : IDisposable
{
    private static readonly Vector4 Night = new(0.027f, 0.063f, 0.118f, 0.98f);
    private static readonly Vector4 Surface = new(0.055f, 0.114f, 0.190f, 1f);
    private static readonly Vector4 SurfaceRaised = new(0.075f, 0.145f, 0.235f, 1f);
    private static readonly Vector4 Line = new(0.157f, 0.267f, 0.396f, 1f);

    // The desktop patcher's surfaces, top to bottom: Panel, PanelElevated and PrimaryGradient.
    private static readonly Vector4 PanelTop = new(0.067f, 0.114f, 0.188f, 1f);
    private static readonly Vector4 PanelBottom = new(0.043f, 0.090f, 0.157f, 1f);
    private static readonly Vector4 PanelRaisedTop = new(0.078f, 0.141f, 0.227f, 1f);
    private static readonly Vector4 PanelRaisedBottom = new(0.055f, 0.102f, 0.176f, 1f);
    private static readonly Vector4 PrimaryTop = new(0.275f, 0.600f, 1f, 1f);
    private static readonly Vector4 PrimaryBottom = new(0.157f, 0.459f, 0.847f, 1f);
    private static readonly Vector4 Text = new(0.937f, 0.961f, 0.992f, 1f);
    private static readonly Vector4 Muted = new(0.557f, 0.643f, 0.749f, 1f);
    private static readonly Vector4 Blue = new(0.235f, 0.553f, 1f, 1f);
    private static readonly Vector4 Cyan = new(0.420f, 0.847f, 1f, 1f);
    private static readonly Vector4 Gold = new(0.941f, 0.741f, 0.345f, 1f);
    private static readonly Vector4 Green = new(0.345f, 0.875f, 0.651f, 1f);
    private static readonly Vector4 Red = new(0.941f, 0.353f, 0.353f, 1f);
    private const string LogoResource = "FFXIVSpanishTranslationManager.logo-horizontal.png";
    // Popup ids, apart from the text they show, so a translated title never changes them.
    private const string MilestonesPopup = "milestones";
    private const string HistoryPopup = "history";
    private const string LegalPopup = "legal";
    private const string PurgePopup = "purge";
    private const int TexturesTabIndex = 1;
    private const int OriginalTabIndex = 2;
    private const ImGuiWindowFlags PopupContentFlags = ImGuiWindowFlags.AlwaysUseWindowPadding;
    private const int VisualStyleColorCount = 21;
    private const int VisualStyleVarCount = 9;

    // Design width of the content column, before the interface scale.
    private const float ContentWidth = 740f;

    private readonly DalamudServices _dalamud;
    private readonly TranslationManagerSession _session;
    private readonly IFontHandle _titleFont;
    private readonly IFontHandle _largeIconFont;
    private readonly List<PluginEvent> _eventHistory = [];
    private bool _windowOpen;
    private int _settingsTab;
    private bool _openMilestonesRequested;
    private bool _openHistoryRequested;
    private bool _openLegalRequested;
    private Vector2 _cardStart;
    private float _cardWidth;

    // Of the window being drawn: the welcome is narrower.
    private float _contentWidth = ContentWidth;
    private Vector4? _cardAccent;
    private bool _cardRaised;
    private readonly Action _openReport;

    public TranslationManagerWindow(DalamudServices dalamud, TranslationManagerSession session, Action openReport)
    {
        _dalamud = dalamud;
        _session = session;
        _openReport = openReport;
        // Both follow Dalamud's font and interface scale. Until they are built, Push() keeps the
        // current font, so the window is usable from its first frame.
        var atlas = dalamud.PluginInterface.UiBuilder.FontAtlas;
        _titleFont = atlas.NewDelegateFontHandle(build => build.OnPreBuild(toolkit =>
            toolkit.AddDalamudDefaultFont(-1.45f)));
        _largeIconFont = atlas.NewDelegateFontHandle(build => build.OnPreBuild(toolkit =>
            toolkit.AddFontAwesomeIconFont(new SafeFontConfig { SizePx = UiBuilder.DefaultFontSizePx * 1.7f })));
    }

    private IDalamudPluginInterface PluginInterface => _dalamud.PluginInterface;

    private ITextureProvider TextureProvider => _dalamud.TextureProvider;

    private IFontHandle IconFont => PluginInterface.UiBuilder.IconFontFixedWidthHandle;

    private static float Scale => ImGuiHelpers.GlobalScale;

    private float FullWidth => _contentWidth * Scale;

    private static Vector2 CardPadding => new Vector2(18f, 14f) * Scale;

    public void Open() => _windowOpen = true;

    public void Dispose()
    {
        _titleFont.Dispose();
        _largeIconFont.Dispose();
    }

    public void Draw()
    {
        if (!_windowOpen)
        {
            return;
        }

        PushVisualStyle();
        try
        {
            // The window is exactly as large as the view it shows. Only a screen smaller than the
            // content caps it, and then it scrolls.
            ImGui.SetNextWindowSizeConstraints(Vector2.Zero, ImGui.GetMainViewport().WorkSize);
            if (!ImGui.Begin(
                    $"{Strings.WindowTitle}###manager",
                    ref _windowOpen,
                    ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.End();
                return;
            }

            DrainEvents();
            DrawHeader();
            DrawPluginUpdateNotice();
            DrawDashboard();
            DrawFooter();
            DrawInformationPopups();

            ImGui.End();
        }
        finally
        {
            ImGui.PopStyleVar(VisualStyleVarCount);
            ImGui.PopStyleColor(VisualStyleColorCount);
        }
    }

    private static Vector2 PopupSize(float width, float height)
        => Vector2.Min(new Vector2(width, height) * Scale, ImGui.GetMainViewport().WorkSize * 0.9f);

    /// <summary>
    /// Sizes the popup about to open and centres it on the screen. Left alone, ImGui opens a popup
    /// at the mouse, which puts a large reading panel wherever the button happened to be. The
    /// position is applied every frame so a popup whose height is still settling stays centred.
    /// </summary>
    private static void PlaceNextPopup(float width, float height)
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowSize(PopupSize(width, height), ImGuiCond.Appearing);
        ImGui.SetNextWindowPos(
            viewport.WorkPos + (viewport.WorkSize / 2f),
            ImGuiCond.Always,
            new Vector2(0.5f, 0.5f));
    }

    private static void PushVisualStyle()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 14f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 12f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 8f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 8f * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(20f, 18f) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12f, 8f) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(10f, 10f) * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2(8f, 6f) * Scale);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, Night);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Surface);
        ImGui.PushStyleColor(ImGuiCol.Border, Line);
        ImGui.PushStyleColor(ImGuiCol.Text, Text);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, Muted);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Night);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, SurfaceRaised);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, SurfaceRaised);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.086f, 0.188f, 0.318f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.125f, 0.302f, 0.518f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Blue);
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.082f, 0.207f, 0.365f, 1f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.118f, 0.291f, 0.494f, 1f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Blue);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Cyan);
        ImGui.PushStyleColor(ImGuiCol.Tab, new Vector4(0.048f, 0.106f, 0.180f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, new Vector4(0.095f, 0.230f, 0.396f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TabActive, new Vector4(0.100f, 0.257f, 0.447f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, Night);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, Surface);
        ImGui.PushStyleColor(ImGuiCol.TitleBgCollapsed, Night);
    }

    // ---------------------------------------------------------------- building blocks

    /// <summary>
    /// Opens a card that will be exactly as tall as its content. The content is drawn first, on
    /// an upper draw channel; <see cref="EndCard"/> then measures it and paints the panel behind.
    /// Cards do not nest.
    /// </summary>
    private void BeginCard(Vector4? accent = null, bool raised = false)
    {
        var drawList = ImGui.GetWindowDrawList();
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        _cardStart = ImGui.GetCursorScreenPos();
        _cardWidth = FullWidth;
        _cardAccent = accent;
        _cardRaised = raised;
        ImGui.SetCursorScreenPos(_cardStart + CardPadding);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + CardInnerWidth);
    }

    private void EndCard()
    {
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var end = new Vector2(_cardStart.X + _cardWidth, ImGui.GetItemRectMax().Y + CardPadding.Y);
        var rounding = 12f * Scale;
        var (top, bottom) = _cardRaised ? (PanelRaisedTop, PanelRaisedBottom) : (PanelTop, PanelBottom);
        var drawList = ImGui.GetWindowDrawList();
        drawList.ChannelsSetCurrent(0);
        if (_cardAccent is { } accent)
        {
            // A state-coloured edge: the card's meaning is visible before any word is read. The
            // whole panel is painted in the accent and the surface is laid over all but a strip,
            // so the edge inherits the panel's rounded corners; a 5 px bar of its own cannot be
            // rounded that much and its square ends would stick out of them.
            drawList.AddRectFilled(_cardStart, end, ImGui.GetColorU32(accent), rounding);
            FillGradient(
                drawList,
                new Vector2(_cardStart.X + (5f * Scale), _cardStart.Y),
                end,
                top,
                bottom,
                rounding,
                leftCorners: false);
            drawList.AddRect(_cardStart, end, ImGui.GetColorU32(accent with { W = 0.45f }), rounding);
        }
        else
        {
            FillGradient(drawList, _cardStart, end, top, bottom, rounding);
            drawList.AddRect(_cardStart, end, ImGui.GetColorU32(Line), rounding);
        }
        drawList.ChannelsMerge();
        // A zero-height item spanning the card tells ImGui how wide and tall the panel really is.
        ImGui.SetCursorScreenPos(new Vector2(_cardStart.X, end.Y));
        ImGui.Dummy(new Vector2(_cardWidth, 0f));
    }

    /// <summary>
    /// A rounded panel shaded from top to bottom, as the patcher's are. ImGui cannot round a
    /// gradient, so the rounded ends are two flat strips one radius tall in the end colours and
    /// only the straight middle is shaded; the seams fall where both sides share a colour.
    /// </summary>
    private static void FillGradient(
        ImDrawListPtr drawList,
        Vector2 min,
        Vector2 max,
        Vector4 top,
        Vector4 bottom,
        float rounding,
        bool leftCorners = true)
    {
        rounding = MathF.Min(rounding, (max.Y - min.Y) / 2f);
        var topColor = ImGui.GetColorU32(top);
        var bottomColor = ImGui.GetColorU32(bottom);
        drawList.AddRectFilled(
            min,
            new Vector2(max.X, min.Y + rounding),
            topColor,
            rounding,
            leftCorners ? ImDrawFlags.RoundCornersTop : ImDrawFlags.RoundCornersTopRight);
        drawList.AddRectFilled(
            new Vector2(min.X, max.Y - rounding),
            max,
            bottomColor,
            rounding,
            leftCorners ? ImDrawFlags.RoundCornersBottom : ImDrawFlags.RoundCornersBottomRight);
        drawList.AddRectFilledMultiColor(
            new Vector2(min.X, min.Y + rounding),
            new Vector2(max.X, max.Y - rounding),
            topColor,
            topColor,
            bottomColor,
            bottomColor);
    }

    private float CardInnerWidth => FullWidth - (CardPadding.X * 2f);

    private void DrawIcon(FontAwesomeIcon icon, Vector4 color)
    {
        using (IconFont.Push())
        {
            ImGui.TextColored(color, icon.ToIconString());
        }
    }

    private void DrawCardTitle(FontAwesomeIcon icon, string title)
    {
        DrawIcon(icon, Cyan);
        ImGui.SameLine(0f, 8f * Scale);
        ImGui.TextUnformatted(title);
        ImGui.Spacing();
    }

    private float IconTextContentWidth(FontAwesomeIcon icon, string label)
    {
        float iconWidth;
        using (IconFont.Push())
        {
            iconWidth = ImGui.CalcTextSize(icon.ToIconString()).X;
        }

        return iconWidth + (8f * Scale) + ImGui.CalcTextSize(label).X;
    }

    /// <summary>A button with an icon and a label centred together, optionally emphasised.</summary>
    private bool IconTextButton(FontAwesomeIcon icon, string label, float width = 0f, bool primary = false)
    {
        var iconText = icon.ToIconString();
        Vector2 iconSize;
        using (IconFont.Push())
        {
            iconSize = ImGui.CalcTextSize(iconText);
        }

        var labelSize = ImGui.CalcTextSize(label);
        var spacing = 8f * Scale;
        var contentWidth = IconTextContentWidth(icon, label);
        var size = new Vector2(
            width > 0f ? width : contentWidth + (ImGui.GetStyle().FramePadding.X * 2f),
            ImGui.GetFrameHeight());
        if (primary)
        {
            // The button keeps its behaviour and keyboard focus; its face is painted below.
            ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Zero);
        }

        var clicked = ImGui.Button("##" + label, size);
        if (primary)
        {
            ImGui.PopStyleColor(3);
        }

        var min = ImGui.GetItemRectMin();
        var color = ImGui.GetColorU32(ImGuiCol.Text);
        var x = min.X + ((size.X - contentWidth) / 2f);
        var drawList = ImGui.GetWindowDrawList();
        if (primary)
        {
            // Lighter while hovered, flat while pressed: the feedback the plain button gave.
            var lift = ImGui.IsItemActive() ? -0.04f : ImGui.IsItemHovered() ? 0.07f : 0f;
            var shade = new Vector4(lift, lift, lift, 0f);
            FillGradient(
                drawList,
                min,
                ImGui.GetItemRectMax(),
                PrimaryTop + shade,
                PrimaryBottom + shade,
                ImGui.GetStyle().FrameRounding);
        }
        using (IconFont.Push())
        {
            drawList.AddText(new Vector2(x, min.Y + ((size.Y - iconSize.Y) / 2f)), color, iconText);
        }

        drawList.AddText(
            new Vector2(x + iconSize.X + spacing, min.Y + ((size.Y - labelSize.Y) / 2f)),
            color,
            label);
        return clicked;
    }

    private static void DrawWrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private static bool DrawFramedCheckbox(string label, ref bool value)
    {
        var boxStart = ImGui.GetCursorScreenPos();
        var boxSize = ImGui.GetFrameHeight();
        var changed = ImGui.Checkbox(label, ref value);
        ImGui.GetWindowDrawList().AddRect(
            boxStart,
            boxStart + new Vector2(boxSize, boxSize),
            ImGui.GetColorU32(Line),
            ImGui.GetStyle().FrameRounding);
        return changed;
    }

    private static bool DrawFramedRadio(string label, bool active)
    {
        var radius = ImGui.GetFrameHeight() / 2f;
        var center = ImGui.GetCursorScreenPos() + new Vector2(radius, radius);
        var clicked = ImGui.RadioButton(label, active);
        ImGui.GetWindowDrawList().AddCircle(center, radius, ImGui.GetColorU32(Line));
        return clicked;
    }

    private static Vector4 ToneColor(StatusTone tone) => tone switch
    {
        StatusTone.Error => Red,
        StatusTone.Warning => Gold,
        _ => Text,
    };

    private static (FontAwesomeIcon Icon, Vector4 Color) StatusVisual(EngineState state) => state switch
    {
        EngineState.Active => (FontAwesomeIcon.CheckCircle, Green),
        EngineState.Preparing => (FontAwesomeIcon.SyncAlt, Cyan),
        EngineState.DisabledByUser => (FontAwesomeIcon.PauseCircle, Muted),
        EngineState.RestartAfterMigration => (FontAwesomeIcon.PowerOff, Gold),
        EngineState.OtherTranslationLoaded or EngineState.WaitingForUpdate => (FontAwesomeIcon.ExclamationTriangle, Gold),
        _ => (FontAwesomeIcon.TimesCircle, Red),
    };

    // ---------------------------------------------------------------- header and footer

    private void DrawFooter()
    {
        // Five labels of very different lengths: equal widths would not fit the long ones, so every
        // button gets the same padding around its own content and the row still spans the window.
        ReadOnlySpan<(FontAwesomeIcon Icon, string Label)> buttons =
        [
            (FontAwesomeIcon.Scroll, Strings.MilestonesButton),
            (FontAwesomeIcon.History, Strings.HistoryButton),
            (FontAwesomeIcon.BalanceScale, Strings.LegalButton),
            (FontAwesomeIcon.Clipboard, Strings.CopyDiagnosticButton),
            (FontAwesomeIcon.Bug, Strings.ReportTypoButton),
        ];
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var content = 0f;
        foreach (var (icon, label) in buttons)
        {
            content += IconTextContentWidth(icon, label);
        }

        var padding = MathF.Floor((FullWidth - (gap * (buttons.Length - 1)) - content) / buttons.Length);
        for (var index = 0; index < buttons.Length; index++)
        {
            var (icon, label) = buttons[index];
            if (index > 0)
            {
                ImGui.SameLine();
            }

            if (!IconTextButton(icon, label, IconTextContentWidth(icon, label) + padding))
            {
                continue;
            }

            switch (index)
            {
                case 0: _openMilestonesRequested = true; break;
                case 1: _openHistoryRequested = true; break;
                case 2: _openLegalRequested = true; break;
                case 3: ImGui.SetClipboardText(_session.UiSnapshot().Diagnostic); break;
                default: _openReport(); break;
            }
        }
    }

    // ---------------------------------------------------------------- views

    private void DrawDashboard()
    {
        var ui = _session.UiSnapshot();
        DrawStatusCard(ui);
        DrawSettingsCard();
        DrawCompatibility();
    }

    // ---------------------------------------------------------------- status

    /// <summary>
    /// Shown on every view while a newer plugin version is published: an outdated plugin keeps
    /// working, so nothing else on screen would tell the user there is something to fetch.
    /// </summary>
    private void DrawPluginUpdateNotice()
    {
        if (_session.AvailablePluginUpdate is not { } published || _session.PluginVersion is not { } installed)
        {
            return;
        }

        BeginCard(accent: Cyan);
        var actionWidth = 210f * Scale;
        var columnGap = 18f * Scale;
        var rightColumn = ImGui.GetCursorPosX() + CardInnerWidth - actionWidth;

        ImGui.BeginGroup();
        DrawIcon(FontAwesomeIcon.ArrowCircleUp, Cyan);
        ImGui.SameLine(0f, 8f * Scale);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(rightColumn - columnGap);
        ImGui.TextColored(Cyan, Loc.Format(Strings.UpdateAvailableTitle, PluginUpdateCheck.Display(published)));
        DrawWrapped(
            Muted,
            Loc.Format(Strings.UpdateAvailableBody, PluginUpdateCheck.Display(installed)));
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.EndGroup();

        ImGui.SameLine();
        ImGui.SetCursorPosX(rightColumn);
        if (IconTextButton(FontAwesomeIcon.Download, Strings.UpdatePluginButton, actionWidth, primary: true))
        {
            PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.UpdateablePlugins);
        }

        EndCard();
    }

    private void DrawStatusCard(TranslationManagerUiSnapshot ui)
    {
        var (icon, color) = StatusVisual(ui.State);
        BeginCard(accent: color);

        var hasActions = ui.State is EngineState.DisabledByGuard or EngineState.BuildFailed;
        var actionWidth = 210f * Scale;
        var columnGap = 18f * Scale;
        var switchWidth = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(Strings.TranslationEnabledCheckbox).X;
        var rightColumn = ImGui.GetCursorPosX() + CardInnerWidth - (hasActions ? actionWidth : switchWidth);

        // Left: what is going on, in one headline and one sentence.
        ImGui.BeginGroup();
        using (_largeIconFont.Push())
        {
            ImGui.TextColored(color, icon.ToIconString());
        }

        ImGui.SameLine(0f, 14f * Scale);
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(rightColumn - columnGap);
        using (_titleFont.Push())
        {
            ImGui.TextColored(color, ui.Title);
        }

        DrawWrapped(ui.Tone == StatusTone.Neutral ? Muted : ToneColor(ui.Tone), ui.Message);
        if (ui.Progress is { } progress)
        {
            DrawProgressBar(rightColumn - columnGap - ImGui.GetCursorPosX(), (float)progress);
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.EndGroup();

        // Right: what can be done about it, and the switch, centred on the message when it is alone.
        var messageHeight = ImGui.GetItemRectSize().Y;
        ImGui.SameLine();
        ImGui.SetCursorPosX(rightColumn);
        if (!hasActions)
        {
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + MathF.Max(0f, (messageHeight - ImGui.GetFrameHeight()) / 2f));
        }

        ImGui.BeginGroup();
        if (ui.State == EngineState.BuildFailed)
        {
            if (IconTextButton(FontAwesomeIcon.Redo, Strings.RetryButton, actionWidth, primary: true))
            {
                _session.RetryBuild();
            }
        }
        else if (ui.State == EngineState.DisabledByGuard)
        {
            if (IconTextButton(FontAwesomeIcon.Play, Strings.EnableAgainButton, actionWidth, primary: true))
            {
                _session.EnableAfterGuard();
            }

            if (IconTextButton(FontAwesomeIcon.Bug, Strings.ReportButton, actionWidth))
            {
                _openReport();
            }
        }

        var enabled = ui.TranslationEnabled;
        ImGui.BeginDisabled(_session.IsConfigurationReadOnly);
        if (DrawFramedCheckbox(Strings.TranslationEnabledCheckbox, ref enabled))
        {
            _session.SetTranslationEnabled(enabled);
        }

        ImGui.EndDisabled();
        ImGui.EndGroup();
        EndCard();
    }

    private static void DrawProgressBar(float width, float fraction)
    {
        var size = new Vector2(MathF.Max(width, 1f), 5f * Scale);
        var start = ImGui.GetCursorScreenPos();
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(start, start + size, ImGui.GetColorU32(Line), size.Y / 2f);
        var to = start.X + (size.X * Math.Clamp(fraction, 0f, 1f));
        if (to > start.X)
        {
            drawList.AddRectFilledMultiColor(
                start,
                new Vector2(to, start.Y + size.Y),
                ImGui.GetColorU32(Blue),
                ImGui.GetColorU32(Cyan),
                ImGui.GetColorU32(Cyan),
                ImGui.GetColorU32(Blue));
        }

        ImGui.Dummy(size);
    }

    // ---------------------------------------------------------------- settings

    /// <summary>
    /// Everything that can be set, one tab at a time: the window stays low, and as tall in every
    /// tab, so switching never moves it.
    /// </summary>
    private void DrawSettingsCard()
    {
        var (activeMin, activeMax) = DrawTabs();
        BeginCard();
        var configuration = _session.Configuration;
        if (_session.IsConfigurationReadOnly)
        {
            DrawWrapped(Gold, Loc.Format(Strings.FutureConfiguration, configuration.Version));
        }

        var top = ImGui.GetCursorPosY();
        switch (_settingsTab)
        {
            case TexturesTabIndex: DrawTexturesTab(configuration); break;
            case OriginalTabIndex: DrawOriginalTab(configuration); break;
            default: DrawTextsTab(configuration); break;
        }

        // Three rows and a line, what the tallest tab takes.
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        var missing = (3f * CategoryRowHeight) + (3f * spacing) + ImGui.GetTextLineHeight() - (ImGui.GetCursorPosY() - top);
        if (missing > 0f)
        {
            ImGui.Dummy(new Vector2(1f, missing));
        }

        EndCard();

        // The active tab opens onto the card: the border between them goes, and its top is lit.
        var line = MathF.Max(1f, Scale);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(
            new Vector2(activeMin.X + line, activeMax.Y - line), new Vector2(activeMax.X - line, activeMax.Y + line), ImGui.GetColorU32(PanelTop));
        drawList.AddRectFilled(
            new Vector2(activeMin.X + TabRounding, activeMin.Y), new Vector2(activeMax.X - TabRounding, activeMin.Y + (2f * line)), ImGui.GetColorU32(Cyan));
    }

    private static float TabRounding => 10f * Scale;

    /// <summary>Folder tabs standing on the card drawn next; returns the corners of the active one.</summary>
    private (Vector2 Min, Vector2 Max) DrawTabs()
    {
        ReadOnlySpan<(FontAwesomeIcon Icon, string Label)> tabs =
        [
            (FontAwesomeIcon.Language, Strings.TextsTab),
            (FontAwesomeIcon.Image, Strings.TexturesTab),
            (FontAwesomeIcon.Eye, Strings.OriginalTab),
        ];
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var gap = 4f * Scale;
        var size = new Vector2(
            MathF.Floor((CardInnerWidth - (gap * (tabs.Length - 1))) / tabs.Length),
            ImGui.GetFrameHeight() + (4f * Scale));
        var active = (start, start);
        for (var index = 0; index < tabs.Length; index++)
        {
            var (icon, label) = tabs[index];
            var min = start + new Vector2(CardPadding.X + (index * (size.X + gap)), 0f);
            var max = min + size;
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton("##" + label, size))
            {
                _settingsTab = index;
            }

            var hovered = ImGui.IsItemHovered();
            var selected = index == _settingsTab;
            if (selected)
            {
                active = (min, max);
            }

            // The others stand a little lower, behind the active one.
            var top = selected ? min : min + new Vector2(0f, 4f * Scale);
            drawList.AddRectFilled(top, max, ImGui.GetColorU32(selected ? PanelTop : hovered ? SurfaceRaised : PanelBottom), TabRounding, ImDrawFlags.RoundCornersTop);
            drawList.AddRect(top, max, ImGui.GetColorU32(Line), TabRounding, ImDrawFlags.RoundCornersTop);
            DrawTabLabel(icon, label, top, max, selected, hovered);
            if (index == TexturesTabIndex)
            {
                DrawTextureActivityDot();
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + size.Y));
        return active;
    }

    private void DrawTabLabel(FontAwesomeIcon icon, string label, Vector2 min, Vector2 max, bool selected, bool hovered)
    {
        var drawList = ImGui.GetWindowDrawList();
        var x = ((min.X + max.X) - IconTextContentWidth(icon, label)) / 2f;
        using (IconFont.Push())
        {
            var size = ImGui.CalcTextSize(icon.ToIconString());
            drawList.AddText(new Vector2(x, (min.Y + max.Y - size.Y) / 2f), ImGui.GetColorU32(selected ? Cyan : Muted), icon.ToIconString());
            x += size.X + (8f * Scale);
        }

        drawList.AddText(new Vector2(x, (min.Y + max.Y - ImGui.CalcTextSize(label).Y) / 2f), ImGui.GetColorU32(selected || hovered ? Text : Muted), label);
    }

    /// <summary>A download or a failure shows on the tab too, so it is seen from the others.</summary>
    private void DrawTextureActivityDot()
    {
        var status = _session.Textures.Status;
        if (status.Kind is not (TextureStatusKind.Working or TextureStatusKind.Problem))
        {
            return;
        }

        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.GetWindowDrawList().AddCircleFilled(
            new Vector2(max.X - (14f * Scale), (min.Y + max.Y) / 2f), 4f * Scale,
            ImGui.GetColorU32(status.Kind == TextureStatusKind.Problem ? Gold : Cyan));
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(status.Message);
        }
    }

    private void DrawTextsTab(PluginConfiguration configuration)
    {
        var counts = _session.TextCountsByCategory;
        var left = ImGui.GetCursorPosX();
        ImGui.BeginDisabled(_session.IsConfigurationReadOnly);
        for (var index = 0; index < TranslationCategoryCatalog.All.Count; index++)
        {
            var category = TranslationCategoryCatalog.All[index];
            var enabled = !configuration.DisabledTextCategories.Contains(category.Domain);
            var amount = counts.TryGetValue(category.Domain, out var count) ? Loc.Format(Strings.CategoryLineCount, count) : null;
            if (DrawCategory(index, left, category.Domain, Loc.Find($"CategoryName_{category.Domain}") ?? category.DisplayName, amount,
                Loc.Find($"CategoryDescription_{category.Domain}") ?? category.Description, ref enabled))
            {
                _session.SetTextCategory(category.Domain, enabled);
            }
        }

        ImGui.EndDisabled();
        DrawWrapped(Muted, Strings.CategoriesHint);
    }

    private void DrawTexturesTab(PluginConfiguration configuration)
    {
        var published = _session.Textures.PublishedByCategory;
        var visible = TranslationManagerUiModel.VisibleTextureCategories(published);
        var left = ImGui.GetCursorPosX();
        ImGui.BeginDisabled(_session.IsConfigurationReadOnly);
        for (var index = 0; index < visible.Count; index++)
        {
            var category = visible[index];
            var enabled = !configuration.DisabledTextureCategories.Contains(category.Id);
            var amount = published.TryGetValue(category.Id, out var count) ? Loc.Format(Strings.TextureCategoryCount, count) : null;
            if (DrawCategory(index, left, category.Id, Loc.Find($"TextureCategoryName_{category.Id}") ?? category.DisplayName, amount, null, ref enabled))
            {
                _session.SetTextureCategory(category.Id, enabled);
            }
        }

        ImGui.EndDisabled();
        DrawTextureCache();
    }

    private static float CategoryRowHeight => MathF.Max(ImGui.GetFrameHeight(), 2f * ImGui.GetTextLineHeight());

    /// <summary>One checkbox of a three-column grid, with how much it holds under its name; what it includes shows on hover.</summary>
    private bool DrawCategory(int index, float left, string id, string name, string? amount, string? details, ref bool enabled)
    {
        const int columns = 3;
        if (index % columns > 0)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(left + (CardInnerWidth / columns * (index % columns)));
        }

        ImGui.PushID(id);
        ImGui.BeginGroup();
        var start = ImGui.GetCursorScreenPos();
        var row = CategoryRowHeight;
        var box = ImGui.GetFrameHeight();
        var line = ImGui.GetTextLineHeight();
        ImGui.SetCursorScreenPos(start + new Vector2(0f, (row - box) / 2f));
        var changed = DrawFramedCheckbox("##box", ref enabled);

        // The two lines are part of the checkbox: a click on them counts.
        var label = start + new Vector2(box + ImGui.GetStyle().ItemInnerSpacing.X, 0f);
        ImGui.SetCursorScreenPos(label);
        var width = MathF.Max(ImGui.CalcTextSize(name).X, amount is null ? 0f : ImGui.CalcTextSize(amount).X);
        if (ImGui.InvisibleButton("##label", new Vector2(width, row)))
        {
            enabled = !enabled;
            changed = true;
        }

        var drawList = ImGui.GetWindowDrawList();
        var top = label + new Vector2(0f, (row - (amount is null ? line : 2f * line)) / 2f);
        drawList.AddText(top, ImGui.GetColorU32(ImGuiCol.Text), name);
        if (amount is not null)
        {
            drawList.AddText(top + new Vector2(0f, line), ImGui.GetColorU32(ImGuiCol.TextDisabled), amount);
        }

        ImGui.EndGroup();
        ImGui.PopID();
        if (details is not null && ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(360f * Scale);
            ImGui.TextUnformatted(details);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }

        return changed;
    }

    /// <summary>One row: how the download goes at the left; what the cache takes and its button at the right.</summary>
    private void DrawTextureCache()
    {
        var textures = _session.Textures;
        var status = textures.Status;
        var left = ImGui.GetCursorPosX();
        var row = ImGui.GetCursorPosY();
        var right = left + CardInnerWidth;
        if (textures.CacheBytes > 0)
        {
            var size = Loc.Format(Strings.TexturesOnDisk, PluginTextureService.Megabytes(textures.CacheBytes));
            var gap = 12f * Scale;
            var button = IconTextContentWidth(FontAwesomeIcon.TrashAlt, Strings.TexturesPurgeButton) + (ImGui.GetStyle().FramePadding.X * 2f);
            right -= button + gap + ImGui.CalcTextSize(size).X;
            ImGui.SetCursorPosX(right);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(size);
            ImGui.SameLine(0f, gap);
            if (IconTextButton(FontAwesomeIcon.TrashAlt, Strings.TexturesPurgeButton))
            {
                ImGui.OpenPopup(PurgePopup);
            }

            right -= gap;
        }

        var below = ImGui.GetCursorPosY();
        ImGui.SetCursorPos(new Vector2(left, row));
        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(right);
        DrawWrapped(status.Kind == TextureStatusKind.Problem ? Gold : Muted, status.Message);
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPosY(MathF.Max(below, ImGui.GetCursorPosY()));
        if (status.Fraction is { } fraction)
        {
            DrawProgressBar(CardInnerWidth, fraction);
        }

        DrawPurgePopup();
    }

    private void DrawPurgePopup()
    {
        if (!ImGui.BeginPopup(PurgePopup))
        {
            return;
        }

        ImGui.PushTextWrapPos(360f * Scale);
        ImGui.TextUnformatted(Strings.TexturesPurgeQuestion);
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (ImGui.Button(Strings.TexturesPurgeConfirm))
        {
            _session.PurgeTextures();
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button(Strings.CancelButton))
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void DrawOriginalTab(PluginConfiguration configuration)
    {
        ImGui.BeginDisabled(_session.IsConfigurationReadOnly);
        ImGui.SetNextItemWidth(180f * Scale);
        if (ImGui.BeginCombo("##key", _session.KeyName))
        {
            foreach (var (name, key) in TranslationManagerSession.Keys)
            {
                if (ImGui.Selectable(name, key == configuration.OriginalKey))
                {
                    _session.SetKey(key, configuration.OriginalKeyMode);
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine(0f, 16f * Scale);
        if (DrawFramedRadio(Strings.OriginalHoldMode, configuration.OriginalKeyMode == OriginalKeyMode.Hold))
        {
            _session.SetKey(configuration.OriginalKey, OriginalKeyMode.Hold);
        }

        ImGui.SameLine();
        if (DrawFramedRadio(Strings.OriginalToggleMode, configuration.OriginalKeyMode == OriginalKeyMode.Toggle))
        {
            _session.SetKey(configuration.OriginalKey, OriginalKeyMode.Toggle);
        }

        var indicator = configuration.ShowLanguageIndicator;
        if (DrawFramedCheckbox(Strings.LanguageIndicatorCheckbox, ref indicator))
        {
            _session.SetShowLanguageIndicator(indicator);
        }

        ImGui.EndDisabled();
    }

    /// <summary>One quiet line while all is well; a card only when the versions differ.</summary>
    private void DrawCompatibility()
    {
        var installed = _session.InstalledGameVersion;
        var recommended = _session.RecommendedGameVersion;
        var unknown = GameVersionText.IsUnknown(installed) || GameVersionText.IsUnknown(recommended);
        var details = Loc.Format(Strings.VersionDetails, _session.PluginVersion?.ToString() ?? Strings.NoData, installed ?? Strings.NoData);
        if (unknown || StringComparer.Ordinal.Equals(installed, recommended))
        {
            var color = unknown ? Muted : Green;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + CardPadding.X);
            DrawIcon(unknown ? FontAwesomeIcon.InfoCircle : FontAwesomeIcon.CheckCircle, color);
            ImGui.SameLine(0f, 8f * Scale);
            ImGui.TextColored(color, unknown ? Strings.VersionUnknown : Strings.VersionCompatible);
            ImGui.SameLine();
            ImGui.SetCursorPosX(MathF.Max(
                ImGui.GetCursorPosX(),
                ImGui.GetCursorStartPos().X + FullWidth - CardPadding.X - ImGui.CalcTextSize(details).X));
            ImGui.TextDisabled(details);
            return;
        }

        BeginCard(accent: Gold);
        DrawIcon(FontAwesomeIcon.ExclamationTriangle, Gold);
        ImGui.SameLine(0f, 8f * Scale);
        ImGui.TextColored(Gold, Strings.VersionDiffers);
        DrawWrapped(Muted, details + Loc.Format(Strings.VersionRecommended, recommended));
        EndCard();
    }

    // ---------------------------------------------------------------- popups

    private void DrawInformationPopups()
    {
        OpenRequestedPopup(ref _openMilestonesRequested, MilestonesPopup);
        OpenRequestedPopup(ref _openHistoryRequested, HistoryPopup);
        OpenRequestedPopup(ref _openLegalRequested, LegalPopup);

        DrawMarkdownPopup();
        DrawHistoryPopup();
        DrawTextPopup(LegalPopup, Strings.LegalHeading, Strings.LegalNoticeText);
    }

    private static void OpenRequestedPopup(ref bool requested, string name)
    {
        if (!requested)
        {
            return;
        }

        ImGui.OpenPopup(name);
        requested = false;
    }

    private static void DrawTextPopup(string id, string heading, string text)
    {
        PlaceNextPopup(760f, 470f);
        if (!ImGui.BeginPopup(id))
        {
            return;
        }

        ImGui.TextColored(Cyan, heading);
        ImGui.Separator();
        if (ImGui.BeginChild(
                $"{id} content",
                new Vector2(0f, -ImGui.GetFrameHeightWithSpacing()),
                false,
                PopupContentFlags))
        {
            ImGui.TextWrapped(text);
        }
        ImGui.EndChild();
        if (ImGui.Button(Strings.CloseButton))
        {
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawMarkdownPopup()
    {
        PlaceNextPopup(860f, 620f);
        if (!ImGui.BeginPopup(MilestonesPopup))
        {
            return;
        }

        ImGui.TextColored(Cyan, Strings.MilestonesHeading);
        ImGui.Separator();
        if (ImGui.BeginChild(
                "milestones document",
                new Vector2(0f, -ImGui.GetFrameHeightWithSpacing()),
                false,
                PopupContentFlags))
        {
            if (_session.Milestones is { } document)
            {
                MarkdownImGuiRenderer.Draw(document);
            }
            else
            {
                ImGui.TextDisabled(Strings.MilestonesUnavailable);
            }
        }
        ImGui.EndChild();
        if (ImGui.Button(Strings.CloseButton))
        {
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrawHistoryPopup()
    {
        PlaceNextPopup(760f, 470f);
        if (!ImGui.BeginPopup(HistoryPopup))
        {
            return;
        }

        ImGui.TextColored(Cyan, Strings.HistoryHeading);
        ImGui.Separator();
        if (ImGui.BeginChild(
                "events",
                new Vector2(0f, -ImGui.GetFrameHeightWithSpacing()),
                false,
                PopupContentFlags))
        {
            foreach (var entry in _eventHistory.TakeLast(40))
            {
                ImGui.TextWrapped($"{entry.TimestampUtc:HH:mm:ss} [{entry.Severity}] {entry.Message}");
            }
        }
        ImGui.EndChild();
        if (ImGui.Button(Strings.CloseButton))
        {
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void DrainEvents()
    {
        _eventHistory.AddRange(_session.DrainEvents());
        if (_eventHistory.Count > 128)
        {
            _eventHistory.RemoveRange(0, _eventHistory.Count - 128);
        }
    }
}
