using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Utility;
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

    // Rien à l'écran, comme Jolie-Auras : chargement, changement de zone, cinématique, intermission.
    public static bool Hidden()
    {
        var c = Plugin.Condition;
        if (!Plugin.ClientState.IsLoggedIn || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]
            || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene78]) return true;
        // Intermission en défi ou raid : le jeu cache son interface de combat sans lancer de cinématique.
        return c[ConditionFlag.BoundByDuty] && Gone("_ActionBar") && Gone("_ParameterWidget");
    }

    private static bool Gone(string name)
    {
        var addon = Find(name);
        return addon != null && !addon->IsVisible;
    }

    // Clics sur les boutons : la fenêtre, le panneau des skins, un look au hasard, ce qui est mélangé (clic droit sur le dé), la pièce, et ses réglages (clic droit).
    public static (bool Window, bool Panel, bool Surprise, bool Mix, bool Coin, bool CoinSet) Draw(Config config, float wait, float coinWait)
    {
        if ((!config.ShowButton && !config.ShowSkinButton && !config.ShowDieButton && !config.ShowCoinButton) || Hidden()) return default;
        // Les boutons suivent la mini-carte (place et taille) ; carte cachée, boutons cachés.
        var map = Find("_NaviMap");
        if (map == null || map->RootNode == null || !map->IsVisible) return default;
        var scale = map->Scale;
        var size = new Vector2(MathF.Round(Math.Clamp(config.ButtonSize, 16, 64) * scale));
        var corner = new Vector2(map->X, map->Y) + new Vector2(map->RootNode->Width, map->RootNode->Height) * scale;
        var at = ImGui.GetMainViewport().Pos + corner - size + new Vector2(config.ButtonX, config.ButtonY) * scale;
        var (window, panel, surprise, mix, coin, coinSet) = (false, false, false, false, false, false);
        var step = size.X + 2 * scale;
        var along = config.SkinButtonSide switch { 1 => new Vector2(step, 0), 2 => new Vector2(0, -step), 3 => new Vector2(0, step), _ => new Vector2(-step, 0) };
        // Jolie-UI range les boutons des trois plugins en colonne, collés au cadre de la carte.
        var column = Column(new[] { config.ShowButton, config.ShowSkinButton, config.ShowDieButton, config.ShowCoinButton }.Count(b => b));
        if (column.W > 0)
        {
            size = new Vector2(MathF.Round(column.W * scale));
            step = size.X + 2 * scale;
            at = ImGui.GetMainViewport().Pos + new Vector2(map->X, map->Y) + new Vector2(column.X * scale - size.X, column.Y * scale - size.Y - column.Z * step);
            along = new Vector2(0, -step);
        }

        if (config.ShowButton && Plugin.Flower("fleur") is { } flower)
            window = MapSquare("##joliemiroirbouton", at, size, scale, "Jolie-Miroir : clic pour ouvrir ou fermer la fenêtre", Picture(flower));
        if (config.ShowButton) at += along;

        if (config.ShowSkinButton && Plugin.Flower("masque") is { } mask)
            panel = MapSquare("##joliemiroirskins", at, size, scale, "Jolie-Miroir : clic pour ouvrir ou fermer le panneau des skins", Picture(mask));
        if (config.ShowSkinButton) at += along;

        if (config.ShowDieButton && Plugin.Flower("de") is { } die)
            surprise = MapSquare("##joliemiroirsurprise", at, size, scale, (wait > 0 ? $"Jolie-Miroir : surprise en recharge\n{Window.LeftWords(wait)}" : "Jolie-Miroir : clic pour un look au hasard, tout de suite") + "\nClic droit : choisir ce qui est mélangé", (draw, min, max, tint) =>
            {
                Picture(die)(draw, min, max, tint);
                Veil(draw, min, wait, config.SurpriseWait);
            }, out mix);
        if (config.ShowDieButton) at += along;

        if (config.ShowCoinButton && Plugin.Flower("piece") is { } piece)
        {
            coin = MapSquare("##joliemiroirpiece", at, size, scale, (coinWait > 0 ? $"Jolie-Miroir : pièce en recharge\n{Window.LeftWords(coinWait)}" : $"{Window.CoinTitle} : clic pour prendre l'apparence d'un PNJ pendant {config.CoinMinutes} min") + "\nClic droit : ses réglages", (draw, min, max, tint) =>
            {
                Picture(piece)(draw, min, max, tint);
                Veil(draw, min, coinWait, config.CoinWait);
            }, out coinSet);
        }

        return (window, panel, surprise, mix, coin, coinSet);

        // En recharge : un voile qui descend jusqu'à disparaître.
        void Veil(ImDrawListPtr draw, Vector2 min, float left, int whole)
        {
            if (left <= 0) return;
            var pad = min - new Vector2(MathF.Round(size.X * 0.14f));
            var part = Math.Clamp(left / Math.Max(1, whole), 0, 1);
            draw.AddRectFilled(pad + new Vector2(0, size.Y * (1 - part)), pad + size, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.65f)), Math.Max(2f, size.X * 0.1f));
            Recharge.Write(draw, pad, size.X, left);
        }

        static Action<ImDrawListPtr, Vector2, Vector2, uint> Picture(ImTextureID image) =>
            (draw, min, max, tint) => draw.AddImage(image, min - (max - min) * 0.12f, max + (max - min) * 0.12f, Vector2.Zero, Vector2.One, tint);
    }

    private static readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string, int, Vector4> Columned = Plugin.PluginInterface.GetIpcSubscriber<string, int, Vector4>("JolieUI.Buttons");

    // La place donnée par Jolie-UI : bord droit, bas, rang, taille. Taille 0 : la nôtre reste.
    private static Vector4 Column(int count)
    {
        try { return Columned.HasFunction ? Columned.InvokeFunc("JolieMiroir", count) : default; }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcError) { return default; } // parti entre-temps
    }

    public static AtkUnitBase* Find(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    // Un bouton de la mini-carte : fond, liserés, image et info-bulle. Vrai au clic.
    private static bool MapSquare(string id, Vector2 rectMin, Vector2 size, float scale, string tip, Action<ImDrawListPtr, Vector2, Vector2, uint> paint) =>
        MapSquare(id, rectMin, size, scale, tip, paint, out _);

    private static bool MapSquare(string id, Vector2 rectMin, Vector2 size, float scale, string tip,
        Action<ImDrawListPtr, Vector2, Vector2, uint> paint, out bool right)
    {
        var result = right = false;
        rectMin = new Vector2(MathF.Round(rectMin.X), MathF.Round(rectMin.Y));

        // Toujours là tant que la mini-carte est affichée, même par-dessus une fenêtre du jeu (la grande carte, surtout).
        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(rectMin);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin(id, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            var pos = ImGui.GetCursorScreenPos();
            result = ImGui.InvisibleButton("##jabtn", size);
            right = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var rounding = Math.Max(2f, size.X * 0.1f);
            var line = Math.Max(1f, scale);
            // Les couleurs du thème : son fond, son filet, et le contour noir. Angles droits là où ses cadres le sont.
            if (Theme.On) rounding = 0;
            var back = Theme.On ? Ui.BackColor : new Vector4(0.15f, 0.15f, 0.15f, 1);
            if (hovered) back = Vector4.Lerp(back, Ui.Gold, 0.16f);
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(back with { W = Theme.On ? 0.9f : 1 }), rounding);
            draw.AddRect(pos + new Vector2(line), pos + size - new Vector2(line), ImGui.GetColorU32(Ui.Gold with { W = hovered ? 1 : 0.6f }), rounding, ImDrawFlags.None, line);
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
