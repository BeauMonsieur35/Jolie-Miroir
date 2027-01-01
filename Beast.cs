using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Corps d'une créature : son numéro dans le jeu, ses dix pièces et sa taille.
public sealed record Beast(string Name, uint Model, ulong[] Gear, float Size);

// Créatures de la métamorphose : une seule par espèce, à peu près de taille humaine, lue dans la fiche d'un PNJ.
public static class Beasts
{
    // Id : la fiche. Size : 0, celle de la fiche.
    public static readonly (string Name, uint Id, float Size)[] All =
    {
        ("Kobold", 1006754, 1),
        ("Mog", 1003069, 0),
        ("Sylphe", 1003838, 0),
        ("Gobelin", 1006268, 0),
        ("Ixal", 1009199, 0),
        ("Sahuagin", 1005937, 0),
        ("Vanu Vanu", 1016087, 0),
        ("Gnathe", 1016802, 0),
        ("Kojin", 1019085, 0),
        ("Ananta", 1020585, 0),
        ("Namazu", 1025601, 0),
        ("Feo Ul", 1028110, 0),
        ("Nu Mou", 1029471, 0),
        ("Loporrite", 1036857, 0),
        ("Arkasodara", 1038608, 0),
        ("Omicron", 1043527, 0),
        ("Qiqirn", 1032659, 0),
        ("Lupin", 1023897, 1),
        ("Bangaa", 1023980, 0),
        ("Automate", 1016602, 0),
        ("Gulool Ja", 1047311, 0),
        ("Zoraal Ja", 1046906, 0),
        ("Wuk Lamat", 1045157, 0),
        ("Météion", 1038058, 0),
        ("Gaïa", 1029523, 0),
        ("Dulia-Chai", 1028119, 0),
        ("Matoya", 1011902, 0),
        ("Fran", 1025589, 0),
        ("Shantotto", 1058905, 0),
        ("Golbez", 1046467, 0),
        ("Zenos", 1018510, 0),
        ("Cait Sith", 1016206, 0),
        ("Alpha", 1021678, 0),
        ("Spriggan", 1006686, 0),
        ("Pampa", 1041844, 0),
        ("Prince oignon", 1009407, 0),
        ("Porxie", 1032211, 0),
        ("Felyne", 1054186, 0),
        ("Grenouille", 1038054, 0),
    };

    public static bool Known(string era, int until) => NpcPast.EraRank(era) <= until;

    public static Beast? Read(string name)
    {
        var (_, id, size) = Array.Find(All, b => b.Name == name);
        if (id == 0 || Plugin.DataManager.GetExcelSheet<ENpcBase>().GetRowOrDefault(id) is not { } npc || npc.ModelChara.RowId == 0) return null;
        return new Beast(name, npc.ModelChara.RowId, NpcPast.GearOf(npc), size > 0 ? size : JolieMiroir.Size.Sane(npc.Scale));
    }
}

// Une créature n'est pas un habit : le jeu doit dessiner un autre genre de corps. On lui donne donc son numéro, comme pour ses propres
// transformations, et seulement sur cet écran : ce numéro n'est jamais envoyé.
public sealed unsafe partial class Disguise
{
    private int beastSet; // numéro qu'on a mis ; 0 : aucun
    private int beastTries;
    private DateTime beastAt;

    private static bool InDuty => Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95];

    private static string? BeastBlocked()
    {
        var c = Plugin.Condition;
        if (InDuty) return "Pas de métamorphose en instance.";
        if (c[ConditionFlag.InCombat]) return "Pas de métamorphose en combat.";
        if (c[ConditionFlag.Mounted] || c[ConditionFlag.Mounting] || c[ConditionFlag.Mounting71] || c[ConditionFlag.RidingPillion] || c[ConditionFlag.InFlight]) return "Descends d'abord de ta monture.";
        return null;
    }

    private void PutBeast(BattleChara* player, Beast? beast)
    {
        if (player == null) return;
        ref var now = ref player->ModelContainer.ModelCharaId;
        if (beast == null)
        {
            if (beastSet != 0 && now == beastSet) now = 0;
            beastSet = 0;
        }
        else if (now == 0 || now == beastSet) now = beastSet = (int)beast.Model; // sinon, une transformation du jeu : elle passe avant
    }

    // Le jeu remet le vrai numéro à chaque zone et après ses propres transformations.
    private void KeepBeast()
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return;
        var now = player->ModelContainer.ModelCharaId;
        if (beastSet != 0 && now != beastSet) beastSet = 0;
        if (Wanted is not { Beast: { } beast } skin || hidden != 0 || now != 0) return;
        if (player->DrawObject == null) { PutBeast(player, beast); return; } // pas encore dessiné : il le sera directement en créature
        if ((DateTime.UtcNow - beastAt).TotalSeconds < 2 || Blocked(skin.Look, beast) != null) return;
        beastAt = DateTime.UtcNow;
        if (++beastTries > 3) { Plugin.Log.Warning("Le jeu refuse la créature : retour au skin d'avant"); GiveBack(); return; }
        Redraw(player);
    }

    // Le corps de la créature, avec ses pièces à la place des vraies, rendues juste après.
    private CharacterBase* CreateBeast(Beast beast, CustomizeData* customize, EquipmentModelId* equipment, byte unknown)
    {
        drawn = true;
        if (equipment == null) return create.Original(beast.Model, customize, equipment, unknown);
        var before = stackalloc ulong[Slots];
        for (var i = 0; i < Slots; i++) (before[i], equipment[i].Value) = (equipment[i].Value, beast.Gear[i]);
        try { return create.Original(beast.Model, customize, equipment, unknown); }
        finally { Undress(equipment, before); }
    }
}
