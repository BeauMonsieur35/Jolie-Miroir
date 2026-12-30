using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace JolieFrimousse;

// Remplace l'apparence au moment où le jeu dessine le personnage (principe repris de Glamourer).
// Les vraies données du personnage ne sont jamais modifiées : seul le dessin change.
public sealed unsafe class Disguise : IDisposable
{
    private readonly Hook<CharacterBase.Delegates.Create> create;
    private readonly Hook<Human.Delegates.UpdateDrawData> update;
    private DateTime hiddenAt;
    private nint hidden; // personnage caché le temps d'être redessiné
    private bool drawn;
    private bool byPenumbra; // Penumbra s'occupe de cacher puis remontrer le personnage

    public Look? Wanted { get; private set; }
    public string Status { get; private set; } = "Vraie apparence.";

    public Disguise()
    {
        create = Plugin.GameInterop.HookFromAddress<CharacterBase.Delegates.Create>((nint)CharacterBase.MemberFunctionPointers.Create, OnCreate);
        update = Plugin.GameInterop.HookFromAddress<Human.Delegates.UpdateDrawData>((nint)Human.MemberFunctionPointers.UpdateDrawData, OnUpdate);
        create.Enable();
        update.Enable();
        Plugin.Framework.Update += Tick;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        // Sur le fil du jeu : personne n'est en train de passer par nos fonctions quand on les retire.
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            Show();
            update.Dispose();
            create.Dispose();
            // Nos fonctions sont retirées : un redessin rend la vraie apparence. Sans Penumbra, elle revient à la prochaine zone.
            if (Wanted != null && Control.GetLocalPlayer() != null) AskPenumbra();
        }).Wait(2000);
    }

    // Pourquoi on ne peut pas redessiner maintenant ; null si tout va bien.
    public string? Blocked()
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null) return "Personnage pas encore chargé.";
        if (hidden != 0) return "Changement en cours…";
        if (player->ModelContainer.ModelCharaId != 0) return "Impossible pendant une transformation.";
        var c = Plugin.Condition;
        if (c[ConditionFlag.InCombat]) return "Impossible en combat.";
        if (c[ConditionFlag.Mounted] || c[ConditionFlag.Mounting] || c[ConditionFlag.Mounting71] || c[ConditionFlag.RidingPillion] || c[ConditionFlag.InFlight]) return "Descends d'abord de ta monture.";
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return "Impossible pendant un chargement.";
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78]) return "Impossible pendant une cinématique.";
        if (c[ConditionFlag.CreatingCharacter]) return "Impossible chez l'esthéticien.";
        if (c[ConditionFlag.EditingPortrait] || Plugin.ClientState.IsGPosing) return "Ferme d'abord le mode pose ou le portrait.";
        if (c[ConditionFlag.Casting] || c[ConditionFlag.Occupied] || c[ConditionFlag.OccupiedInEvent]) return "Impossible pendant une action.";
        return null;
    }

    // À appeler sur le fil du jeu. null : retour au vrai personnage.
    public void Set(Look? look)
    {
        if (look is { Valid: false }) return;
        if (Blocked() is { } reason) { Status = reason; return; }
        Wanted = look;
        var player = Control.GetLocalPlayer();
        Plugin.Log.Information($"Changement demandé : {(look is { } l ? $"clan {l.Tribe}, genre {l.Sex}" : "vraie apparence")}");
        drawn = false;
        hidden = (nint)player;
        hiddenAt = DateTime.UtcNow;
        Status = "Changement en cours…";
        byPenumbra = AskPenumbra();
        if (byPenumbra) return;
        // Caché puis montré : le jeu détruit le dessin et le refait, en repassant par OnCreate.
        player->RenderFlags |= VisibilityFlags.Model;
    }

    private void Tick(IFramework framework)
    {
        if (hidden == 0) return;
        var since = DateTime.UtcNow - hiddenAt;
        var player = Control.GetLocalPlayer();
        if (player == null || (nint)player != hidden) { hidden = 0; return; } // changement de zone : le jeu redessine de lui-même
        if (!byPenumbra && (player->RenderFlags & VisibilityFlags.Model) != 0)
        {
            if (since.TotalMilliseconds >= 100) player->RenderFlags &= ~VisibilityFlags.Model;
            return;
        }

        if (player->DrawObject != null && drawn)
        {
            hidden = 0;
            Status = Wanted == null ? "Vraie apparence." : "Apparence changée.";
        }
        else if (since.TotalSeconds > 5)
        {
            hidden = 0;
            Wanted = null;
            Status = "Le jeu n'a pas redessiné le personnage : rien n'a changé.";
            Plugin.Log.Warning("Personnage non redessiné après 5 secondes");
        }
    }

    // Redessine le personnage du joueur (objet 0). false : Penumbra absent ou refus.
    private static bool AskPenumbra()
    {
        try
        {
            Plugin.PluginInterface.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(0, 0);
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log.Information($"Penumbra non utilisé : {e.GetType().Name}");
            return false;
        }
    }

    private void Show()
    {
        var player = Control.GetLocalPlayer();
        if (!byPenumbra && hidden != 0 && player != null && (nint)player == hidden) player->RenderFlags &= ~VisibilityFlags.Model;
        hidden = 0;
    }

    private CharacterBase* OnCreate(uint model, CustomizeData* customize, EquipmentModelId* equipment, byte unknown)
    {
        try
        {
            // Le vrai personnage se reconnaît à ses données : ses copies (cinématiques, mode pose, fiche) suivent donc aussi.
            if (model == 0 && customize != null && IsMine(customize))
            {
                drawn = true;
                if (Wanted is { } look && !Plugin.Condition[ConditionFlag.CreatingCharacter])
                {
                    // Copie : le jeu garde ses propres données intactes.
                    var changed = look.On(*customize);
                    return create.Original(model, &changed, equipment, unknown);
                }
            }
        }
        catch (Exception e) { Plugin.Log.Error(e, "Remplacement de l'apparence"); }
        return create.Original(model, customize, equipment, unknown);
    }

    // Changement de tenue : le jeu redonne la vraie race au dessin ; sans remplacement, il le referait à chaque fois.
    private bool OnUpdate(Human* human, Human.DrawData* data, bool skipEquipment)
    {
        try
        {
            if (Wanted is { } look && human != null && data != null && human->Customize.Tribe == look.Tribe && human->Customize.Sex == look.Sex && IsMine((CustomizeData*)data))
            {
                var real = *(CustomizeData*)data;
                *(CustomizeData*)data = look.On(real);
                try { return update.Original(human, data, skipEquipment); }
                finally { *(CustomizeData*)data = real; }
            }
        }
        catch (Exception e) { Plugin.Log.Error(e, "Mise à jour de l'apparence"); }
        return update.Original(human, data, skipEquipment);
    }

    private static bool IsMine(CustomizeData* customize)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return false;
        ref var mine = ref player->DrawData.CustomizeData;
        return new Span<byte>(customize, sizeof(CustomizeData)).SequenceEqual(mine.Data);
    }
}
