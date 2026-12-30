using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace JolieMiroir;

// Bouton carré fixé à la mini-carte, le même que ceux de Jolie-Auras.
internal static unsafe class MapButton
{
    // Première fois : à la suite des boutons de Jolie-Auras s'ils sont là, sinon dans le coin de la carte.
    public static void Place(Config config)
    {
        try
        {
            var file = Path.Combine(Path.GetDirectoryName(Plugin.PluginInterface.ConfigFile.FullName)!, "JolieAuras.json");
            if (!File.Exists(file)) return;
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            var root = json.RootElement;
            int Number(string name, int other) => root.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : other;
            bool Yes(string name) => !root.TryGetProperty(name, out var v) || v.ValueKind != System.Text.Json.JsonValueKind.False;
            config.SkinButtonSide = Math.Clamp(Number("JobButtonSide", 0), 0, 3); // la colonne ou la ligne continue
            config.ButtonSize = Number("MapButtonSize", 28);
            var steps = (Yes("ShowButton") ? 1 : 0) + (Yes("ShowJobButton") ? 1 : 0);
            var step = steps * (Math.Clamp(config.ButtonSize, 16, 64) + 2);
            var (dx, dy) = Number("JobButtonSide", 0) switch { 1 => (step, 0), 2 => (0, -step), 3 => (0, step), _ => (-step, 0) };
            (config.ButtonX, config.ButtonY) = (Number("MapButtonX", 0) + dx, Number("MapButtonY", 0) + dy);
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Place des boutons de Jolie-Auras illisible"); }
    }

    // Clics sur les trois boutons : la fenêtre, le panneau des skins, et la surprise (clic gauche, clic droit).
    // surpriseTip : info-bulle du cadeau.
    public static (bool Window, bool Panel, bool Surprise, bool Mix, bool OverSurprise) Draw(Config config, string surpriseTip)
    {
        if (!config.ShowButton && !config.ShowSkinButton && !config.ShowSurpriseButton) return default;
        // Les boutons suivent la mini-carte (place et taille) ; carte cachée, boutons cachés.
        var map = Find("_NaviMap");
        if (map == null || map->RootNode == null || !map->IsVisible) return default;
        var scale = map->Scale;
        var size = new Vector2(MathF.Round(Math.Clamp(config.ButtonSize, 16, 64) * scale));
        var corner = new Vector2(map->X, map->Y) + new Vector2(map->RootNode->Width, map->RootNode->Height) * scale;
        var at = ImGui.GetMainViewport().Pos + corner - size + new Vector2(config.ButtonX, config.ButtonY) * scale;
        var covers = GameWindows();
        var (window, panel) = (false, false);
        var step = size.X + 2 * scale;
        var along = config.SkinButtonSide switch { 1 => new Vector2(step, 0), 2 => new Vector2(0, -step), 3 => new Vector2(0, step), _ => new Vector2(-step, 0) };
        if (config.ShowButton && Plugin.Flower("fleur") is { } flower)
            window = MapSquare("##joliemiroirbouton", at, size, scale, covers, "Jolie-Miroir : clic pour ouvrir ou fermer la fenêtre", Picture(flower)).Left;
        if (config.ShowButton) at += along;

        if (config.ShowSkinButton && Plugin.Flower("cadeau_ferme") is { } box)
            panel = MapSquare("##joliemiroirskins", at, size, scale, covers, "Jolie-Miroir : clic pour ouvrir ou fermer le panneau des skins", Picture(box)).Left;
        if (config.ShowSkinButton) at += along;

        if (!config.ShowSurpriseButton || Plugin.Flower("cadeau") is not { } gift) return (window, panel, false, false, false);
        var (left, right, over) = MapSquare("##joliemiroirsurprise", at, size, scale, covers, surpriseTip, Picture(gift));
        return (window, panel, left, right, over);

        static Action<ImDrawListPtr, Vector2, Vector2, uint> Picture(ImTextureID image) =>
            (draw, min, max, tint) => draw.AddImage(image, min - (max - min) * 0.12f, max + (max - min) * 0.12f, Vector2.Zero, Vector2.One, tint);
    }

    public static AtkUnitBase* Find(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    // Fenêtres du jeu ouvertes : le bouton s'efface derrière elles.
    private static List<(Vector2 Min, Vector2 Max)> GameWindows()
    {
        var result = new List<(Vector2 Min, Vector2 Max)>();
        var viewport = ImGui.GetMainViewport().Pos;
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return result;
        ref var units = ref manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < Math.Min(units.Count, units.Entries.Length); i++)
        {
            var addon = units.Entries[i].Value;
            if (addon == null || addon->RootNode == null || addon->WindowNode == null || !addon->IsVisible || addon->Scale <= 0 || !addon->WindowNode->IsVisible()) continue;
            // Les éléments fixes de l'interface (cible, barres…) commencent par « _ ».
            if (addon->Name[0] == (byte)'_') continue;
            var min = viewport + new Vector2(addon->X, addon->Y) + new Vector2(5 * addon->Scale);
            var max = viewport + new Vector2(addon->X, addon->Y) + new Vector2(addon->RootNode->Width, addon->RootNode->Height - 8) * addon->Scale;
            if (max.X > min.X && max.Y > min.Y) result.Add((min, max));
        }

        return result;
    }

    // Un bouton de la mini-carte : fond, liserés, image et info-bulle. Renvoie les clics gauche et droit, et s'il est survolé.
    private static (bool Left, bool Right, bool Over) MapSquare(string id, Vector2 rectMin, Vector2 size, float scale, List<(Vector2 Min, Vector2 Max)> covers, string tip,
        Action<ImDrawListPtr, Vector2, Vector2, uint> paint)
    {
        var result = (Left: false, Right: false, Over: false);
        rectMin = new Vector2(MathF.Round(rectMin.X), MathF.Round(rectMin.Y));
        var rectMax = rectMin + size;

        // Le bouton passe devant l'interface fixe, mais s'efface derrière les fenêtres que tu ouvres (comme les groupes).
        if (covers.Any(c => rectMin.X < c.Max.X && rectMax.X > c.Min.X && rectMin.Y < c.Max.Y && rectMax.Y > c.Min.Y)) return result;
        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(rectMin);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin(id, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            var pos = ImGui.GetCursorScreenPos();
            result.Left = ImGui.InvisibleButton("##jabtn", size);
            result.Right = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            var hovered = result.Over = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var rounding = Math.Max(2f, size.X * 0.1f);
            var line = Math.Max(1f, scale);
            // Fond gris foncé, liseré clair à l'intérieur et contour noir.
            var shade = hovered ? 0.24f : 0.15f;
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(new Vector4(shade, shade, shade, 1)), rounding);
            draw.AddRect(pos + new Vector2(line), pos + size - new Vector2(line), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.14f)), rounding, ImDrawFlags.None, line);
            draw.AddRect(pos, pos + size, ImGui.GetColorU32(new Vector4(0, 0, 0, 1)), rounding, ImDrawFlags.None, line);
            var pad = new Vector2(MathF.Round(size.X * 0.14f));
            paint(draw, pos + pad, pos + size - pad, ImGui.GetColorU32(new Vector4(1, 1, 1, hovered ? 1f : 0.9f)));
            if (hovered) ImGui.SetTooltip(tip);
        }

        ImGui.End();
        ImGui.PopStyleVar(3);
        return result;
    }
}
