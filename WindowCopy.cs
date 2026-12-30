using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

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

    // Un PNJ se copie toujours en entier, et va dans sa propre liste.
    public static unsafe bool IsNpc(nint address) => address != 0 && ((Character*)address)->GetObjectKind() != ObjectKind.Pc;

    // Tout ce que montre ce personnage, à l'identique. worn : ce qu'on porte, dont les armes des autres jobs sont gardées.
    public unsafe SavedSkin? Copy(nint address, string name, Outfit? worn)
    {
        if (Uncopiable(address) != null || items() is not { } all) return null;
        var who = (Character*)address;
        var npc = IsNpc(address);
        var look = new Look(who->DrawData.CustomizeData).Bytes; // sans correction : les PNJ ont des visages et des coiffures à eux
        var outfit = new Outfit { Npc = npc, Weapons = worn?.Copy().Weapons ?? new(), Size = npc ? Size.Of(who) : 1 };
        CopyGear(all, ref who->DrawData, outfit, npc);
        CopyArms(all, ref who->DrawData, outfit, npc);
        var voice = who->Vfx.VoiceId;
        var heard = voice is >= 1 and <= 168 ? (byte)voice : (byte)0;
        return new SavedSkin { Name = name, Part = npc ? Part.Npc : Part.Both, Look = look, Outfit = outfit, Voice = npc ? NpcVoice(look, heard) : heard };
    }

    // La voix du PNJ si elle va avec sa race et son genre ; sinon la première proposée pour eux à la création de personnage.
    private byte NpcVoice(byte[] look, byte own)
    {
        var voices = book.Get(look[4], look[1]).Voices;
        return voices.Contains(own) ? own : voices.FirstOrDefault();
    }

    // PNJ copiés avant que leur voix soit choisie.
    private void GiveVoices()
    {
        foreach (var npc in config.Skins.Concat(config.Worn.Values).Where(s => s.Outfit.Npc && s.Voice == 0 && Look.Check(s.Look))) npc.Voice = NpcVoice(npc.Look, 0);
    }

    // Vêtements, lunettes, chapeau et visière. exact : le modèle tel quel, même quand un objet de joueur lui ressemble (il pourrait cacher d'autres pièces).
    private static void CopyGear(ItemBook all, ref DrawDataContainer from, Outfit to, bool exact)
    {
        var models = new ulong[ItemBook.Face];
        for (var slot = 0; slot < models.Length; slot++) models[slot] = from.EquipmentModelIds[slot].Value;
        PutGear(all, models, to, exact);
        to.Gear[ItemBook.Face] = new Piece { Item = ItemBook.FaceId(from.GlassesIds[0]) };
        (to.HatHidden, to.VisorUp) = (from.IsHatHidden, from.IsVisorToggled);
    }

    private static void PutGear(ItemBook all, ulong[] models, Outfit to, bool exact)
    {
        for (var slot = 0; slot < ItemBook.Face; slot++)
        {
            var model = models[slot];
            var known = all.Worn(slot, model);
            if ((model & 0xFFFFFF) == 0) to.Gear[slot] = new Piece { Item = 0 };
            else if (known == null && slot == ItemBook.Hands && (model & 0xFFFF) is >= 8800 and < 8900) to.Gear.Remove(slot); // armes de moine portées en gants
            else to.Gear[slot] = new Piece { Item = known?.Id, Model = exact || known == null ? model & 0xFFFFFF : null, Dye1 = (byte)(model >> 24), Dye2 = (byte)(model >> 32), Copied = 3 };
        }
    }

    // Rangées par type d'arme : elles ne se montrent qu'avec un job qui sait les tenir.
    private static void CopyArms(ItemBook all, ref DrawDataContainer from, Outfit to, bool exact) => PutArms(all, [from.WeaponData[0].ModelId.Value, from.WeaponData[1].ModelId.Value], to, exact);

    private static void PutArms(ItemBook all, ulong[] hands, Outfit to, bool exact)
    {
        const ulong mask = 0xFFFFFFFFFFFF;
        var main = all.Weapon(hands[0]);
        var mainKind = main?.Category ?? all.KindOf(hands[0]);
        for (var hand = 0; hand < 2; hand++)
        {
            var model = hands[hand];
            var arm = all.Weapon(model);
            if ((model & mask) == 0 || (arm?.Category ?? all.KindOf(model)) is not { } kind) continue;
            if (hand == 1 && (kind == mainKind || arm is { TwoHands: true })) continue; // seconde moitié d'une arme à deux mains
            var piece = new Piece { Item = arm?.Id, Dye1 = (byte)(model >> 48), Dye2 = (byte)(model >> 56), Copied = 3 };
            // Les armes de moine passent toujours par l'objet : leurs gants en dépendent.
            if (arm == null || exact && !arm.IsGloves) (piece.Model, piece.Off) = (model & mask, hand == 0 ? hands[1] & mask : null);
            to.Weapons[kind] = piece;
        }
    }

    // Range un PNJ avec toutes les tenues qu'il a portées, une par ligne, avec leur extension. Celles déjà rangées ne se répètent pas.
    private SavedSkin StoreNpc(SavedSkin copy)
    {
        var forms = new List<NpcForm>();
        try { forms = NpcPast.Of(Plugin.DataManager, copy.Name, copy.Look); }
        catch (Exception e) { Plugin.Log.Error(e, "Anciennes tenues du PNJ non lues"); }

        var (mine, called) = (Key(copy), copy.Name);
        var known = config.Skins.Where(s => s.Part == Part.Npc).GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        if (!known.TryGetValue(mine, out var kept))
        {
            if (forms.Count > 0) copy.Name = Named(copy.Name, EraOf(copy, forms));
            kept = Put(copy);
        }
        else kept.Outfit.Size = copy.Outfit.Size;

        if (items() is { } all)
            foreach (var form in forms)
            {
                var key = NpcPast.Key(form.Look, form.Gear);
                if (key == mine || known.ContainsKey(key)) continue;
                var outfit = new Outfit { Npc = true, HatHidden = false, VisorUp = form.VisorUp, Size = form.Size };
                PutGear(all, form.Gear, outfit, true);
                outfit.Gear[ItemBook.Face] = new Piece { Item = 0 };
                PutArms(all, [form.Main, form.Off], outfit, true);
                Put(new SavedSkin { Name = Named(called, form.Era), Part = Part.Npc, Look = form.Look, Outfit = outfit, Voice = NpcVoice(form.Look, copy.Voice) });
            }

        Plugin.PluginInterface.SavePluginConfig(config);
        return kept;

        SavedSkin Put(SavedSkin made)
        {
            var name = made.Name.Length > 26 ? made.Name[..26].Trim() : made.Name;
            made.Name = name;
            for (var n = 2; Taken(Part.Npc, made.Name) != null; n++) made.Name = $"{name} {n}";
            config.Add(made);
            return made;
        }
    }

    private static string Named(string name, string era) => $"{(name.Length > 18 ? name[..18].Trim() : name)} ({era})";
    private static string Key(SavedSkin skin) => NpcPast.Key(skin.Look, Enumerable.Range(0, 5).Select(slot => skin.Outfit.Gear.GetValueOrDefault(slot)?.Model ?? 0).ToArray());
    private static string EraOf(SavedSkin skin, List<NpcForm> forms) => forms.Find(f => NpcPast.Key(f.Look, f.Gear) == Key(skin))?.Era ?? "Autre";

    // PNJ copiés sans extension dans leur nom : ils la reçoivent, une seule fois, pour rejoindre leurs autres tenues.
    private void GiveEras()
    {
        if (config.NpcEras) return;
        try
        {
            foreach (var npc in config.Skins.Where(s => s.Part == Part.Npc && Look.Check(s.Look) && s.Who() == s.Name).ToList())
            {
                if (NpcPast.Of(Plugin.DataManager, npc.Name, npc.Look) is not { Count: > 0 } forms) continue;
                var name = Named(npc.Name, EraOf(npc, forms));
                npc.Name = name;
                for (var n = 2; config.Skins.Exists(s => s != npc && s.Part == Part.Npc && s.Name == npc.Name); n++) npc.Name = $"{name} {n}";
            }

            config.NpcEras = true;
            Plugin.PluginInterface.SavePluginConfig(config);
        }
        catch (Exception e) { Plugin.Log.Error(e, "Extensions des PNJ non retrouvées"); }
    }

    // PNJ copiés avant que leur taille soit retenue : elle vient des fiches du jeu, une seule fois.
    private void GiveSizes()
    {
        if (config.NpcSizes) return;
        try
        {
            var npcs = config.Skins.Concat(config.Worn.Values).Where(s => s.Outfit.Npc && Look.Check(s.Look)).ToList();
            if (config.DraftOutfit.Npc && Look.Check(config.Draft)) npcs.Add(new SavedSkin { Look = config.Draft!, Outfit = config.DraftOutfit });
            if (npcs.Count > 0)
            {
                var sizes = NpcPast.Sizes(Plugin.DataManager, npcs.Select(n => (n.Look, Key(n))).ToList());
                for (var i = 0; i < npcs.Count; i++) npcs[i].Outfit.Size = sizes[i];
            }

            config.NpcSizes = true;
            Plugin.PluginInterface.SavePluginConfig(config);
        }
        catch (Exception e) { Plugin.Log.Error(e, "Tailles des PNJ non retrouvées"); }
    }

    // Range une copie dans les listes, sous un nom libre. Rend ce qui est enregistré, ou ce qui l'était déjà.
    public SavedSkin Store(SavedSkin copy, Part part)
    {
        if (part == Part.Npc) return StoreNpc(copy);
        var made = part == copy.Part ? copy : copy.Only(part);
        if (config.Skins.Find(made.Same) is { } twin) return twin;
        var name = made.Name.Length > 26 ? made.Name[..26].Trim() : made.Name;
        made.Name = name;
        for (var n = 2; Taken(part, made.Name) != null; n++) made.Name = $"{name} {n}";
        config.Add(made);
        Plugin.PluginInterface.SavePluginConfig(config);
        return made;
    }
}
