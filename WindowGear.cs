using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Pages Vêtements, Armes, et Skins et tenues.
public sealed partial class Window
{
    private const int TileColumns = 5; // deux rangées de cinq : de grandes images
    private static readonly int[] GearOrder = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
    private const int GearColumns = 6; // avec l'accessoire de visage : deux rangées
    private string search = string.Empty, dyeSearch = string.Empty, skinName = string.Empty;
    private List<Gear>? found; // contenu de la grille
    private int era; // extension montrée : 0 toutes, puis dans l'ordre de sortie
    private uint artefact; // job dont on montre les armures ; 0 : celui du personnage
    private const int JobTab = 2; // place de « JOB » dans la rangée des extensions
    private (string, string, bool, int, int, int, uint) foundKey; // ce qui a servi à le calculer
    private bool favorites; // la grille ne montre que les étoiles
    private int gearSlot;
    private uint weaponKind, mainKind; // type d'arme choisi, et celui en main à la dernière image
    private int sure = -1; // skin dont la suppression attend un second clic

    private unsafe void DrawGear()
    {
        var player = Control.GetLocalPlayer();
        if (items() is not { } book || player == null) { Ui.Note("Liste des objets en préparation…"); return; }
        var look = Draft().Look;
        var main = player->DrawData.WeaponData[0].ModelId.Value;
        var outfit = config.DraftOutfit;
        Ui.Card("Vêtements", "Visible seulement sur ton écran. Les pièces proposées sont celles que la race et le genre choisis peuvent porter. Survole une pièce pour l'essayer dans l'aperçu, clique pour la choisir. Clic droit sur une pièce : met toute sa tenue, et vide les emplacements qu'elle n'a pas.");
        var width = Ui.Right - ImGui.GetCursorScreenPos().X;
        foreach (var slot in GearOrder)
        {
            var piece = outfit.Gear.GetValueOrDefault(slot);
            var worn = book.Worn(slot, player->DrawData.EquipmentModelIds[slot].Value);
            if (Tile(slot, GearColumns, width, Shown(book, piece, worn), piece != null, slot == gearSlot, ItemBook.SlotNames[slot], true, out var removed))
                gearSlot = slot;

            // La croix enlève d'abord ton choix ; sur ta pièce de base, elle vide l'emplacement.
            if (removed)
            {
                if (piece != null) outfit.Gear.Remove(slot);
                else outfit.Gear[slot] = new Piece { Item = 0 };
                Keep();
            }
            else if (rightTile && Shown(book, piece, worn) is { } whole && whole != ItemBook.Foreign) WearAll(book, whole);
        }

        const int face = ItemBook.Face;
        var facePiece = outfit.Gear.GetValueOrDefault(face);
        var carried = book.ById.GetValueOrDefault(ItemBook.FaceId(disguise.OwnFace));
        if (Tile(face, GearColumns, width, Shown(book, facePiece, carried), facePiece != null, gearSlot == face, ItemBook.SlotNames[face], true, out var dropped)) gearSlot = face;
        if (dropped)
        {
            if (facePiece != null) outfit.Gear.Remove(face);
            else outfit.Gear[face] = new Piece { Item = 0 };
            Keep();
        }

        // Sacs et ailes : rien à montrer tant que tu n'as rien choisi.
        const int dos = ItemBook.Back;
        var backPiece = outfit.Gear.GetValueOrDefault(dos);
        if (Tile(dos, GearColumns, width, Shown(book, backPiece, null), backPiece != null, gearSlot == dos, ItemBook.SlotNames[dos], true, out var unloaded)) gearSlot = dos;
        if (unloaded) { outfit.Gear.Remove(dos); Keep(); }

        var place = gearSlot;
        var own = place == face ? carried : place == dos ? null : book.Worn(place, player->DrawData.EquipmentModelIds[place].Value);
        Selected("piece" + place, ItemBook.SlotNames[place], outfit.Gear.GetValueOrDefault(place), own, book, (to, changed) => Put(to.Gear, place, changed), () => DyeAll(book, place));

        if (place == dos) Ui.Note(disguise.BackTrouble ?? "Se voit en jeu après « Appliquer », pas dans l'aperçu. Retiré sur une monture, en mode pose et pendant les cinématiques.", disguise.BackTrouble == null ? null : Warm);

        // Copie ce que porte ton personnage : la tenue reste la même si tu changes ensuite de mirage.
        if (ImGui.Button("Vêtements actuels"))
        {
            CopyGear(book, ref player->DrawData, outfit, false);

            Keep();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copie la tenue que tu portes en ce moment, mirages et teintures compris.");
        ImGui.SameLine();
        if (ImGui.Button("Retirer les teintures")) Undye(book);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remet la couleur d'origine de tous les vêtements et des armes.\nEn jeu, rien ne change avant « Appliquer ».");

        // Pièce impossible pour cette race ou ce genre : dire ce qui s'affiche à la place.
        foreach (var slot in GearOrder)
        {
            book.Dress(slot, player->DrawData.EquipmentModelIds[slot].Value, main, outfit, look.Race, look.Sex, out var refused, out var instead);
            if (refused != null) Ui.Note($"{refused.Name} : impossible pour cette race ou ce genre. {(instead != null ? $"Remplacé par {instead.Name}." : "Pièce retirée, choisis-en une autre.")}", Warm);
        }

        if (place == ItemBook.Hands && book.Chosen(main, outfit) is { Gear.IsGloves: true } fists) Ui.Note($"Cachés par ton arme : {fists.Gear.Name}.");
        Ui.EndCard();

        Grid("piece" + place, look, () => book.ForSlot(place).Where(g => book.Allows(g, look.Race, look.Sex)), outfit.Gear.GetValueOrDefault(place), own, (to, changed) => Put(to.Gear, place, changed));
    }

    private static readonly Vector4 Warm = new(1, 0.7f, 0.2f, 1);

    private unsafe void DrawWeapons()
    {
        var player = Control.GetLocalPlayer();
        if (items() is not { } book || player == null) { Ui.Note("Liste des objets en préparation…"); return; }
        var main = book.Weapon(player->DrawData.WeaponData[0].ModelId.Value);
        var off = book.Weapon(player->DrawData.WeaponData[1].ModelId.Value);
        if (off is { TwoHands: true } || off?.Category == main?.Category) off = null; // seulement un bouclier ou un outil secondaire
        var outfit = config.DraftOutfit;

        // L'arme en main et la main gauche. Les choix faits pour d'autres jobs restent gardés, sans être montrés.
        var kinds = new List<(uint Category, Gear Real)>();
        if (main != null) kinds.Add((main.Category, main));
        if (off != null) kinds.Add((off.Category, off));

        // Changement de job : la grille passe à la nouvelle arme.
        if ((main?.Category ?? 0) != mainKind) weaponKind = mainKind = main?.Category ?? 0;
        if (kinds.Count > 0 && kinds.All(k => k.Category != weaponKind)) weaponKind = kinds[0].Category;

        Ui.Card("Armes", "Seulement celles du job en cours. Chaque job retrouve l'arme que tu lui as choisie. Survole une arme pour l'essayer dans l'aperçu, clique pour la choisir.");
        if (main == null) Ui.Note("Aucune arme reconnue en main.");
        if (kinds.Count == 0) { Ui.EndCard(); return; }
        var width = Ui.Right - ImGui.GetCursorScreenPos().X;
        for (var i = 0; i < kinds.Count; i++)
        {
            var piece = outfit.Weapons.GetValueOrDefault(kinds[i].Category);
            if (Tile(i, TileColumns, width, Shown(book, piece, kinds[i].Real), piece != null, kinds[i].Category == weaponKind, book.CategoryNames.GetValueOrDefault(kinds[i].Category, "Arme"), false, out var removed)) weaponKind = kinds[i].Category;
            if (removed) { outfit.SetArm(kinds[i].Category, null); Keep(); }
        }

        var kind = weaponKind;
        var real = kinds.First(k => k.Category == kind).Real;
        Selected("arme" + kind, book.CategoryNames.GetValueOrDefault(kind, "Arme"), outfit.Weapons.GetValueOrDefault(kind), real, book, (to, changed) => to.SetArm(kind, changed));
        Ui.EndCard();
        Grid("arme" + kind, Draft().Look, () => book.ByCategory.GetValueOrDefault(kind) ?? [], outfit.Weapons.GetValueOrDefault(kind), real, (to, changed) => to.SetArm(kind, changed));
    }

    // Objet montré pour un choix ; null : rien.
    private static Gear? Shown(ItemBook book, Piece? piece, Gear? real) => piece?.Item is { } id ? book.ById.GetValueOrDefault(id) : piece?.Model != null ? ItemBook.Foreign : real;

    internal static Piece With(Piece? piece, int kind, uint? value)
    {
        var next = piece?.Copy() ?? new Piece();
        if (kind == 0)
        {
            // Autre objet : les teintures copiées du mirage restent avec l'ancien, celles choisies à la main suivent.
            if (value != next.Item)
            {
                if ((next.Copied & 1) != 0) next.Dye1 = null;
                if ((next.Copied & 2) != 0) next.Dye2 = null;
                next.Copied = 0;
            }

            (next.Item, next.Model, next.Off) = (value, null, null);
        }
        else if (kind == 1) (next.Dye1, next.Copied) = ((byte?)value, next.Copied & ~1);
        else (next.Dye2, next.Copied) = ((byte?)value, next.Copied & ~2);
        return next;
    }

    // Case de la rangée du haut : un emplacement ou un type d'arme. Contour doré : choisi par toi ;
    // la croix rouge du coin enlève alors ce choix, teintures comprises. strip : la croix est aussi sur la pièce de base, pour la retirer,
    // et un emplacement vidé montre un + pour la remettre.
    private static bool Tile(int index, int columns, float width, Gear? gear, bool changed, bool open, string name, bool strip, out bool removed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 4 * scale;
        var side = MathF.Floor((width - gap * (columns - 1)) / columns);
        if (index % columns != 0) ImGui.SameLine(0, gap);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##case" + index, new Vector2(side));
        rightTile = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(open || ImGui.IsItemHovered() ? 0.28f : 0.12f)), 5 * scale);
        if (gear == ItemBook.Foreign)
        {
            const string npc = "PNJ"; // pas d'icône d'objet pour elle
            draw.AddText(at + (new Vector2(side) - ImGui.CalcTextSize(npc)) / 2, ImGui.GetColorU32(Ui.Cream), npc);
        }
        else if (gear != null) { Picture(draw, gear.Icon, at, side); Crosses(draw, gear, at, side); }
        else if (strip && index == ItemBook.Face) { if (Plugin.Flower("lunettes") is { } empty) draw.AddImage(empty, at + new Vector2(side * 0.04f), at + new Vector2(side * 0.96f), Vector2.Zero, Vector2.One, 0x99FFFFFF); }
        else if (strip) Picture(draw, index == ItemBook.Back ? 8037 : ItemBook.EmptyIcons[index], at, side, 0x99FFFFFF);
        if (changed) draw.AddRect(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Gold), 5 * scale, ImDrawFlags.None, 1.5f * scale);
        if (open) draw.AddRectFilled(at + new Vector2(side * 0.15f, side + 1 * scale), at + new Vector2(side * 0.85f, side + 4 * scale), ImGui.GetColorU32(Ui.StripColor), 2 * scale);
        var hovered = ImGui.IsItemHovered();
        var onCross = false;
        var emptied = strip && changed && gear == null;
        if (changed || strip && gear != null)
        {
            var radius = MathF.Max(6 * scale, side * 0.17f);
            var middle = at + new Vector2(side - radius, radius);
            onCross = hovered && Vector2.Distance(ImGui.GetIO().MousePos, middle) <= radius + 2 * scale;
            draw.AddCircleFilled(middle, radius, ImGui.GetColorU32((emptied ? new Vector4(0.2f, 0.62f, 0.32f, 1) : new Vector4(0.82f, 0.13f, 0.16f, 1)) * (onCross ? 1.25f : 1)));
            draw.AddCircle(middle, radius, 0xFF000000, 0, scale);
            var arm = radius * 0.42f;
            var (one, two) = emptied ? (new Vector2(arm * 1.3f, 0), new Vector2(0, arm * 1.3f)) : (new Vector2(arm), new Vector2(arm, -arm));
            draw.AddLine(middle - one, middle + one, 0xFFFFFFFF, 1.8f * scale);
            draw.AddLine(middle - two, middle + two, 0xFFFFFFFF, 1.8f * scale);
        }

        if (hovered && !onCross && gear != null && gear != ItemBook.Foreign) GearTip(gear, name);
        else if (hovered) ImGui.SetTooltip(onCross ? changed ? $"{name} : remettre ma vraie apparence" : $"{name} : retirer" : $"{name} : {gear?.Name ?? "rien"}");
        removed = clicked && onCross;
        return clicked && !onCross;
    }

    private static bool rightTile; // clic droit sur la dernière case dessinée

    // Met toute la tenue d'une pièce ; les emplacements qu'elle n'a pas sont vidés. Pièce de plusieurs tenues : la suivante à chaque clic.
    private void WearAll(ItemBook book, Gear gear)
    {
        var sets = Sets(book, gear);
        if (sets.Count == 0) return;
        var now = config.DraftOutfit.Gear;
        var at = 0;
        for (var i = 0; i < sets.Count; i++)
            if (GearOrder.All(slot => now.GetValueOrDefault(slot)?.Item == sets[i].Pieces.GetValueOrDefault(slot))) at = (i + 1) % sets.Count;
        foreach (var slot in GearOrder)
            now[slot] = sets[at].Pieces.TryGetValue(slot, out var id) ? With(now.GetValueOrDefault(slot), 0, id) : new Piece { Item = 0 };
        Keep();
    }

    // Seulement les tenues que la race et le genre choisis peuvent porter en entier.
    private List<Ensemble> Sets(ItemBook book, Gear gear) => book.Ensembles(gear).Where(s => s.Pieces.Values.All(id => book.Allows(book.ById[id], (draft![4] + 1) / 2, draft[1]))).ToList();

    private string SetWords(ItemBook book, Gear gear)
    {
        var sets = Sets(book, gear);
        if (sets.Count == 0) return string.Empty;
        var first = sets[0];
        return "Clic droit : toute la tenue" + (first.Name.Length > 0 ? $" « {first.Name} »" : string.Empty) + $", {first.Pieces.Count} pièces" + (sets.Count > 1 ? $" (et {sets.Count - 1} autre{(sets.Count > 2 ? "s" : string.Empty)})" : string.Empty);
    }

    private static void Put<T>(Dictionary<T, Piece> to, T key, Piece piece) where T : notnull
    {
        if (piece.IsEmpty()) to.Remove(key);
        else to[key] = piece;
    }

    // Montre un essai dans l'aperçu. Le même essai garde le même objet : l'aperçu ne repart pas à chaque image.
    private void Try(string id, uint? value, int kind, Piece piece, Action<Outfit, Piece> put)
    {
        if (triedSkin == null || triedKey != (id, value, kind))
        {
            var outfit = config.DraftOutfit.Copy();
            put(outfit, piece);
            triedSkin = new Skin(Draft().Look, outfit, config.DraftVoice);
            triedKey = (id, value, kind);
        }

        tried = triedSkin;
    }

    // Sous les images : le nom de la pièce choisie, et ses teintures.
    private void Selected(string id, string label, Piece? piece, Gear? real, ItemBook book, Action<Outfit, Piece> put, Action? all = null)
    {
        void Change(Piece next) { put(config.DraftOutfit, next); Keep(); }

        var scale = ImGuiHelpers.GlobalScale;
        var gear = Shown(book, piece, real);
        ImGui.PushID(id);
        ImGui.Dummy(new Vector2(1, 3 * scale));
        var at = ImGui.GetCursorScreenPos();
        var width = Ui.Right - at.X;
        var line = ImGui.GetTextLineHeight();
        var dye = MathF.Round(24 * scale);
        var dyes = Math.Min(gear?.Dyes ?? 0, 2);
        var high = MathF.Max(dye, line * 2);
        const string allWords = "À tout";
        var allSize = new Vector2(ImGui.CalcTextSize(allWords).X + ImGui.GetStyle().FramePadding.X * 2, dye);
        var end = width - (all != null && dyes > 0 ? allSize.X + 6 * scale : 0); // fin des carrés de teinture
        var draw = ImGui.GetWindowDrawList();
        var words = dyes == 0 ? string.Empty : dyes == 1 ? "Teinture :" : "Teintures :";
        var wordsWide = dyes == 0 ? 0 : ImGui.CalcTextSize(words).X + 4 * scale;
        var wordsAt = at + new Vector2(end - dyes * (dye + 6 * scale) - wordsWide, (high - line) / 2);
        if (dyes > 0) draw.AddText(wordsAt, ImGui.GetColorU32(Ui.Cream), words);
        draw.PushClipRect(at, new Vector2(wordsAt.X - 6 * scale, at.Y + high), true);
        draw.AddText(at, ImGui.GetColorU32(Ui.Muted), label);
        draw.AddText(at + new Vector2(0, line), ImGui.GetColorU32(piece?.Item != null || piece?.Model != null ? Ui.Gold : Ui.Cream), gear?.Name ?? "Rien");
        draw.PopClipRect();

        // Teintures : seulement si la pièce en accepte.
        for (var i = 0; i < dyes; i++)
        {
            var corner = at + new Vector2(end - (dyes - i) * (dye + 6 * scale) + 6 * scale, (high - dye) / 2);
            ImGui.SetCursorScreenPos(corner);
            var open = ImGui.InvisibleButton("##teinture" + i, new Vector2(dye));
            var value = i == 0 ? piece?.Dye1 : piece?.Dye2;
            var colour = value is { } v ? book.Dyes.FirstOrDefault(d => d.Id == v) : default;
            if (colour.Name != null) draw.AddRectFilled(corner, corner + new Vector2(dye), colour.Color, 4 * scale);
            draw.AddRect(corner, corner + new Vector2(dye), ImGui.GetColorU32(value != null ? Ui.Gold : Ui.Muted), 4 * scale, ImDrawFlags.None, 1.5f * scale);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Teinture {i + 1} : {(value == null ? piece?.Item != null ? "aucune" : "inchangée" : colour.Name ?? "aucune")}");
            if (open) { dyeSearch = string.Empty; ImGui.OpenPopup("teintures" + i); }
            var kind = i + 1;
            DyeList(i, book, value, picked => Change(With(piece, kind, picked)), over => Try(id, over, kind, With(piece, kind, over), put));
        }

        if (all != null && dyes > 0)
        {
            ImGui.SetCursorScreenPos(at + new Vector2(width - allSize.X, (high - dye) / 2));
            if (ImGui.Button(allWords, allSize)) all();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(dyes == 1 ? "Met cette teinture sur toute la tenue." : "Met ces deux teintures sur toute la tenue.\nUne pièce qui n'en accepte qu'une prend la première.");
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, high));
        ImGui.PopID();
    }

    // Les teintures d'une pièce, telles qu'on les voit, sur tous les vêtements qui se teignent. Une pièce à une teinture ne change pas la seconde des autres.
    private unsafe void DyeAll(ItemBook book, int from)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return;
        var gear = config.DraftOutfit.Gear;
        var model = player->DrawData.EquipmentModelIds[from].Value;
        var source = gear.GetValueOrDefault(from);
        var count = Shown(book, source, book.Worn(from, model))?.Dyes ?? 0;
        if (count < 1) return;
        var worn = source?.Item == null ? model : 0; // un objet choisi n'a pas les teintures du mirage
        var (one, two) = (source?.Dye1 ?? (byte)(worn >> 24), source?.Dye2 ?? (byte)(worn >> 32));
        foreach (var slot in GearOrder)
        {
            var piece = gear.GetValueOrDefault(slot);
            var dyes = Shown(book, piece, book.Worn(slot, player->DrawData.EquipmentModelIds[slot].Value))?.Dyes ?? 0;
            if (dyes < 1) continue;
            piece = With(piece, 1, one);
            if (dyes > 1 && count > 1) piece = With(piece, 2, two);
            gear[slot] = piece;
        }

        Keep();
    }

    // Plus aucune teinture, ni sur les vêtements ni sur les armes : celles des vraies pièces aussi. Une pièce qui ne se teint pas reste comme elle est.
    private unsafe void Undye(ItemBook book)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return;
        var outfit = config.DraftOutfit;
        foreach (var slot in GearOrder)
        {
            var piece = outfit.Gear.GetValueOrDefault(slot);
            if (Plain(piece, book.Worn(slot, player->DrawData.EquipmentModelIds[slot].Value)) is { } bare) outfit.Gear[slot] = bare;
        }

        var held = new[] { book.Weapon(player->DrawData.WeaponData[0].ModelId.Value), book.Weapon(player->DrawData.WeaponData[1].ModelId.Value) }.OfType<Gear>().DistinctBy(g => g.Category).ToDictionary(g => g.Category);
        foreach (var kind in outfit.Weapons.Keys.Concat(held.Keys).Distinct().ToList())
            if (Plain(outfit.Weapons.GetValueOrDefault(kind), held.GetValueOrDefault(kind)) is { } bare) outfit.SetArm(kind, bare);
        Keep();

        Piece? Plain(Piece? piece, Gear? real)
        {
            var dyes = piece?.Model != null ? 2 : Shown(book, piece, real)?.Dyes ?? 0;
            if (dyes < 1) return null;
            piece = With(piece, 1, 0);
            return dyes > 1 ? With(piece, 2, 0) : piece;
        }
    }

    // Pièce qui se teint : une petite croix par teinture possible, comme dans le jeu, dans le coin bas gauche.
    private static void Crosses(ImDrawListPtr draw, Gear gear, Vector2 at, float side)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var arm = MathF.Round(MathF.Max(3 * scale, side * 0.06f)); // du milieu au bout d'une branche
        for (var i = 0; i < Math.Min(gear.Dyes, 2); i++) DyeCross(draw, at + new Vector2(MathF.Round(arm * 1.7f + i * arm * 3), MathF.Round(side - arm * 1.7f)), arm, i);
    }

    // Bleue pour la première teinture, rose pour la seconde.
    private static void DyeCross(ImDrawListPtr draw, Vector2 middle, float arm, int which)
    {
        var half = MathF.Max(0.75f * ImGuiHelpers.GlobalScale, arm * 0.27f); // demi-épaisseur
        var edge = MathF.Max(1, ImGuiHelpers.GlobalScale);
        Cross(middle, arm + edge, half + edge, 0xD0000000);
        Cross(middle, arm, half, ImGui.GetColorU32(which == 0 ? new Vector4(0.35f, 0.78f, 1, 1) : new Vector4(1, 0.5f, 0.78f, 1)));

        void Cross(Vector2 middle, float length, float thick, uint colour)
        {
            draw.AddRectFilled(middle - new Vector2(length, thick), middle + new Vector2(length, thick), colour);
            draw.AddRectFilled(middle - new Vector2(thick, length), middle + new Vector2(thick, length), colour);
        }
    }

    private static void Picture(ImDrawListPtr draw, uint icon, Vector2 at, float side, uint tint = 0xFFFFFFFF)
    {
        if (icon != 0 && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture) && texture.GetWrapOrDefault() is { } image)
            draw.AddImage(image.Handle, at + new Vector2(side * 0.04f), at + new Vector2(side * 0.96f), Vector2.Zero, Vector2.One, tint);
    }

    // Menu déroulant des jobs ; au départ, celui du personnage.
    private unsafe void JobList(ItemBook book)
    {
        if (book.Jobs.Count == 0) return;
        if (book.Jobs.All(j => j.Id != artefact))
        {
            var player = Control.GetLocalPlayer();
            var mine = player == null ? 0u : player->ClassJob;
            artefact = book.Jobs.Exists(j => j.Id == mine) ? mine : book.Jobs[0].Id;
        }

        Ui.Row("Armures de");
        Ui.List(book.Jobs.Find(j => j.Id == artefact).Name, () =>
        {
            var side = ImGui.GetTextLineHeight();
            var role = -1;
            foreach (var job in Roster(book))
            {
                if (job.Role != role)
                {
                    if (role >= 0) ImGui.Spacing();
                    role = job.Role;
                    ImGui.TextColored(Ui.Gold, Roles[role]);
                    ImGui.Separator();
                }

                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##job" + job.Id, job.Id == artefact)) artefact = job.Id;
                if (ImGui.IsWindowAppearing() && job.Id == artefact) ImGui.SetScrollHereY();
                Picture(ImGui.GetWindowDrawList(), job.Icon, at, side);
                ImGui.GetWindowDrawList().AddText(at + new Vector2(side * 1.4f, 0), ImGui.GetColorU32(job.Id == artefact ? Ui.Gold : Ui.Cream), job.Name);
            }
        }, 0, "jobs");
        Ui.EndRow();
    }

    // Grille d'images. Seules les rangées visibles sont dessinées : il y a plus de 3000 pièces par emplacement.
    private void Grid(string id, Look look, Func<IEnumerable<Gear>> choices, Piece? piece, Gear? real, Action<Outfit, Piece> put)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Ui.Card("Choisir");
        var button = ImGui.CalcTextSize("Favoris").X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetFrameHeight();
        Ui.Search("##recherche", ref search, MathF.Max(80, Ui.Right - ImGui.GetCursorScreenPos().X - button - ImGui.GetStyle().ItemSpacing.X));
        ImGui.SameLine();
        ImGui.Checkbox("Favoris", ref favorites);

        var sorted = id is not ("piece10" or "piece11"); // un accessoire n'a pas d'extension connue
        if (sorted)
        {
            // Les armes sont déjà rangées par job : pas de « JOB » pour elles.
            var gears = id.StartsWith("piece", StringComparison.Ordinal);
            string[] eras = gears ? ["Tout", "MOG", "JOB", "ARR", "HW", "SB", "ShB", "EW", "DT"] : ["Tout", "MOG", "ARR", "HW", "SB", "ShB", "EW", "DT"];
            if (!gears && era == JobTab) era = 0;
            var at = !gears && era > JobTab ? era - 1 : era;
            Ui.Row("##extension");
            if (Ui.Segments(ref at, eras, 0, "extension")) era = !gears && at >= JobTab ? at + 1 : at;
            var (corner, end) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax()); // le dernier bouton
            var one = end.X - corner.X + 2;
            var over = (int)MathF.Floor((ImGui.GetIO().MousePos.X - (end.X + 2 - one * eras.Length)) / one);
            if (over >= 1 && over < eras.Length && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(new Vector2(end.X - one * eras.Length, corner.Y), end))
            {
                var place = !gears && over >= JobTab ? over + 1 : over;
                ImGui.SetTooltip(place == JobTab ? "Armures d'artefact du job choisi" : ItemBook.Eras[place < JobTab ? place - 1 : place - 2]);
            }

            Ui.EndRow();
            if (era == JobTab && items() is { } jobs) JobList(jobs);
        }

        var only = sorted && era == JobTab ? items()?.Jobs.Find(j => j.Id == artefact).Categories : null;
        var wantedEra = !sorted || era is 0 or JobTab ? -1 : era < JobTab ? era - 1 : era - 2;
        var key = (id, search, favorites, (int)look.Race, (int)look.Sex, era, artefact);
        var fresh = found == null || foundKey != key;
        if (fresh)
        {
            var words = Gear.Flat(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            found = choices().Where(g => (wantedEra < 0 || g.Era == wantedEra) && (only == null || only.Contains(g.Jobs)) && (!favorites || config.Favorites.Contains(g.Id)) && words.All(w => g.Plain.Contains(w, StringComparison.Ordinal))).ToList();
            twins.Clear();
            if (sorted) found = Unique(found);
            foundKey = key;
        }

        var list = found!;
        var size = new Vector2(Ui.Right - ImGui.GetCursorScreenPos().X, MathF.Max(170 * scale, ImGui.GetContentRegionAvail().Y - 24 * scale)); // reste le bas du cadre
        if (ImGui.BeginChild("grille", size, false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (fresh) ImGui.SetScrollY(0);
            const int columns = 6;
            var space = MathF.Round(6 * scale);
            // La largeur de la barre de défilement est toujours réservée : la taille ne saute pas pendant une recherche.
            var side = MathF.Max(16 * scale, MathF.Floor((size.X - ImGui.GetStyle().ScrollbarSize - space * columns) / columns));
            var step = side + space;
            var rows = (list.Count + columns - 1) / columns;
            var top = ImGui.GetCursorPos();
            var first = Math.Max(0, (int)(ImGui.GetScrollY() / step));
            var last = Math.Min(list.Count, (first + (int)(size.Y / step) + 2) * columns);
            var draw = ImGui.GetWindowDrawList();
            var current = piece?.Item ?? (piece?.Model != null ? null : real?.Id);
            var shape = sorted && current is { } worn ? items()?.ById.GetValueOrDefault(worn)?.Shape : null; // l'objet porté peut être le double de celui de la liste
            for (var i = first * columns; i < last; i++)
            {
                var gear = list[i];
                ImGui.SetCursorPos(top + new Vector2(i % columns * step, i / columns * step));
                var at = ImGui.GetCursorScreenPos();
                var clicked = ImGui.InvisibleButton("##" + gear.Id, new Vector2(side));
                var hovered = ImGui.IsItemHovered();
                var right = ImGui.IsItemClicked(ImGuiMouseButton.Right);
                draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(hovered ? 0.28f : 0.12f)), 5 * scale);
                Picture(draw, gear.Icon, at, side);
                Crosses(draw, gear, at, side);

                // Étoile, dans le coin haut droit.
                var star = at + new Vector2(side - 13 * scale, 13 * scale);
                var onStar = hovered && Vector2.Distance(ImGui.GetIO().MousePos, star) < 14 * scale;
                var loved = config.Favorites.Contains(gear.Id);
                Star(draw, star, (onStar ? 13 : 11) * scale, loved ? new Vector4(1, 0.9f, 0.25f, 1) : new Vector4(0.8f, 0.8f, 0.82f, onStar ? 1 : 0.65f));
                if (clicked && onStar)
                {
                    if (!config.Favorites.Remove(gear.Id)) config.Favorites.Add(gear.Id);
                    if (favorites) found = null;
                    touched = true;
                }
                else if (clicked && gear.Id != piece?.Item)
                {
                    put(config.DraftOutfit, With(piece, 0, gear.Id));
                    Keep();
                }

                if (gear.Id == current || shape != null && gear.Shape == shape)
                {
                    var gold = ImGui.GetColorU32(Ui.Gold);
                    draw.AddRect(at, at + new Vector2(side), gold, 5 * scale, ImDrawFlags.None, 2 * scale);
                    var tick = at + new Vector2(side - 17 * scale, side - 11 * scale);
                    draw.AddLine(tick, tick + new Vector2(4, 5) * scale, gold, 2.5f * scale);
                    draw.AddLine(tick + new Vector2(4, 5) * scale, tick + new Vector2(12, -5) * scale, gold, 2.5f * scale);
                }

                if (!hovered) continue;
                if (onStar) ImGui.SetTooltip(loved ? "Retirer des favoris" : "Ajouter aux favoris");
                else GearTip(gear, era: sorted ? ItemBook.Eras[gear.Era] : string.Empty, same: twins.GetValueOrDefault(gear.Id), twin: TwinWords(gear), click: items() is { } sets ? SetWords(sets, Whole(sets, gear)) : string.Empty);
                if (!onStar && right && items() is { } known) { WearAll(known, Whole(known, gear)); continue; }
                if (!onStar) Try(id, gear.Id, 0, With(piece, 0, gear.Id), put);
            }

            ImGui.SetCursorPos(top);
            if (list.Count == 0) ImGui.TextDisabled(favorites ? "Aucun favori ici : clique sur l'étoile d'une image." : only != null && gearSlot > 4 ? "Les armures d'artefact n'ont pas de bijoux." : "Aucun résultat");
            else ImGui.Dummy(new Vector2(1, rows * step));

            // Images des rangées voisines demandées d'avance : elles sont prêtes en défilant.
            for (var i = Math.Max(0, (first - 3) * columns); i < Math.Min(list.Count, last + 3 * columns); i++)
                if ((i < first * columns || i >= last) && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(list[i].Icon), out var next)) next.GetWrapOrDefault();
            Ui.SmoothScroll(fresh);
        }

        ImGui.EndChild();
        Ui.EndCard();
    }

    private readonly Dictionary<uint, List<Gear>> twins = new(); // objets non montrés, de même apparence que celui de la liste

    // Une seule image par apparence, à la place de la première : le favori, sinon celui qui se teint le plus.
    private List<Gear> Unique(List<Gear> all)
    {
        var list = new List<Gear>();
        foreach (var same in all.GroupBy(g => g.Shape))
        {
            var kept = same.OrderByDescending(g => config.Favorites.Contains(g.Id)).ThenByDescending(g => g.Dyes).First();
            list.Add(kept);
            var others = same.Where(g => g != kept).ToList();
            if (others.Count > 0) twins[kept.Id] = others;
        }

        return list;
    }

    // Celui qui a une tenue complète, parmi ceux de même apparence.
    private Gear Whole(ItemBook book, Gear gear) =>
        twins.TryGetValue(gear.Id, out var others) && Sets(book, gear).Count == 0 && others.Find(o => Sets(book, o).Count > 0) is { } better ? better : gear;

    private string TwinWords(Gear gear)
    {
        if (!twins.TryGetValue(gear.Id, out var others)) return string.Empty;
        const int most = 3;
        return "Pareil : " + string.Join(", ", others.Take(most).Select(o => o.Name)) + (others.Count > most ? $" et {others.Count - most} de plus" : string.Empty);
    }

    // Les 10 points d'une étoile de rayon 1, calculés une seule fois.
    private static readonly Vector2[] Tips = Enumerable.Range(0, 10).Select(i => new Vector2(MathF.Sin(i * MathF.PI / 5), -MathF.Cos(i * MathF.PI / 5)) * (i % 2 == 0 ? 1 : 0.45f)).ToArray();

    private static void Star(ImDrawListPtr draw, Vector2 middle, float radius, Vector4 color)
    {
        void Shape(float r, uint c)
        {
            for (var i = 0; i < 10; i++)
                draw.AddTriangleFilled(middle, Point(i, r), Point(i + 1, r), c);
        }

        Vector2 Point(int i, float r) => middle + Tips[i % 10] * r;

        Shape(radius * 1.3f, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.55f * color.W)));
        Shape(radius, ImGui.GetColorU32(color));
    }

    // Le prochain petit menu s'ouvre sous le bouton qu'on vient de dessiner et s'étend vers la gauche : l'aperçu reste visible.
    // high : sa hauteur, pour qu'il ne sorte pas de l'écran.
    private static void PlaceMenu(float high)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetMainViewport();
        var low = screen.Pos.Y + screen.Size.Y - high - 24 * scale;
        ImGui.SetNextWindowPos(new Vector2(Ui.Right, MathF.Max(screen.Pos.Y, MathF.Min(ImGui.GetItemRectMax().Y + 4 * scale, low))), ImGuiCond.Always, new Vector2(1, 0));
    }

    private void DyeList(int index, ItemBook book, byte? value, Action<byte?> pick, Action<byte?> over)
    {
        var scale = ImGuiHelpers.GlobalScale;
        PlaceMenu(340 * scale + ImGui.GetFrameHeight() + ImGui.GetTextLineHeightWithSpacing() * 3);
        if (!ImGui.BeginPopup("teintures" + index)) return;
        Ui.Search("##teinture", ref dyeSearch, 300 * scale);
        if (ImGui.Selectable("Aucune", value == 0)) pick(0);
        ImGui.Separator();
        if (ImGui.BeginChild("liste", new Vector2(300, 340) * scale, false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            var draw = ImGui.GetWindowDrawList();
            var side = ImGui.GetTextLineHeight();
            foreach (var (id, name, colour) in book.Dyes.Where(d => Matches(d.Name, dyeSearch)))
            {
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##" + id, value == id)) { pick(id); ImGui.CloseCurrentPopup(); }
                if (ImGui.IsItemHovered()) over(id);
                draw.AddRectFilled(at, at + new Vector2(side * 1.6f, side), colour, 3 * scale);
                draw.AddText(at + new Vector2(side * 1.6f + 8 * scale, 0), ImGui.GetColorU32(Ui.Cream), name);
            }

            Ui.SmoothScroll();
        }

        ImGui.EndChild();
        ImGui.EndPopup();
    }

    // Tous les mots tapés, dans n'importe quel ordre, sans tenir compte des accents.
    private static bool Matches(string name, string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
        System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);

    // --- Skins enregistrés.

    private static readonly string[] Lists = { "Skins", "Personnages", "Tenues", "PNJ" }; // dans l'ordre de Part
    private int list; // liste ouverte
    private string already = string.Empty; // pourquoi le dernier « Enregistrer » n'a rien ajouté

    private Part? naming; // ce qu'on enregistre, une fois choisi : il reste à donner le nom
    private bool nameFocus;

    private void DrawSkins() => DrawSaved((Part)list);

    // Bouton de la barre du bas : enregistre depuis toutes les pages, sans perdre l'aperçu de vue.
    // right : bord droit de la barre, que la question ne dépasse pas.
    private void DrawKeep(float button, float right)
    {
        var wide = MathF.Round(470 * ImGuiHelpers.GlobalScale);
        if (BigButton("Enregistrer", button, true, tint: Green))
        {
            (naming, already) = (null, string.Empty);
            if (Locked) Propose(Part.Npc); // un PNJ : en entier, dans sa liste
            ImGui.OpenPopup("quoi");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24);
            ImGui.TextUnformatted("Enregistrer un skin crée aussi son personnage et sa tenue, sous le même nom, dans leurs listes. Les trois restent liés : en remplacer ou en renommer un change aussi les autres. Supprimer n'enlève que celui choisi.");
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }

        // La question se pose au moment d'enregistrer : quoi, puis sous quel nom. Au-dessus du bouton.
        var pad = 10 * ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var from = ImGui.GetItemRectMin();
        ImGui.SetNextWindowPos(new Vector2(right, from.Y - pad / 2), ImGuiCond.Always, Vector2.One);
        if (ImGui.BeginPopup("quoi"))
        {
            if (naming is { } part) AskName(part, wide - pad * 2);
            else
            {
                ImGui.TextUnformatted("Que veux-tu enregistrer ?");
                ImGui.Dummy(new Vector2(1, pad / 2));
                Kind(Part.Both, "Tout : dans Skins, dans Personnages et dans Tenues.");
                Kind(Part.Look, "Race, visage, coiffure, maquillage et voix, sans la tenue.");
                Kind(Part.Outfit, "Vêtements, armes et lunettes, sans le personnage.");
            }

            ImGui.EndPopup();
        }

        void Kind(Part part, string more)
        {
            var at = ImGui.GetCursorScreenPos();
            var box = new Vector2(MathF.Max(wide - pad * 2, ImGui.CalcTextSize(more).X + pad * 2), line * 2 + pad * 2);
            if (ImGui.Button("##" + part, box)) Propose(part);

            var draw = ImGui.GetWindowDrawList();
            draw.AddText(at + new Vector2(pad), ImGui.GetColorU32(ImGui.IsItemHovered() ? Ui.Gold : Ui.Cream), Word(part));
            draw.AddText(at + new Vector2(pad, pad + line), ImGui.GetColorU32(Ui.Muted), more);
        }
    }

    private void Propose(Part part)
    {
        (naming, nameFocus) = (part, true);
        // Un nom libre est proposé, déjà sélectionné : écrire le remplace.
        var n = 1;
        while (Taken(part, $"{Word(part)} {n}") != null) n++;
        skinName = $"{Word(part)} {n}";
        // Tenue importée et pas encore retouchée : le nom de son glamour.
        if (part == Part.Outfit && imported is { Name.Length: > 0 } from && from.Outfit.Same(config.DraftOutfit) && Taken(part, from.Name) == null) skinName = from.Name;
    }

    private static string Word(Part part) => part switch { Part.Look => "Personnage", Part.Outfit => "Tenue", Part.Npc => "PNJ", _ => "Skin" };

    // Un skin prend son nom dans les trois listes.
    private SavedSkin? Taken(Part part, string name) => config.Skins.Find(s => (part == Part.Both || s.Part == part) && s.Name.Trim().Equals(name, StringComparison.CurrentCultureIgnoreCase));

    private void AskName(Part part, float wide)
    {
        ImGui.TextUnformatted(part switch { Part.Look => "Nom du personnage", Part.Outfit => "Nom de la tenue", Part.Npc => "Nom du PNJ", _ => "Nom du skin" });
        ImGui.SetNextItemWidth(wide);
        if (nameFocus) { ImGui.SetKeyboardFocusHere(); nameFocus = false; }
        if (ImGui.InputTextWithHint("##nom", "Nom", ref skinName, 30, ImGuiInputTextFlags.AutoSelectAll)) already = string.Empty;
        var done = ImGui.IsItemDeactivated() && (ImGui.IsKeyPressed(ImGuiKey.Enter) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter));
        var name = skinName.Trim();
        var space = ImGui.GetStyle().ItemSpacing.X;
        var back = MathF.Round(wide * 0.3f);
        ImGui.BeginDisabled(name.Length == 0);
        done |= BigButton("Enregistrer", wide - back - space, true);
        ImGui.EndDisabled();
        ImGui.SameLine(0, space);
        if (BigButton("Retour", back, false))
        {
            (naming, already) = (null, string.Empty);
            if (part == Part.Npc) ImGui.CloseCurrentPopup(); // rien d'autre à choisir
            return;
        }

        if (done && name.Length > 0)
        {
            var made = Saved(name);
            if (part != Part.Both) made = made.Only(part);
            already = config.Skins.Find(made.Same) is { } twin ? $"Déjà enregistré sous le nom « {twin.Name} »."
                : Taken(part, name) is { } other ? $"« {other.Name} » existe déjà : choisis un autre nom, ou clique sur « Remplacer » dans la liste pour le modifier."
                : string.Empty;
            list = (int)part;
            if (already.Length == 0)
            {
                config.Add(made);
                touched = true;
                ImGui.CloseCurrentPopup();
            }
        }

        if (already.Length == 0) return;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wide);
        ImGui.PushStyleColor(ImGuiCol.Text, Warm);
        ImGui.TextWrapped(already);
        ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    private void DrawSaved(Part part)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Ui.Card("Enregistrés", "Ces listes sont aussi dans le panneau, à côté de la mini-carte. Mettre un personnage garde la tenue ; mettre une tenue garde le personnage.");
        Ui.Row("##listes");
        Ui.Segments(ref list, Lists, 0, "listes");
        Ui.EndRow();
        Ui.Note(part == Part.Npc ? "Clique sur un PNJ, ou choisis une de ses tenues : l'aperçu reste dessus." : Locked ? "L'aperçu montre le PNJ en entier. Survole une ligne pour la voir." : part switch
        {
            Part.Look => "L'aperçu montre le personnage avec ton mirage actuel. Survole une ligne pour la voir.",
            Part.Outfit => "L'aperçu montre la tenue sur ton vrai personnage. Survole une ligne pour la voir.",
            _ => "L'aperçu montre le personnage et sa tenue. Survole une ligne pour la voir.",
        });
        if (!config.Skins.Exists(s => s.Part == part)) Ui.Note(part switch { Part.Look => "Aucun personnage pour l'instant.", Part.Outfit => "Aucune tenue pour l'instant.", Part.Npc => "Aucun PNJ pour l'instant : cible-en un, copie-le depuis le panneau, puis enregistre-le.", _ => "Aucun skin pour l'instant." });
        (int From, int To)? move = null;
        var gone = -1;
        // Contour de couleur : celui que montre l'aperçu, survolé ou, sans survol, pareil aux réglages en cours.
        var current = part == Part.Both ? Saved(string.Empty) : Saved(string.Empty).Only(part);
        var seenNow = lastPointed ?? config.Skins.Find(current.Same);
        if (part == Part.Npc) DrawNpcs(seenNow, config.Skins.Find(current.Same));
        else for (var i = 0; i < config.Skins.Count; i++)
        {
            var skin = config.Skins[i];
            if (skin.Part != part) continue;
            ImGui.PushID(i);
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(MathF.Max(84 * scale, ImGui.GetFrameHeight() * 2 + 4 * scale));
            if (Thumb(skin) is { } face) ImGui.GetWindowDrawList().AddImageRounded(face, at, at + new Vector2(side), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6 * scale);
            ImGui.SetCursorScreenPos(at + new Vector2(side + 8 * scale, 0));
            ImGui.BeginGroup();
            ImGui.SetNextItemWidth(MathF.Max(80, Ui.Right - ImGui.GetCursorScreenPos().X));
            var name = skin.Name;
            if (ImGui.InputText("##renommer", ref name, 30)) { config.Rename(skin, name); touched = true; }
            if (ImGui.Button("Charger")) Load(skin, part);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(part switch { Part.Look => "Remet ce personnage dans les réglages, sans toucher à la tenue.", Part.Outfit => "Remet cette tenue dans les réglages, sans toucher au personnage.", _ => "Remet ce skin dans les réglages, pour le modifier." });
            ImGui.SameLine();
            var kept = Locked;
            ImGui.BeginDisabled(kept);
            if (ImGui.Button("Remplacer")) { config.Replace(skin, Saved(skin.Name)).ForEach(DropPhoto); touched = true; }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(kept ? "Un PNJ se garde tel quel : il ne remplace rien, et rien ne le remplace." : skin.Group.Length == 0 ? "Le remplace par les réglages en cours." : part switch { Part.Look => "Le remplace par les réglages en cours, dans son skin aussi.", Part.Outfit => "La remplace par les réglages en cours, dans son skin aussi.", _ => "Le remplace par les réglages en cours, avec son personnage et sa tenue." });
            ImGui.SameLine();
            var above = i == 0 ? -1 : config.Skins.FindLastIndex(i - 1, s => s.Part == part);
            ImGui.BeginDisabled(above < 0);
            if (ImGui.ArrowButton("##monter", ImGuiDir.Up)) move = (i, above);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button(sure == i ? "Sûr ?" : "Supprimer"))
            {
                if (sure == i) gone = i;
                else sure = i;
            }
            else if (sure == i && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsItemHovered()) sure = -1;

            ImGui.EndGroup();
            ImGui.SetCursorScreenPos(at);
            ImGui.Dummy(new Vector2(1, side + 6 * scale));
            if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(at, new Vector2(Ui.Right, at.Y + side))) pointed = skin;

            if (skin == seenNow) ImGui.GetWindowDrawList().AddRect(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);

            ImGui.PopID();
        }

        Ui.EndCard();
        if (move is { } m) { (config.Skins[m.From], config.Skins[m.To]) = (config.Skins[m.To], config.Skins[m.From]); touched = true; }
        if (gone >= 0) { DropPhoto(config.Skins[gone]); config.Skins.RemoveAt(gone); sure = -1; touched = true; }
    }

    private SavedSkin Saved(string name) => new() { Name = name, Look = draft!.ToArray(), Outfit = config.DraftOutfit.Copy(), Voice = config.DraftVoice };

    // Met un skin dans les réglages, ou seulement son modèle ou sa tenue.
    // exact : revient à l'identique, armes comprises. Sinon, sans arme prévue pour un job, il garde la sienne.
    public void Load(SavedSkin skin, Part part = Part.Both, bool exact = false)
    {
        if (!Look.Check(skin.Look)) return;
        // Un PNJ ne se mélange pas : l'autre moitié redevient la vraie.
        if (part == Part.Look && config.DraftOutfit.Npc) config.DraftOutfit = new Outfit { Weapons = ArmsNow() };
        if (part == Part.Outfit && Locked && disguise.OwnLook is { Valid: true } own) (draft, config.DraftVoice) = (own.Bytes, 0);
        if (part != Part.Outfit) (draft, config.DraftVoice) = (skin.Look.ToArray(), skin.Voice);
        if (part != Part.Look) config.DraftOutfit = exact ? skin.Outfit.Copy() : skin.Outfit.Over(ArmsNow());
        Keep();
    }

    // Armes de l'aperçu, complétées par celles portées en jeu : une par type d'arme.
    private Dictionary<uint, Piece> ArmsNow()
    {
        var arms = Outfit.ArmsOf(config.DraftOutfit).ToDictionary(p => p.Key, p => p.Value.Copy());
        foreach (var (kind, piece) in Outfit.ArmsOf(disguise.Wanted?.Outfit)) arms.TryAdd(kind, piece.Copy());
        return arms;
    }

    // Mis depuis le panneau : les réglages passent dessus. null : le vrai personnage.
    public void Follow(Skin? skin)
    {
        if ((skin?.Look ?? disguise.OwnLook) is not { Valid: true } look) return;
        draft = look.Bytes;
        config.DraftOutfit = skin?.Outfit.Copy() ?? new Outfit();
        config.DraftVoice = skin?.Voice ?? 0;
        Keep();
    }

    // Image du visage d'une apparence, dans les tables du jeu.
    public uint FaceIcon(byte[]? look)
    {
        if (!Look.Check(look)) return 0;
        var faces = book.Get(look![4], look[1]).Faces;
        return faces.FirstOrDefault(f => f.Value == look[ChoiceBook.Face], faces.FirstOrDefault()).Icon;
    }

}
