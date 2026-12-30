using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using B = JolieMiroir.ChoiceBook;

namespace JolieMiroir;

// Copie de l'apparence d'un joueur ou d'un PNJ. Ses données sont seulement lues, jamais modifiées.
public sealed partial class Window
{
    // Pourquoi ce personnage ne peut pas être copié ; null si c'est possible.
    public static unsafe string? Uncopiable(nint address)
    {
        var who = (Character*)address;
        if (who == null) return "Cible d'abord un joueur ou un PNJ.";
        if (address == (nint)Control.GetLocalPlayer()) return "C'est toi : cible quelqu'un d'autre.";
        // Monstres, mascottes et personnages transformés ont un modèle à eux.
        return who->ModelContainer.ModelCharaId != 0 || !new Look(who->DrawData.CustomizeData).Valid ? "Seules les races jouables peuvent être copiées." : null;
    }

    // Ce que montre ce personnage. worn : ce qu'on porte, gardé là où sa pièce est inconnue. note : ce qui n'a pas pu être copié.
    public unsafe SavedSkin? Copy(nint address, string name, Part part, Outfit? worn, out string note)
    {
        note = string.Empty;
        if (Uncopiable(address) != null || items() is not { } all) return null;
        var who = (Character*)address;

        var look = new Look(who->DrawData.CustomizeData).Bytes;
        var real = look.ToArray();
        book.Fix(look); // visages et coiffures réservés aux PNJ : le premier choix valable
        var swapped = new List<string>();
        if (real[2] != 1) swapped.Add("carrure");
        if (real[B.Face] != look[B.Face]) swapped.Add("visage");
        if (real[B.Hair] != look[B.Hair]) swapped.Add("coiffure");

        var outfit = new Outfit { Weapons = worn?.Copy().Weapons ?? new() };
        var unknown = CopyGear(all, ref who->DrawData, outfit);
        foreach (var slot in unknown)
            if (worn?.Gear.GetValueOrDefault(slot) is { } mine) outfit.Gear[slot] = mine.Copy();
        CopyArms(all, ref who->DrawData, outfit);

        var notes = new List<string>();
        if (part != Part.Outfit && swapped.Count > 0) notes.Add($"Remplacé, réservé aux PNJ : {string.Join(", ", swapped)}.");
        if (part != Part.Look && unknown.Count > 0) notes.Add($"Pas copié, objet inconnu : {string.Join(", ", unknown.Select(s => ItemBook.SlotNames[s].ToLower()))}.");
        note = string.Join("\n", notes);

        var voice = (byte)Math.Min((int)who->Vfx.VoiceId, 255);
        if (!book.Get(look[4], look[1]).Voices.Contains(voice)) voice = 0;
        return new SavedSkin { Name = name, Look = look, Outfit = outfit, Voice = voice };
    }

    // Vêtements, lunettes, chapeau et visière. Rend les emplacements dont l'objet est inconnu : rien n'y est mis.
    private static List<int> CopyGear(ItemBook all, ref DrawDataContainer from, Outfit to)
    {
        var unknown = new List<int>();
        for (var slot = 0; slot < ItemBook.Face; slot++)
        {
            var model = from.EquipmentModelIds[slot].Value;
            if ((model & 0xFFFFFF) == 0) to.Gear[slot] = new Piece { Item = 0 };
            else if (all.Worn(slot, model) is { } on) to.Gear[slot] = new Piece { Item = on.Id, Dye1 = (byte)(model >> 24), Dye2 = (byte)(model >> 32), Copied = 3 };
            else { to.Gear.Remove(slot); unknown.Add(slot); }
        }

        to.Gear[ItemBook.Face] = new Piece { Item = ItemBook.FaceId(from.GlassesIds[0]) };
        (to.HatHidden, to.VisorUp) = (from.IsHatHidden, from.IsVisorToggled);
        return unknown;
    }

    // Rangées par type d'arme : elles ne se montrent qu'avec un job qui sait les tenir.
    private static void CopyArms(ItemBook all, ref DrawDataContainer from, Outfit to)
    {
        var main = all.Weapon(from.WeaponData[0].ModelId.Value);
        for (var hand = 0; hand < 2; hand++)
        {
            var model = from.WeaponData[hand].ModelId.Value;
            if (all.Weapon(model) is not { } arm || hand == 1 && (arm.TwoHands || arm.Category == main?.Category)) continue;
            to.Weapons[arm.Category] = new Piece { Item = arm.Id, Dye1 = (byte)(model >> 48), Dye2 = (byte)(model >> 56), Copied = 3 };
        }
    }

    // Range une copie dans les listes, sous un nom libre. Rend ce qui est enregistré, ou ce qui l'était déjà.
    public SavedSkin Store(SavedSkin copy, Part part)
    {
        var made = part == Part.Both ? copy : copy.Only(part);
        if (config.Skins.Find(made.Same) is { } twin) return twin;
        var name = made.Name.Length > 26 ? made.Name[..26].Trim() : made.Name;
        made.Name = name;
        for (var n = 2; Taken(part, made.Name) != null; n++) made.Name = $"{name} {n}";
        config.Add(made);
        Plugin.PluginInterface.SavePluginConfig(config);
        return made;
    }
}
