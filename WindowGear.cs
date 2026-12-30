using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Pages Vêtements, Armes et Mes skins.
public sealed partial class Window
{
    private static readonly int[] GearOrder = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
    private string search = string.Empty, dyeSearch = string.Empty, skinName = string.Empty;
    private List<Gear>? found; // résultat de la recherche en cours
    private int sure = -1; // skin dont la suppression attend un second clic

    private unsafe void DrawGear()
    {
        var player = Control.GetLocalPlayer();
        if (items() is not { } book || player == null) { Ui.Note("Liste des objets en préparation…"); return; }
        var look = Draft().Look;
        var main = player->DrawData.WeaponData[0].ModelId.Value;
        Ui.Card("Vêtements", "Visible seulement sur ton écran. Les pièces proposées sont celles que la race et le genre choisis peuvent porter.");
        foreach (var slot in GearOrder)
        {
            var real = player->DrawData.EquipmentModelIds[slot].Value;
            var piece = config.DraftOutfit.Gear.GetValueOrDefault(slot);
            PieceRow("piece" + slot, ItemBook.SlotNames[slot], piece, book.Worn(slot, real), book, true,
                () => book.ForSlot(slot).Where(g => book.Allows(g, look.Race, look.Sex)),
                changed => Put(config.DraftOutfit.Gear, slot, changed));

            // Pièce impossible pour cette race ou ce genre : dire ce qui s'affiche à la place.
            book.Dress(slot, real, main, config.DraftOutfit, look.Race, look.Sex, out var refused, out var instead);
            if (slot == ItemBook.Hands && book.Chosen(main, config.DraftOutfit) is { Gear.IsGloves: true } fists) Ui.Note($"Cachés par ton arme : {fists.Gear.Name}.");
            if (refused != null) Ui.Note($"{refused.Name} : impossible pour cette race ou ce genre. {(instead != null ? $"Remplacé par {instead.Name}." : "Pièce retirée, choisis-en une autre.")}", Warm);
        }

        Ui.EndCard();
        if (config.DraftOutfit.Gear.Count > 0)
        {
            Ui.Row("##vrais");
            Ui.FromLeft = true;
            if (Ui.PlaceButton("Reprendre ma vraie tenue")) { config.DraftOutfit.Gear.Clear(); Keep(); }
            Ui.EndRow();
        }
    }

    private static readonly Vector4 Warm = new(1, 0.7f, 0.2f, 1);

    private unsafe void DrawWeapons()
    {
        var player = Control.GetLocalPlayer();
        if (items() is not { } book || player == null) { Ui.Note("Liste des objets en préparation…"); return; }
        var main = book.Weapon(player->DrawData.WeaponData[0].ModelId.Value);
        var off = book.Weapon(player->DrawData.WeaponData[1].ModelId.Value);
        Ui.Card("Arme du job en cours", "Seules les armes de ce job sont proposées. Un choix est retenu par type d'arme : change de job pour choisir les autres.");
        if (main == null) Ui.Note("Aucune arme reconnue en main.");
        else Weapon(main);
        if (off is { TwoHands: false } && off.Category != main?.Category) Weapon(off); // bouclier ou outil secondaire
        Ui.EndCard();

        var others = config.DraftOutfit.Weapons.Where(w => w.Key != main?.Category && w.Key != off?.Category).ToArray();
        if (others.Length == 0) return;
        Ui.Card("Autres jobs", "S'affichent toutes seules quand tu prends le job.");
        foreach (var (category, piece) in others)
            PieceRow("arme" + category, book.CategoryNames.GetValueOrDefault(category, "Arme"), piece, null, book, false,
                () => book.ByCategory.GetValueOrDefault(category) ?? [], changed => Put(config.DraftOutfit.Weapons, category, changed));
        Ui.EndCard();

        void Weapon(Gear real) => PieceRow("arme" + real.Category, book.CategoryNames.GetValueOrDefault(real.Category, "Arme"), config.DraftOutfit.Weapons.GetValueOrDefault(real.Category), real, book, false,
            () => book.ByCategory.GetValueOrDefault(real.Category) ?? [], changed => Put(config.DraftOutfit.Weapons, real.Category, changed));
    }

    private void Put<T>(Dictionary<T, Piece> to, T key, Piece piece) where T : notnull
    {
        if (piece.IsEmpty()) to.Remove(key);
        else to[key] = piece;
        Keep();
    }

    // Une pièce : son image, son nom (clic : la liste), ses deux teintures.
    private void PieceRow(string id, string label, Piece? piece, Gear? real, ItemBook book, bool none, Func<IEnumerable<Gear>> choices, Action<Piece> change)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var side = MathF.Round(44 * scale);
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var chosen = piece?.Item is { } wanted ? book.ById.GetValueOrDefault(wanted) : null;
        var gear = piece?.Item == null ? real : chosen;
        ImGui.PushID(id);

        var dye = MathF.Round(24 * scale);
        var width = Ui.Right - at.X;
        var clicked = ImGui.InvisibleButton("##choisir", new Vector2(MathF.Max(60, width - 2 * (dye + 6 * scale)), side));
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(ImGui.IsItemHovered() ? 0.22f : 0.12f)), 5 * scale);
        if (gear != null) Picture(draw, gear.Icon, at, side);
        var text = at + new Vector2(side + 10 * scale, (side - line * 2) / 2);
        draw.PushClipRect(at, at + new Vector2(width - 2 * (dye + 6 * scale), side), true);
        draw.AddText(text, ImGui.GetColorU32(Ui.Muted), label);
        draw.AddText(text + new Vector2(0, line), ImGui.GetColorU32(piece?.Item != null ? Ui.Gold : Ui.Cream), piece?.Item == 0 ? "Rien" : gear?.Name ?? "Rien");
        draw.PopClipRect();
        if (clicked)
        {
            search = string.Empty;
            found = null;
            ImGui.OpenPopup("choix");
        }

        // Teintures : seulement si la pièce en accepte.
        for (var i = 0; i < (gear?.Dyes ?? 0) && i < 2; i++)
        {
            var corner = at + new Vector2(width - (2 - i) * (dye + 6 * scale) + 6 * scale, (side - dye) / 2);
            ImGui.SetCursorScreenPos(corner);
            var open = ImGui.InvisibleButton("##teinture" + i, new Vector2(dye));
            var value = i == 0 ? piece?.Dye1 : piece?.Dye2;
            var colour = value is { } v ? book.Dyes.FirstOrDefault(d => d.Id == v) : default;
            if (colour.Name != null) draw.AddRectFilled(corner, corner + new Vector2(dye), colour.Color, 4 * scale);
            draw.AddRect(corner, corner + new Vector2(dye), ImGui.GetColorU32(value != null ? Ui.Gold : Ui.Muted), 4 * scale, ImDrawFlags.None, 1.5f * scale);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Teinture {i + 1} : {(value == null ? "celle de ma vraie pièce" : colour.Name ?? "aucune")}");
            if (open) { dyeSearch = string.Empty; ImGui.OpenPopup("teintures" + i); }
            DyeList(i, book, value, picked =>
            {
                var next = piece?.Copy() ?? new Piece();
                if (i == 0) next.Dye1 = picked;
                else next.Dye2 = picked;
                change(next);
            });
        }

        ItemList(none, choices, picked =>
        {
            var next = piece?.Copy() ?? new Piece();
            next.Item = picked;
            change(next);
        });
        ImGui.PopID();
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, side + 2 * scale));
    }

    private static void Picture(ImDrawListPtr draw, uint icon, Vector2 at, float side)
    {
        if (icon != 0 && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture) && texture.GetWrapOrDefault() is { } image)
            draw.AddImage(image.Handle, at + new Vector2(side * 0.04f), at + new Vector2(side * 0.96f));
    }

    // Liste avec recherche. Seules les lignes visibles sont dessinées : il y a plus de 3000 pièces par emplacement.
    private void ItemList(bool none, Func<IEnumerable<Gear>> choices, Action<uint?> pick)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (!ImGui.BeginPopup("choix")) return;
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(420 * scale);
        if (ImGui.InputTextWithHint("##recherche", "Rechercher…", ref search, 60)) found = null;
        found ??= choices().Where(g => Matches(g.Name, search)).ToList();

        if (ImGui.Selectable("Ma vraie pièce")) pick(null);
        if (none && ImGui.Selectable("Rien")) pick(0);
        ImGui.Separator();
        if (ImGui.BeginChild("liste", new Vector2(420, 380) * scale))
        {
            var high = MathF.Round(34 * scale);
            var draw = ImGui.GetWindowDrawList();
            var first = Math.Max(0, (int)(ImGui.GetScrollY() / high));
            var last = Math.Min(found.Count, first + (int)(380 * scale / high) + 2);
            var top = ImGui.GetCursorPos();
            for (var i = first; i < last; i++)
            {
                ImGui.SetCursorPos(top + new Vector2(0, i * high));
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##" + i, false, ImGuiSelectableFlags.None, new Vector2(0, high - ImGui.GetStyle().ItemSpacing.Y)))
                {
                    pick(found[i].Id);
                    ImGui.CloseCurrentPopup();
                }

                Picture(draw, found[i].Icon, at, high - 4 * scale);
                draw.AddText(at + new Vector2(high + 6 * scale, (high - ImGui.GetTextLineHeight()) / 2 - 2 * scale), ImGui.GetColorU32(Ui.Cream), found[i].Name);
            }

            ImGui.SetCursorPos(top);
            ImGui.Dummy(new Vector2(1, found.Count * high));
            if (found.Count == 0) { ImGui.SetCursorPos(top); ImGui.TextDisabled("Aucun résultat"); }
        }

        ImGui.EndChild();
        ImGui.EndPopup();
    }

    private void DyeList(int index, ItemBook book, byte? value, Action<byte?> pick)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (!ImGui.BeginPopup("teintures" + index)) return;
        ImGui.SetNextItemWidth(300 * scale);
        ImGui.InputTextWithHint("##teinture", "Rechercher…", ref dyeSearch, 40);
        if (ImGui.Selectable("Celle de ma vraie pièce", value == null)) pick(null);
        if (ImGui.Selectable("Aucune", value == 0)) pick(0);
        ImGui.Separator();
        if (ImGui.BeginChild("liste", new Vector2(300, 340) * scale))
        {
            var draw = ImGui.GetWindowDrawList();
            var side = ImGui.GetTextLineHeight();
            foreach (var (id, name, colour) in book.Dyes.Where(d => Matches(d.Name, dyeSearch)))
            {
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##" + id, value == id)) { pick(id); ImGui.CloseCurrentPopup(); }
                draw.AddRectFilled(at, at + new Vector2(side * 1.6f, side), colour, 3 * scale);
                draw.AddText(at + new Vector2(side * 1.6f + 8 * scale, 0), ImGui.GetColorU32(Ui.Cream), name);
            }
        }

        ImGui.EndChild();
        ImGui.EndPopup();
    }

    // Tous les mots tapés, dans n'importe quel ordre, sans tenir compte des accents.
    private static bool Matches(string name, string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
        System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);

    // --- Skins enregistrés.

    private void DrawSkins()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Ui.Card("Enregistrer", "Garde l'apparence, la tenue et les armes en cours de réglage.");
        ImGui.SetNextItemWidth(MathF.Max(80, Ui.Right - ImGui.GetCursorScreenPos().X));
        ImGui.InputTextWithHint("##nom", "Nom du skin", ref skinName, 30);
        Ui.Row("##enregistrer");
        Ui.FromLeft = true;
        if (Ui.PlaceButton("Enregistrer comme nouveau skin"))
        {
            var name = skinName.Trim();
            config.Skins.Add(Saved(name.Length > 0 ? name : $"Skin {config.Skins.Count + 1}"));
            skinName = string.Empty;
            touched = true;
        }

        Ui.EndRow();
        Ui.EndCard();

        Ui.Card("Mes skins", "Ils sont dans le panneau des skins, à côté de la mini-carte.");
        if (config.Skins.Count == 0) Ui.Note("Aucun skin pour l'instant.");
        (int From, int To)? move = null;
        var gone = -1;
        for (var i = 0; i < config.Skins.Count; i++)
        {
            var skin = config.Skins[i];
            ImGui.PushID(i);
            var at = ImGui.GetCursorScreenPos();
            var side = ImGui.GetFrameHeight() * 2 + 4 * scale;
            Picture(ImGui.GetWindowDrawList(), FaceIcon(skin.Look), at, side);
            ImGui.SetCursorScreenPos(at + new Vector2(side + 8 * scale, 0));
            ImGui.BeginGroup();
            ImGui.SetNextItemWidth(MathF.Max(80, Ui.Right - ImGui.GetCursorScreenPos().X));
            var name = skin.Name;
            if (ImGui.InputText("##renommer", ref name, 30)) { skin.Name = name; touched = true; }
            if (ImGui.Button("Charger")) Load(skin);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remet ce skin dans les réglages, pour le modifier.");
            ImGui.SameLine();
            if (ImGui.Button("Remplacer")) { config.Skins[i] = Saved(skin.Name); touched = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remplace ce skin par les réglages en cours.");
            ImGui.SameLine();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.ArrowButton("##monter", ImGuiDir.Up)) move = (i, i - 1);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button(sure == i ? "Sûr ?" : "Supprimer"))
            {
                if (sure == i) gone = i;
                else sure = i;
            }
            else if (sure == i && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsItemHovered()) sure = -1;

            ImGui.EndGroup();
            ImGui.Dummy(new Vector2(1, 6 * scale));
            ImGui.PopID();
        }

        Ui.EndCard();
        if (move is { } m) { (config.Skins[m.From], config.Skins[m.To]) = (config.Skins[m.To], config.Skins[m.From]); touched = true; }
        if (gone >= 0) { config.Skins.RemoveAt(gone); sure = -1; touched = true; }
    }

    private SavedSkin Saved(string name) => new() { Name = name, Look = draft!.ToArray(), Outfit = config.DraftOutfit.Copy() };

    // Met un skin enregistré dans les réglages.
    public void Load(SavedSkin skin)
    {
        if (!Look.Check(skin.Look)) return;
        draft = skin.Look.ToArray();
        config.DraftOutfit = skin.Outfit.Copy();
        Keep();
    }

    // Image du visage d'une apparence, dans les tables du jeu.
    public uint FaceIcon(byte[]? look)
    {
        if (!Look.Check(look)) return 0;
        var faces = book.Get(look![4], look[1]).Faces;
        return faces.FirstOrDefault(f => f.Value == look[ChoiceBook.Face], faces.FirstOrDefault()).Icon;
    }

    // Visage montré en ce moment : celui du skin appliqué, sinon le vrai.
    public uint CurrentFace() => FaceIcon(disguise.Wanted?.Look.Bytes ?? Mine());
}
