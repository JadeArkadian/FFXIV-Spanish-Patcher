using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace FFXIVSpanishPatcher.Plugin;

/// <summary>The logo card on top of the main window and the welcome.</summary>
internal sealed partial class TranslationManagerWindow
{
    // Half the image's pixels: at scale 1 every pixel drawn averages exactly four.
    private static Vector2 LogoSize => new Vector2(208f, 76f) * Scale;

    private void DrawHeader()
    {
        BeginCard(raised: true);
        DrawSideLines();
        var logo = TextureProvider.GetFromManifestResource(typeof(Plugin).Assembly, LogoResource);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((CardInnerWidth - LogoSize.X) / 2f));
        ImGui.Image(logo.GetWrapOrEmpty().Handle, LogoSize);
        EndCard();
    }

    /// <summary>A thin line and a diamond at each side of the logo, fading towards the edges.</summary>
    private void DrawSideLines()
    {
        var start = ImGui.GetCursorScreenPos();
        var y = start.Y + (LogoSize.Y / 2f);
        var half = MathF.Max(1f, Scale) / 2f;
        var gap = 22f * Scale;
        var logoLeft = start.X + ((CardInnerWidth - LogoSize.X) / 2f);
        var logoRight = logoLeft + LogoSize.X;
        var solid = ImGui.GetColorU32(Cyan with { W = 0.8f });
        var clear = ImGui.GetColorU32(Cyan with { W = 0f });
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilledMultiColor(
            new Vector2(start.X, y - half), new Vector2(logoLeft - gap, y + half), clear, solid, solid, clear);
        drawList.AddRectFilledMultiColor(
            new Vector2(logoRight + gap, y - half), new Vector2(start.X + CardInnerWidth, y + half), solid, clear, clear, solid);
        foreach (var x in (ReadOnlySpan<float>)[logoLeft - gap, logoRight + gap])
        {
            var size = 4f * Scale;
            drawList.AddQuadFilled(
                new Vector2(x, y - size), new Vector2(x + size, y), new Vector2(x, y + size), new Vector2(x - size, y), solid);
        }
    }
}
