using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Sacs et ailes (expérimental). Le jeu fait l'accessoire, puis son numéro est effacé du personnage :
// pour le reste du jeu, rien n'est porté, donc pas de bouton pour le ranger. Le serveur n'est jamais prévenu.
public sealed unsafe partial class Disguise
{
    private ushort backSet; // celui qu'on a mis ; 0 : aucun
    private nint backOwner, backBody, backThing; // le personnage, son corps dessiné et l'accessoire, quand on l'a mis
    private (nint Body, ushort Number) backTried;
    private int backTries;
    private DateTime backAt;

    // Ce qui empêche un sac ou des ailes de se voir ; null si tout va bien.
    public string? BackTrouble => backSet == 0 && Control.GetLocalPlayer() is var player && player != null && player->OrnamentData.OrnamentId != 0
        ? "Tu portes déjà un vrai accessoire de mode : range-le pour voir celui-ci." : null;

    // wanted : null ou 0, rien de plus que le vrai personnage.
    private void KeepBack(ushort? wanted)
    {
        var number = wanted ?? 0;
        if (number == 0 && backSet == 0) return;
        var player = Control.GetLocalPlayer();
        if (player == null || backSet != 0 && (nint)player != backOwner) { backSet = 0; return; } // l'ancien personnage est parti avec le sien
        ref var data = ref player->OrnamentData;

        // Le jeu a repris la main : un vrai accessoire sorti, ou le nôtre déjà rangé.
        if (backSet != 0 && (data.OrnamentId != 0 || (nint)data.OrnamentObject != backThing)) backSet = 0;
        if (backSet != 0 && (backSet != number || (nint)player->DrawObject != backBody || !BackFits(player))) TakeBack(player);
        if (number == 0 || backSet != 0 || data.OrnamentId != 0 || data.OrnamentObject != null || !BackFits(player)) return;

        // Un essai toutes les deux secondes, trois au plus pour un même corps.
        var now = ((nint)player->DrawObject, number);
        if (backTried != now) (backTried, backTries, backAt) = (now, 0, default);
        if (backTries >= 3 || (DateTime.UtcNow - backAt).TotalSeconds < 2) return;
        backTries++;
        backAt = DateTime.UtcNow;
        data.SetupOrnament((short)number, 1); // 1 : comme à l'arrivée dans une zone
        if (data.OrnamentObject == null)
        {
            data.OrnamentId = 0;
            Plugin.Log.Information($"Accessoire de dos {number} refusé par le jeu (essai {backTries})");
            return;
        }

        (backSet, backOwner, backBody, backThing) = (number, (nint)player, (nint)player->DrawObject, (nint)data.OrnamentObject);
        data.OrnamentId = 0;
        Plugin.Log.Information($"Accessoire de dos {number} mis (essai {backTries})");
    }

    // Le jeu ne range que ce qu'il croit porté : le numéro est rendu juste avant.
    private void TakeBack(BattleChara* player)
    {
        player->OrnamentData.OrnamentId = backSet;
        player->OrnamentData.SetupOrnament(0, 1);
        backSet = 0;
        (backTried, backTries) = (default, 0);
    }

    private bool BackFits(BattleChara* player)
    {
        if (player->DrawObject == null || hidden != 0 || player->ModelContainer.ModelCharaId != 0) return false;
        var c = Plugin.Condition;
        return !c.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.LoggingOut, ConditionFlag.Mounted, ConditionFlag.Mounting, ConditionFlag.Mounting71, ConditionFlag.RidingPillion,
            ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.WatchingCutscene, ConditionFlag.WatchingCutscene78, ConditionFlag.CreatingCharacter) && !Plugin.ClientState.IsGPosing;
    }
}
