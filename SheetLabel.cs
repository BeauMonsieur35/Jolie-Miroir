using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace JolieMiroir;

// « Métamorphosé ! », en haut à gauche de l'aperçu de la fenêtre « Personnage » du jeu, tant qu'un skin est en place. Un clic le retire.
internal sealed unsafe class SheetLabel(Disguise disguise) : IDisposable
{
    private const string Words = "Métamorphosé !";
    private const float Size = 18;
    private readonly IFontHandle font = Fonts.Make(Size, true);

    public void Dispose() => font.Dispose();

    public void Draw()
    {
        if (disguise.Wanted == null || !Fonts.Ready(font)) return;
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
        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSize(size + new Vector2(2));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        var pressed = false;
        var over = false;
        if (ImGui.Begin("##joliemiroirmetamorphose", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            pressed = ImGui.InvisibleButton("##retirer", size);
            over = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            draw.AddText(ImGui.GetFont(), high, at + new Vector2(1), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.9f)), Words);
            draw.AddText(ImGui.GetFont(), high, at, ImGui.GetColorU32(over ? Vector4.One : Ui.Gold), Words);
        }

        ImGui.End();
        ImGui.PopStyleVar(3);

        var why = over || pressed ? disguise.Blocked(null) : null;
        if (over) ImGui.SetTooltip(why ?? "Clic : retirer le skin");
        if (pressed && why == null) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(null));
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
