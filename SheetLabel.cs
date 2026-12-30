using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace JolieMiroir;

// « Métamorphosé ! », en haut à gauche de l'aperçu de la fenêtre « Personnage » du jeu, tant qu'un skin est en place.
// Un clic échange le skin et le vrai personnage dans cette fenêtre seulement : en jeu, rien ne change.
internal sealed unsafe class SheetLabel(Config config, Disguise disguise) : IDisposable
{
    private const string Words = "Métamorphosé !";
    private const float Size = 14;
    private readonly IFontHandle font = Fonts.Make(Size, true);

    public void Dispose() => font.Dispose();

    public void Draw()
    {
        disguise.SheetReal = config.SheetLabel && !config.SheetSkin; // sans le texte, on ne pourrait plus revenir au skin
        if (!config.SheetLabel || disguise.Wanted == null || !Fonts.Ready(font)) return;
        var sheet = (AddonCharacter*)MapButton.Find("Character");
        if (sheet == null || !sheet->IsVisible || sheet->RootNode == null || sheet->Scale <= 0) return;
        var preview = sheet->PreviewController.Component;
        if (preview == null || preview->OwnerNode == null || !Shown((AtkResNode*)preview->OwnerNode)) return;

        var node = (AtkResNode*)preview->OwnerNode;
        var scale = sheet->Scale;
        var at = new Vector2(node->ScreenX, node->ScreenY) + new Vector2(7, 5) * scale;
        using var pushed = Fonts.Push(font, Size * ImGuiHelpers.GlobalScale);
        var high = Size * scale;
        var size = ImGui.CalcTextSize(Words) * (high / ImGui.GetFontSize());
        if (Covered((AtkUnitBase*)sheet, at, at + size)) return;

        at += ImGui.GetMainViewport().Pos;
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        ImGuiHelpers.ForceNextWindowMainViewport();
        var room = new Vector2(MathF.Ceiling(2 * scale)); // place du contour
        ImGui.SetNextWindowPos(at - room);
        ImGui.SetNextWindowSize(size + room * 2);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        var pressed = false;
        var over = false;
        if (ImGui.Begin("##joliemiroirmetamorphose", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            pressed = ImGui.InvisibleButton("##echanger", size + room * 2);
            over = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            var edge = ImGui.GetColorU32(new Vector4(0, 0, 0, 1));
            var thick = MathF.Max(1, MathF.Round(scale));
            for (var x = -1; x <= 1; x++)
                for (var y = -1; y <= 1; y++)
                    if (x != 0 || y != 0) draw.AddText(ImGui.GetFont(), high, at + new Vector2(x, y) * thick, edge, Words);
            draw.AddText(ImGui.GetFont(), high, at, ImGui.GetColorU32(over ? Vector4.One : config.SheetSkin ? Ui.Gold : Ui.Muted), Words);
        }

        ImGui.End();
        ImGui.PopStyleVar(3);

        if (over) ImGui.SetTooltip((config.SheetSkin ? "Clic : voir ton vrai personnage" : "Clic : voir le skin") + "\nSeulement dans cette fenêtre : en jeu, rien ne change.");
        if (!pressed) return;
        config.SheetSkin = !config.SheetSkin;
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    // Un autre onglet peut cacher l'aperçu en cachant seulement ce qui le contient.
    private static bool Shown(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
            if (!node->IsVisible()) return false;
        return true;
    }

    // Une autre fenêtre du jeu est devant : le texte ne passe pas par-dessus.
    private static bool Covered(AtkUnitBase* sheet, Vector2 min, Vector2 max)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return false;
        ref var units = ref manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < Math.Min(units.Count, units.Entries.Length); i++)
        {
            var other = units.Entries[i].Value;
            if (other == null || other == sheet || other->RootNode == null || other->WindowNode == null || !other->IsVisible || !other->WindowNode->IsVisible()) continue;
            // Les onglets de la fenêtre (CharacterStatus, CharacterClass…) sont des éléments à part, posés dessus.
            if (other->HostId == sheet->Id || other->ParentId == sheet->Id || other->NameString.StartsWith("Character") || other->DrawOrderIndex <= sheet->DrawOrderIndex) continue;
            var from = new Vector2(other->X, other->Y);
            var to = from + new Vector2(other->RootNode->Width, other->RootNode->Height) * other->Scale;
            if (min.X < to.X && max.X > from.X && min.Y < to.Y && max.Y > from.Y) return true;
        }

        return false;
    }
}
