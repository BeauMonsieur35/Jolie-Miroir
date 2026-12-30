using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace JolieMiroir;

// Essai : en cinématique, la copie du personnage reçoit la race et la taille du skin, pour que le jeu la cadre comme telle.
// Cette copie n'existe que sur ce PC, le temps de la scène ; le vrai personnage n'est jamais touché.
public sealed unsafe partial class Disguise
{
    // Option des réglages, coupée par défaut.
    public bool FrameScenes { get; set; }

    // Copies changées, par numéro : leur adresse, et ce qu'on y a mis.
    private readonly Dictionary<int, (nint Thing, Look Put)> framed = new();

    private void KeepFraming()
    {
        var c = Plugin.Condition;
        var scene = c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78];
        if (!FrameScenes || !scene || Plugin.ClientState.IsGPosing || Wanted is not { Look.Valid: true } skin) { Unframe(); return; }
        var player = Control.GetLocalPlayer();
        var manager = GameObjectManager.Instance();
        if (player == null || manager == null) return;
        // Le skin a changé, ou la copie a disparu.
        foreach (var old in framed.Where(f => !f.Value.Put.Equals(skin.Look) || Framed(f.Key) == null).Select(f => f.Key).ToList()) Unframe(old);
        if (skin.Look.Equals(OwnLook)) return;
        for (var i = CopyStart; i < CopyEnd; i++)
        {
            var thing = manager->Objects.IndexSorted[i].Value;
            if (thing == null || !thing->IsCharacter() || (nint)thing == (nint)SheetBody()) continue;
            var parts = &((Character*)thing)->DrawData;
            if (!SameLook(parts, player)) continue;
            parts->CustomizeData = skin.Look.Data;
            thing->Sex = skin.Look.Sex;
            if (framed.TryAdd(i, ((nint)thing, skin.Look))) Plugin.Log.Information($"Cadrage : copie {i} donnée au clan {skin.Look.Tribe}, genre {skin.Look.Sex}, {(thing->DrawObject == null ? "avant" : "après")} son dessin");
        }
    }

    // La copie rangée sous ce numéro, si c'est toujours celle qu'on a changée.
    private Character* Framed(int index)
    {
        var manager = GameObjectManager.Instance();
        if (manager == null || !framed.TryGetValue(index, out var known)) return null;
        var thing = manager->Objects.IndexSorted[index].Value;
        if (thing == null || (nint)thing != known.Thing || !thing->IsCharacter()) return null;
        return new Look(((Character*)thing)->DrawData.CustomizeData).Equals(known.Put) ? (Character*)thing : null;
    }

    private void Unframe()
    {
        if (framed.Count == 0) return;
        foreach (var index in framed.Keys.ToList()) Unframe(index);
    }

    // Rend à la copie la vraie apparence, si elle est encore là.
    private void Unframe(int index)
    {
        var copy = Framed(index);
        framed.Remove(index);
        var player = Control.GetLocalPlayer();
        if (copy == null || player == null) return;
        copy->DrawData.CustomizeData = player->DrawData.CustomizeData;
        copy->Sex = player->Sex;
    }

    private bool IsFramed(DrawDataContainer* container)
    {
        foreach (var index in framed.Keys)
            if (Framed(index) is var copy && copy != null && &copy->DrawData == container) return true;
        return false;
    }

    private bool IsFramed(Human* human)
    {
        foreach (var index in framed.Keys)
            if (Framed(index) is var copy && copy != null && (nint)copy->DrawObject == (nint)human) return true;
        return false;
    }

    // Une copie changée attend d'être dessinée, et c'est bien elle : un PNJ de la scène ne doit pas prendre le skin.
    private bool AwaitsDraw(CustomizeData* customize)
    {
        foreach (var index in framed.Keys)
            if (Framed(index) is var copy && copy != null && copy->DrawObject == null && Alike(customize, &copy->DrawData.CustomizeData)) return true;
        return false;
    }

    // Juste avant de dessiner, le jeu remplace ce qu'un joueur ne peut pas avoir : visage, coiffure, ou une valeur mise à 0, 1 ou 50.
    private static bool Alike(CustomizeData* drawn, CustomizeData* look)
    {
        if (drawn->Race != look->Race || drawn->Sex != look->Sex || drawn->Tribe != look->Tribe) return false;
        for (var i = 0; i < sizeof(CustomizeData); i++)
            if (drawn->Data[i] != look->Data[i] && i is not (ChoiceBook.Face or ChoiceBook.Hair) && (drawn->Data[i] & 0x7F) is not (0 or 1 or 50)) return false;
        return true;
    }

    private static bool SameLook(DrawDataContainer* container, BattleChara* player) =>
        new Span<byte>(&container->CustomizeData, sizeof(CustomizeData)).SequenceEqual(player->DrawData.CustomizeData.Data);
}
