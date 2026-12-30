using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Panneau des skins, sur le modèle du panneau des jobs de Jolie-Auras : un clic met le skin.
public sealed class SkinPanel(Config config, Disguise disguise, Window window) : IDisposable
{
    private const int Columns = 6;
    private readonly IFontHandle font = Fonts.Make(20);
    private SavedSkin? worn; // dernier skin mis depuis le panneau
    private Skin? given;

    public void Dispose() => font.Dispose();

    public void Toggle()
    {
        config.SkinPanel = !config.SkinPanel;
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    public void Draw()
    {
        if (!config.SkinPanel || !Plugin.ClientState.IsLoggedIn) return;
        if (!Fonts.Ready(font)) return; // s'affiche d'un coup, avec la bonne police
        using var pushed = Fonts.Push(font, 20 * ImGuiHelpers.GlobalScale);
        Ui.PushStyle();
        ImGuiHelpers.ForceNextWindowMainViewport();
        var open = true;
        if (ImGui.Begin("Skins###joliemiroirskins", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollbar))
        {
            Ui.Strip();
            DrawTiles();
        }

        ImGui.End();
        Ui.PopStyle();
        if (!open) Toggle();
    }

    private void DrawTiles()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var side = MathF.Round(56 * scale);
        var cell = new Vector2(MathF.Round(84 * scale), side + 4 * scale + ImGui.GetTextLineHeight());
        var gap = MathF.Round(8 * scale);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        // Un skin mis depuis la fenêtre n'est pas forcément celui du panneau.
        var current = disguise.Wanted != null && ReferenceEquals(disguise.Wanted, given) ? worn : null;

        for (var i = 0; i <= config.Skins.Count; i++)
        {
            var skin = i == 0 ? null : config.Skins[i - 1];
            if (skin != null && !Look.Check(skin.Look)) continue;
            var blocked = disguise.Blocked(skin == null ? null : new Look(skin.Look));
            var at = start + new Vector2(i % Columns * (cell.X + gap), i / Columns * (cell.Y + gap));
            ImGui.SetCursorScreenPos(at);
            var pressed = ImGui.InvisibleButton("##skin" + i, cell);
            var hot = ImGui.IsItemHovered();
            var on = skin == null ? disguise.Wanted == null : ReferenceEquals(skin, current);
            var from = at + new Vector2(MathF.Round((cell.X - side) / 2), 0);
            var to = from + new Vector2(side);
            var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null ? 0.4f : hot || on ? 1f : 0.85f));
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 6 * scale);
            if (skin == null) { if (Plugin.Flower("fleur") is { } flower) draw.AddImage(flower, from, to, Vector2.Zero, Vector2.One, tint); }
            else if (window.FaceIcon(skin.Look) is var icon and not 0 && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture) && texture.GetWrapOrDefault() is { } image)
                draw.AddImage(image.Handle, from + new Vector2(2 * scale), to - new Vector2(2 * scale), Vector2.Zero, Vector2.One, tint);
            if (on) draw.AddRect(from, to, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);

            var name = skin?.Name ?? "Vrai moi";
            var wide = ImGui.CalcTextSize(name).X;
            draw.PushClipRect(at, at + cell, true);
            draw.AddText(new Vector2(at.X + MathF.Max(0, MathF.Round((cell.X - wide) / 2)), to.Y + 4 * scale), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), name);
            draw.PopClipRect();
            if (hot) ImGui.SetTooltip(blocked ?? (skin == null ? "Revenir à ma vraie apparence" : name));
            if (!pressed || blocked != null) continue;
            if (skin == null) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(null));
            else if (Look.Check(skin.Look))
            {
                var next = new Skin(new Look(skin.Look), skin.Outfit.Copy(), skin.Voice);
                (worn, given) = (skin, next);
                Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(next));
            }
        }

        var count = config.Skins.Count + 1;
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Math.Min(count, Columns) * (cell.X + gap) - gap, (count + Columns - 1) / Columns * (cell.Y + gap) - gap));
        if (config.Skins.Count == 0) ImGui.TextDisabled("Enregistre un skin dans « Mes skins ».");
    }
}
