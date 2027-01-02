using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Slot = FFXIVClientStructs.FFXIV.Client.Game.Character.DrawDataContainer.WeaponSlot;

namespace JolieMiroir;

// Remplace l'apparence au moment où le jeu dessine le personnage (principe repris de Glamourer).
// Les vraies données du personnage ne sont jamais modifiées : seul le dessin change.
public sealed unsafe partial class Disguise : IDisposable
{
    private readonly Hook<CharacterBase.Delegates.Create> create;
    private readonly Hook<Human.Delegates.UpdateDrawData> update;
    private readonly Hook<DrawDataContainer.Delegates.LoadWeapon> arm;
    private Hook<CharacterBase.Delegates.SetEquipmentSlotModel>? dress; // posé au premier changement : son adresse se lit sur un personnage dessiné
    private readonly Func<ItemBook?> items;
    private DateTime hiddenAt;
    private nint hidden; // personnage caché le temps d'être redessiné
    private bool drawn;
    private Change kind;
    private DateTime? changedAt, readyAt; // nouvelle apparence en place, puis entièrement chargée
    private bool onSpot; // changé sans refaire le personnage
    private bool glovesLater;
    private bool armsChanged; // une arme affichée n'est pas la vraie
    private bool byPenumbra; // Penumbra s'occupe de cacher puis remontrer le personnage

    public Skin? Wanted { get; private set; }
    public Preview? Mannequin { get; set; } // l'aperçu : son visage de PNJ lui est rendu au moment du dessin
    public Action<Change>? Changed { get; set; } // la nouvelle apparence est dessinée et chargée
    // Le changement commence. Si un effet doit d'abord cacher le personnage : rend true, et prévient quand c'est le moment.
    public Func<Change, Action, bool>? Changing { get; set; }
    private bool waiting, covered; // l'effet est parti, l'ancienne apparence est encore là ; elle est maintenant cachée
    private Skin? before; // cette ancienne apparence
    private DateTime waitingAt;
    private Skin? Seen => waiting ? before : Wanted; // ce qui doit se voir en ce moment
    public Action<Skin?, Origin>? Chosen { get; set; } // changement accepté, sauf ceux faits tout seuls
    private bool silent; // remis à la connexion : ni effet ni annonce
    public string Status { get; private set; } = "Vraie apparence.";

    private readonly Config config;

    public Disguise(Func<ItemBook?> items, Config config)
    {
        (this.items, this.config) = (items, config);
        create = Plugin.GameInterop.HookFromAddress<CharacterBase.Delegates.Create>((nint)CharacterBase.MemberFunctionPointers.Create, OnCreate);
        update = Plugin.GameInterop.HookFromAddress<Human.Delegates.UpdateDrawData>((nint)Human.MemberFunctionPointers.UpdateDrawData, OnUpdate);
        arm = Plugin.GameInterop.HookFromAddress<DrawDataContainer.Delegates.LoadWeapon>((nint)DrawDataContainer.MemberFunctionPointers.LoadWeapon, OnWeapon);
        create.Enable();
        arm.Enable();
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
            KeepVoice(0);
            KeepVisor(null);
            KeepArmHidden(null);
            KeepFace(null);
            KeepBack(null);
            KeepSize(1);
            Unframe();
            dress?.Dispose();
            arm.Dispose();
            update.Dispose();
            create.Dispose();
            // Nos fonctions sont retirées : un redessin rend la vraie apparence. Sans Penumbra, elle revient à la prochaine zone.
            if (armsChanged) Rearm();
            if (Wanted != null || waiting) { (sheetOld, waiting) = (true, false); Wanted = null; KeepSheet(); if (Control.GetLocalPlayer() != null) AskPenumbra(); }
        }).Wait(2000);
    }

    // Pourquoi on ne peut pas mettre cette apparence maintenant (null : la vraie) ; null si tout va bien.
    public string? Blocked(Look? look) => waiting ? "Changement en cours…" : Hindered(look);

    private string? Hindered(Look? look)
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null) return "Personnage pas encore chargé.";
        if (hidden != 0) return "Changement en cours…";
        if (player->ModelContainer.ModelCharaId != 0) return "Impossible pendant une transformation.";
        var c = Plugin.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return "Impossible pendant un chargement.";
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78]) return "Impossible pendant une cinématique.";
        if (c[ConditionFlag.CreatingCharacter]) return "Impossible chez l'esthéticien.";
        if (c[ConditionFlag.EditingPortrait] || Plugin.ClientState.IsGPosing) return "Ferme d'abord le mode pose ou le portrait.";

        // Comme Glamourer : pas de redessin si la race, le genre et le visage restent ; sinon Penumbra s'en charge, même en combat ou sur une monture.
        if (!NeedsRedraw(player, look) || HasPenumbra()) return null;
        if (c[ConditionFlag.InCombat]) return "Changer de race ou de visage en combat demande Penumbra.";
        if (c[ConditionFlag.Mounted] || c[ConditionFlag.Mounting] || c[ConditionFlag.Mounting71] || c[ConditionFlag.RidingPillion] || c[ConditionFlag.InFlight]) return "Changer de race ou de visage sur une monture demande Penumbra.";
        if (c[ConditionFlag.Casting] || c[ConditionFlag.Occupied] || c[ConditionFlag.OccupiedInEvent]) return "Impossible pendant une action.";
        return null;
    }

    private bool penumbra;
    private DateTime penumbraAt;

    // Relu une fois par seconde : la question est posée à chaque image.
    private bool HasPenumbra()
    {
        if (DateTime.UtcNow < penumbraAt) return penumbra;
        penumbraAt = DateTime.UtcNow.AddSeconds(1);
        return penumbra = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Penumbra" && p.IsLoaded);
    }

    // Race, genre, clan, corps ou visage différents de ce qui est dessiné : le jeu doit refaire le personnage.
    private static bool NeedsRedraw(BattleChara* player, Look? look)
    {
        var body = (CharacterBase*)player->DrawObject;
        if (body->GetModelType() != CharacterBase.ModelType.Human) return true;
        var next = look?.Data ?? player->DrawData.CustomizeData;
        ref var now = ref ((Human*)body)->Customize;
        return next.Race != now.Race || next.Sex != now.Sex || next.BodyType != now.BodyType || next.Tribe != now.Tribe || next.Face != now.Face;
    }

    // Une seule chose différente : c'est elle ; plusieurs, ou aucune : tout le skin.
    private Change Between(Skin? before, Skin? after)
    {
        var (a, b) = (before?.Outfit ?? new Outfit(), after?.Outfit ?? new Outfit());
        var look = (before?.Voice ?? 0) != (after?.Voice ?? 0) || !Equals(before?.Look ?? OwnLook, after?.Look ?? OwnLook);
        var gear = !a.Same(b, false);
        var arms = !a.Same(b) && !gear;
        return (look, gear, arms) switch { (true, false, false) => Change.Look, (false, true, _) => Change.Outfit, (false, false, true) => Change.Arm, _ => Change.Skin };
    }

    // À appeler sur le fil du jeu. null : retour au vrai personnage.
    // change : ce qu'on a demandé de changer, pour l'effet ; null : ce qui est différent de ce qui est porté.
    // auto : décidé par le plugin, à ne pas retenir. quiet : remis à la connexion, sans effet non plus.
    // brief : pour un temps ; l'arme n'est alors pas retenue comme choisie.
    public void Set(Skin? skin, Change? change = null, bool auto = false, bool quiet = false, Origin from = Origin.Skin, bool brief = false)
    {
        var same = false; // rien ne se verrait : pas d'effet
        if (Locks != null && !Free(change, from)) same = Auto.Same(skin = Held(skin), Wanted);
        var look = skin?.Look;
        if (look is { Valid: false }) return;
        if (Blocked(look) is { } reason) { Status = reason; return; }
        if (!brief || change != Change.Arm) KeepArms(skin, change, from);
        // Changer seulement d'arme garde la copie en cours et son délai ; tout le reste y met fin.
        if (change == Change.Arm && Loan is { } loan && loan.Kind != Change.Arm) { auto = true; Chosen?.Invoke(loan.Back, fromBack); }
        else Loan = null;
        if (change != Change.Arm) From = from; // une autre arme : toujours la même copie, ou la même surprise
        before = Wanted;
        (kind, Wanted) = (change ?? Between(Wanted, skin), skin);
        silent = quiet || same;
        if (!auto && !quiet) Chosen?.Invoke(skin, From);
        covered = false;
        waitingAt = DateTime.UtcNow;
        waiting = !silent && Changing?.Invoke(kind, () => covered = true) == true;
        if (waiting) Status = "Changement en cours…";
        else Apply();
    }

    // Montre la nouvelle apparence.
    private void Apply()
    {
        before = null;
        sheetOld = true;
        var look = Wanted?.Look;
        var player = Control.GetLocalPlayer();
        var redraw = NeedsRedraw(player, look);
        var body = (CharacterBase*)player->DrawObject;
        FindDress(body);

        Plugin.Log.Information($"Changement demandé : {(look is { } l ? $"clan {l.Tribe}, genre {l.Sex}" : "vraie apparence")}, {(redraw ? "redessin" : "sur place")}");
        if (!redraw && dress != null)
        {
            Refresh(player);
            Status = Wanted == null ? "Vraie apparence." : "Apparence changée.";
            (changedAt, readyAt, onSpot) = (DateTime.UtcNow, null, true);
            return;
        }

        drawn = false;
        changedAt = null;
        hidden = (nint)player;
        hiddenAt = DateTime.UtcNow;
        Status = "Changement en cours…";
        byPenumbra = AskPenumbra();
        if (byPenumbra) return;
        // Caché puis montré : le jeu détruit le dessin et le refait, en repassant par OnCreate.
        player->RenderFlags |= VisibilityFlags.Model;
    }

    private void FindDress(CharacterBase* body)
    {
        if (dress != null || body->GetModelType() != CharacterBase.ModelType.Human) return;
        dress = Plugin.GameInterop.HookFromAddress<CharacterBase.Delegates.SetEquipmentSlotModel>((nint)body->VirtualTable->SetEquipmentSlotModel, OnDress);
        dress.Enable();
    }

    // Chapeau, visière ou arme masqués : la même apparence, sans effet, sans redessin, et le délai en cours continue.
    public void Adjust(Skin? skin)
    {
        if (Blocked(skin?.Look) != null) return;
        Wanted = skin;
        sheetOld = true;
        FollowHidden(skin);
        if (Loan == null) Chosen?.Invoke(skin, From);
        var player = Control.GetLocalPlayer();
        var body = (CharacterBase*)player->DrawObject;
        FindDress(body);
        if (dress != null && body->GetModelType() == CharacterBase.ModelType.Human) Redress(player, 0); // la visière et l'arme suivent d'elles-mêmes
    }

    // Connexion, avant le premier dessin : OnCreate s'en sert directement.
    public void Recall(Skin skin, Origin from) => (Wanted, sheetOld, From, waiting) = (skin, true, from, false);

    // Déconnexion : plus rien à remettre, le jeu a jeté le personnage.
    public void Forget()
    {
        (Wanted, hidden, changedAt, readyAt) = (null, 0, null, null);
        (waiting, before) = (false, null);
        (Loan, From) = (null, Origin.Skin);
        sized = 1;
        framed.Clear();
        (armsChanged, glovesLater, visorSet, faceSet, armSet, voiceSet) = (false, false, false, false, false, 0);
        Status = "Vraie apparence.";
    }

    // Applique tout sur le personnage déjà dessiné : traits et couleurs, puis chaque pièce, puis les armes.
    private void Refresh(BattleChara* player)
    {
        var human = (Human*)player->DrawObject;
        var data = new Human.DrawData();
        *(CustomizeData*)&data = Wanted?.Look.Data ?? player->DrawData.CustomizeData;
        human->HairId = 0; // sinon le jeu croit la coiffure déjà en place
        if (!update.Original(human, &data, true)) Plugin.Log.Information("Le jeu n'a pas tout mis à jour sur place");
        for (var i = 0; i < Slots; i++) Redress(player, i);
        Rearm();
        glovesLater = false;
    }

    // Remet une pièce à partir de la vraie.
    private void Redress(BattleChara* player, int slot)
    {
        var model = player->DrawData.EquipmentModelIds[slot];
        if (slot == 0 && player->DrawData.IsHatHidden) model.Value = 0;
        if (Seen is { } skin && items() is { } book) model.Value = Shown(book, slot, model.Value, skin);
        dress!.Original((CharacterBase*)player->DrawObject, (uint)slot, &model);
    }

    // Pièce à montrer. En cas d'erreur, la vraie : rien ne doit remonter jusque dans le jeu.
    private static ulong Shown(ItemBook book, int slot, ulong real, Skin skin)
    {
        try
        {
            var player = Control.GetLocalPlayer();
            var main = player == null ? 0 : player->DrawData.Weapon(Slot.MainHand).ModelId.Value;
            if (slot == ItemBook.Hands && (real & 0xFFFF) is >= 8800 and < 8900 && book.HidesGloves(main, skin.Outfit)) real = OwnGloves(book);
            if (slot == 0 && skin.Outfit.HatHidden is { } bare)
            {
                if (bare) return 0;
                if (real == 0 && player != null && player->DrawData.IsHatHidden) real = player->DrawData.EquipmentModelIds[0].Value; // masqué en jeu, montré par le skin
            }

            return book.Dress(slot, real, main, skin.Outfit, skin.Look.Race, skin.Look.Sex);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Pièce non remplacée");
            return real;
        }
    }

    // Gants portés sous une arme de moine : le jeu ne les donne que dans l'équipement.
    private static ulong OwnGloves(ItemBook book)
    {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance();
        var worn = manager == null ? null : manager->GetInventoryContainer(FFXIVClientStructs.FFXIV.Client.Game.InventoryType.EquippedItems);
        var item = worn == null ? null : worn->GetInventorySlot(4);
        if (item == null || item->ItemId == 0) return 0;
        var gear = book.ById.GetValueOrDefault(item->GlamourId != 0 ? item->GlamourId : item->ItemId);
        return gear == null ? 0 : gear.Main & 0xFFFFFF | (ulong)item->Stains[0] << 24 | (ulong)item->Stains[1] << 32;
    }

    // Le jeu relit le numéro de voix de son personnage à chaque son : il suffit de le changer, et de le remettre.
    private ushort trueVoice, voiceSet; // vraie voix, et celle qu'on a mise (0 : aucune)

    private void KeepVoice(byte wanted)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return;
        ref var voice = ref player->Vfx.VoiceId;
        if (voiceSet != 0 && voice != voiceSet) voiceSet = 0; // le jeu a remis la vraie (changement de zone)
        if (wanted == 0)
        {
            if (voiceSet != 0) voice = trueVoice;
            voiceSet = 0;
        }
        else if (voice != wanted)
        {
            if (voiceSet == 0) trueVoice = voice;
            voice = voiceSet = wanted;
        }
    }

    // Les versions 0.1.9 et 0.1.10 montraient ombrelles et ailes ; une seule fois, on range celle qui serait restée, avec son bouton à l'écran.
    public static void PutAway()
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->OrnamentData.OrnamentId == 0) return;
        Plugin.Log.Information($"Accessoire de mode {player->OrnamentData.OrnamentId} rangé");
        player->OrnamentData.SetupOrnament(0, 1);
    }

    // Accessoire de visage : seul le dessin change, le vrai numéro reste dans les données du personnage.
    public ushort OwnFace => Control.GetLocalPlayer() is var player && player != null ? player->DrawData.GlassesIds[0] : (ushort)0;
    private bool faceSet; // celui du skin est affiché
    private readonly FaceTry ownFace = new();

    private sealed class FaceTry
    {
        public (nint Body, ulong Model) Last;
        public int Count;
        public DateTime At;
    }

    // Modèle d'un numéro ; null : rien de demandé, ou numéro inconnu.
    private ulong? FaceModel(ushort? number) => number switch
    {
        null => null,
        0 => 0,
        _ => items()?.ById.GetValueOrDefault(ItemBook.FaceId(number.Value))?.Main,
    };

    private void KeepFace(ushort? wanted)
    {
        if (wanted == null && !faceSet || hidden != 0) return;
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null || ((CharacterBase*)player->DrawObject)->GetModelType() != CharacterBase.ModelType.Human) return;
        if (FaceModel(wanted ?? OwnFace) is not { } value) return;
        var human = (Human*)player->DrawObject;
        faceSet = wanted != null;
        PutFace(human, value, ownFace);
    }

    private static void PutFace(Human* human, ulong value, FaceTry tries)
    {
        if ((human->GlassesModels[0].Value & 0xFFFFFF) == value) { tries.Count = 0; return; }

        // Le jeu en cache parfois sous un casque : cinq essais au plus, sans insister à chaque image.
        var now = ((nint)human, value);
        if (tries.Last != now) (tries.Last, tries.Count, tries.At) = (now, 0, default);
        if (tries.Count >= 5 || (DateTime.UtcNow - tries.At).TotalMilliseconds < 400) return;
        tries.Count++;
        tries.At = DateTime.UtcNow;
        var model = new EquipmentModelId { Value = value };
        human->SetGlassesSlotModel(0, &model);
    }

    private bool visorSet; // la visière affichée est celle du skin

    // Visière : seul le dessin change. null : celle du vrai personnage, à remettre une fois.
    private void KeepVisor(bool? wanted)
    {
        if (wanted == null && !visorSet || hidden != 0) return;
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null || ((CharacterBase*)player->DrawObject)->GetModelType() != CharacterBase.ModelType.Human) return;
        var human = (Human*)player->DrawObject;
        var up = wanted ?? player->DrawData.IsVisorToggled;
        visorSet = wanted != null;
        PutVisor(human, up);
    }

    private static void PutVisor(Human* human, bool up)
    {
        if (human->VisorToggled == up) return;
        human->StateFlags |= (CharacterBase.StateFlag)0x40000000; // demandé par le jeu pour certaines coiffes
        human->VisorToggled = up;
        human->SetupVisor(human->Head.Id, up);
    }

    private bool armSet, armPut, armOwn; // « arme cachée » vient du skin ; ce qu'on a mis ; le vrai choix du joueur

    // Arme rangée cachée ou montrée, comme l'option du jeu, sur cet écran seulement. null : le vrai choix, à remettre une fois.
    private void KeepArmHidden(bool? wanted)
    {
        if (wanted == null && !armSet || hidden != 0) return;
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null) return;
        var now = player->DrawData.IsWeaponHidden;
        if (!armSet || now != armPut) armOwn = now; // premier passage, ou changé dans le jeu entre-temps
        var target = wanted ?? armOwn;
        // Dégainée, elle reste visible : on attend qu'elle soit rangée.
        if (now != target && (!target || !player->IsWeaponDrawn)) player->DrawData.HideWeapons(target);
        armPut = player->DrawData.IsWeaponHidden;
        armSet = wanted != null || armPut != target;
    }

    // Ce que le vrai personnage cache.
    public (bool Hat, bool Visor, bool Arm) OwnHidden => Control.GetLocalPlayer() is var player && player != null
        ? (player->DrawData.IsHatHidden, player->DrawData.IsVisorToggled, armSet ? armOwn : player->DrawData.IsWeaponHidden) : default;

    // Sa vraie apparence ; null : personnage absent.
    public Look? OwnLook => Control.GetLocalPlayer() is var player && player != null ? new Look(player->DrawData.CustomizeData) : null;

    // Sa vraie voix et son vrai clan, pour l'écoute.
    public (byte Voice, byte Tribe) Own
    {
        get
        {
            var player = Control.GetLocalPlayer();
            return player == null ? default : ((byte)(voiceSet != 0 ? trueVoice : player->Vfx.VoiceId), player->DrawData.CustomizeData.Tribe);
        }
    }

    // Le nouveau corps finit de charger un peu après avoir été créé : un effet lancé trop tôt ne se verrait pas.
    private void Announce()
    {
        if (changedAt is not { } since || hidden != 0) return;
        var now = DateTime.UtcNow;
        var player = Control.GetLocalPlayer();
        var body = player == null ? null : (CharacterBase*)player->DrawObject;
        var late = (now - since).TotalSeconds > 3; // il continue quand même
        var ready = body != null && (late || (player->RenderFlags & VisibilityFlags.Model) == 0 && body->IsVisible && body->HasModelInSlotLoaded == 0 && body->HasModelFilesInSlotLoaded == 0);
        if (!ready) { readyAt = null; return; }
        readyAt ??= now;
        if (!onSpot && !late && (now - readyAt.Value).TotalMilliseconds < 20) return; // une image ou deux, le temps qu'il soit à l'écran
        changedAt = null;
        Plugin.Log.Information($"Nouvelle apparence prête en {(now - since).TotalMilliseconds:0} ms");
        if (!silent) Changed?.Invoke(kind);
    }

    private void Tick(IFramework framework)
    {
        // Caché par l'effet, ou effet qui ne répond plus. Chargement ou cinématique entre-temps : dès que possible.
        if (waiting && (covered || (DateTime.UtcNow - waitingAt).TotalSeconds > 4) && Hindered(Wanted?.Look) == null)
        {
            waiting = false;
            Apply();
        }

        Announce();
        KeepLoan();
        KeepVoice(Seen?.Voice ?? 0);
        KeepVisor(Seen?.Outfit.VisorUp);
        KeepArmHidden(Seen?.Outfit.ArmHidden);
        KeepFace(ItemBook.FaceOf(Seen?.Outfit));
        KeepBack(ItemBook.BackOf(Seen?.Outfit));
        try { KeepFraming(); }
        catch (Exception e) { FrameScenes = false; Plugin.Log.Error(e, "Cadrage des cinématiques arrêté"); }
        KeepSize(Seen?.Outfit.Size ?? 1);
        KeepSheet();
        try { ArmCopies(); }
        catch (Exception e) { Plugin.Log.Error(e, "Arme de cinématique non remplacée"); }

        // L'arme a changé après les gants : on les remet d'accord.
        if (glovesLater && hidden == 0 && dress != null && Control.GetLocalPlayer() is var me && me != null && me->DrawObject != null)
        {
            glovesLater = false;
            if (((CharacterBase*)me->DrawObject)->GetModelType() == CharacterBase.ModelType.Human) Redress(me, ItemBook.Hands);
        }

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
            if (armsChanged || Wanted is { Outfit.Weapons.Count: > 0 }) Rearm();
            Status = Wanted == null ? "Vraie apparence." : "Apparence changée.";
            (changedAt, readyAt, onSpot) = (DateTime.UtcNow, null, false);
        }
        else if (since.TotalSeconds > 5)
        {
            hidden = 0;
            Wanted = null;
            (Loan, From) = (null, Origin.Skin);
            sheetOld = true;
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

    private const int Slots = 10;

    // Recharge le dessin des deux armes à partir des vraies ; OnWeapon y remet celles du skin s'il est encore actif.
    private void Rearm()
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null) return;
        armsChanged = false;
        foreach (var slot in new[] { Slot.MainHand, Slot.OffHand })
        {
            var real = player->DrawData.Weapon(slot).ModelId;
            if (real.Value != 0) player->DrawData.LoadWeapon(slot, real, 1, 0, 1, 0, false);
        }
    }

    // Remplace la tenue sur place ; before garde la vraie, à remettre après.
    private void Dress(EquipmentModelId* equipment, ulong* before, Skin skin)
    {
        for (var i = 0; i < Slots; i++) before[i] = equipment[i].Value;
        try
        {
            if (items() is not { } book) return;
            for (var i = 0; i < Slots; i++) equipment[i].Value = Shown(book, i, before[i], skin);
        }
        catch (Exception e)
        {
            // Jamais d'erreur jusque dans le jeu : la vraie tenue s'affiche.
            Undress(equipment, before);
            Plugin.Log.Error(e, "Tenue non remplacée");
        }
    }

    private static void Undress(EquipmentModelId* equipment, ulong* before)
    {
        for (var i = 0; i < Slots; i++) equipment[i].Value = before[i];
    }

    private CharacterBase* OnCreate(uint model, CustomizeData* customize, EquipmentModelId* equipment, byte unknown)
    {
        if (model != 0 || customize == null) return create.Original(model, customize, equipment, unknown);
        var mine = IsMine(customize) || AwaitsDraw(customize);
        var sheet = SheetBody() is var other && other != null && other->DrawObject == null && IsSheet(customize, other);
        if (!mine && !sheet)
            return Mannequin?.Altered(customize, out var exact) == true ? create.Original(model, &exact, equipment, unknown) : create.Original(model, customize, equipment, unknown);
        // Un vrai personnage de taille 50 est pareil dans la fenêtre : c'est elle, sauf si on attend son redessin.
        if (mine && hidden != 0) sheet = false;
        if (mine) drawn = true;
        if ((sheet ? SheetSkin : Seen) is not { } skin || Plugin.Condition[ConditionFlag.CreatingCharacter]) return create.Original(model, customize, equipment, unknown);

        // Copie : le jeu garde ses propres données intactes.
        var changed = skin.Look.Data;
        if (sheet) changed.Data[HeightAt] = SheetHeight;
        if (equipment == null) return create.Original(model, &changed, equipment, unknown);
        var before = stackalloc ulong[Slots];
        Dress(equipment, before, skin);
        try { return create.Original(model, &changed, equipment, unknown); }
        finally { Undress(equipment, before); }
    }

    // Changement de tenue : le jeu redonne la vraie race au dessin ; sans remplacement, il le referait à chaque fois.
    private bool OnUpdate(Human* human, Human.DrawData* data, bool skipEquipment)
    {
        var sheet = human != null && SheetBody() is var body && body != null && (nint)body->DrawObject == (nint)human;
        if ((sheet ? SheetSkin : Seen) is not { } skin || human == null || data == null || human->Customize.Tribe != skin.Look.Tribe || human->Customize.Sex != skin.Look.Sex)
            return update.Original(human, data, skipEquipment);
        if (sheet ? !IsSheet((CustomizeData*)data, SheetBody()) : !IsMine((CustomizeData*)data) && !IsFramed(human))
            return update.Original(human, data, skipEquipment);

        var real = *(CustomizeData*)data;
        var equipment = (EquipmentModelId*)((byte*)data + 0x20); // après l'apparence, dans Human.DrawData
        var before = stackalloc ulong[Slots];
        Dress(equipment, before, skin);
        *(CustomizeData*)data = skin.Look.Data;
        if (sheet) ((CustomizeData*)data)->Data[HeightAt] = SheetHeight;
        var face = data->Glasses[0];
        if (FaceModel(ItemBook.FaceOf(skin.Outfit)) is { } other) data->Glasses[0].Value = other;
        try { return update.Original(human, data, skipEquipment); }
        finally
        {
            data->Glasses[0] = face;
            *(CustomizeData*)data = real;
            Undress(equipment, before);
        }
    }

    // Une seule pièce change (équipement mis ou retiré).
    private bool OnDress(CharacterBase* body, uint slot, EquipmentModelId* model)
    {
        var player = Control.GetLocalPlayer();
        var sheet = SheetBody() is var other && other != null && body != null && (nint)other->DrawObject == (nint)body;
        if ((sheet ? SheetSkin : Seen) is not { } skin || model == null || slot >= Slots || player == null || body == null || !sheet && (nint)player->DrawObject != (nint)body || hidden != 0 || items() is not { } book)
            return dress!.Original(body, slot, model);
        var shown = *model;
        shown.Value = Shown(book, (int)slot, model->Value, skin);
        return dress!.Original(body, slot, &shown);
    }

    // Armes : le jeu charge d'abord la vraie, puis on ne remplace que le dessin (skipGameObject à 1).
    private void OnWeapon(DrawDataContainer* container, Slot slot, WeaponModelId weapon, byte redraw, byte a5, byte skipGameObject, byte a7, bool a8)
    {
        arm.Original(container, slot, weapon, redraw, a5, skipGameObject, a7, a8);
        var player = Control.GetLocalPlayer();
        if (Seen is not { } skin || player == null || weapon.Value == 0 || items() is not { } book) return;
        var copy = container != &player->DrawData;
        var sheet = copy && SheetBody() is var other && other != null && container == &other->DrawData;
        if (sheet && SheetSkin == null) return;
        if (copy && (slot > Slot.OffHand || !sheet && (!IsCopy(container, player) || weapon.Value != player->DrawData.Weapon(slot).ModelId.Value))) return;
        var main = copy && !sheet ? player->DrawData.Weapon(Slot.MainHand).ModelId.Value : slot == Slot.MainHand ? weapon.Value : container->Weapon(Slot.MainHand).ModelId.Value;
        if (!copy && slot == Slot.MainHand && skin.Outfit.Weapons.Count > 0) glovesLater = true;
        // Troisième place : le jeu y remet parfois l'arme principale (Sage).
        if (slot == Slot.System && weapon.Value != main) return;
        var shown = weapon;
        try { shown.Value = book.Arm(slot == Slot.OffHand ? 1 : 0, weapon.Value, main, skin.Outfit); }
        catch (Exception e) { Plugin.Log.Error(e, "Arme non remplacée"); }
        if (shown.Value == weapon.Value) return;
        if (!copy) armsChanged = true;
        arm.Original(container, slot, shown, 1, a5, 1, a7, a8);
    }

    // En cinématique et en mode pose, le jeu montre une copie du personnage, rangée à part.
    private const int CopyStart = 200, CopyEnd = 440;
    private readonly Dictionary<(nint, Slot), int> tries = new();

    private bool IsCopy(DrawDataContainer* container, BattleChara* player)
    {
        var owner = container->OwnerObject;
        if (owner == null || owner->ObjectIndex is < CopyStart or >= CopyEnd) return false;
        return SameLook(container, player) || IsFramed(container);
    }

    // La copie peut recevoir son arme avant son apparence : on vérifie donc aussi ce qu'elle a vraiment en main.
    private void ArmCopies()
    {
        if (Seen is not { Outfit.Weapons.Count: > 0 } skin || items() is not { } book) { tries.Clear(); return; }
        var player = Control.GetLocalPlayer();
        var manager = GameObjectManager.Instance();
        if (player == null || manager == null) return;
        var any = false;
        for (var i = CopyStart; i < CopyEnd; i++)
        {
            var thing = manager->Objects.IndexSorted[i].Value;
            if (thing == null || thing->DrawObject == null || !thing->IsCharacter() || (nint)thing == (nint)SheetBody()) continue;
            var parts = &((Character*)thing)->DrawData;
            if (!IsCopy(parts, player)) continue;
            any = true;
            var main = player->DrawData.Weapon(Slot.MainHand).ModelId.Value;
            foreach (var slot in new[] { Slot.MainHand, Slot.OffHand })
            {
                var real = player->DrawData.Weapon(slot).ModelId;
                var held = parts->Weapon(slot).Weapon;
                // Une autre arme que la mienne : celle de l'histoire, on n'y touche pas.
                if (held == null || real.Value == 0 || parts->Weapon(slot).ModelId.Value != real.Value) continue;
                var shown = real;
                shown.Value = book.Arm(slot == Slot.OffHand ? 1 : 0, real.Value, main, skin.Outfit);
                var key = ((nint)parts, slot);
                if (shown.Value == real.Value || shown.Value != 0 && held->ModelSetId == shown.Id && held->SecondaryId == shown.Type && held->Variant == shown.Variant && held->Stain0 == shown.Stain0 && held->Stain1 == shown.Stain1) { tries.Remove(key); continue; }
                // Trois essais au plus : si le jeu refuse, on n'insiste pas à chaque image.
                var count = tries.GetValueOrDefault(key);
                if (count >= 3) continue;
                tries[key] = count + 1;
                Plugin.Log.Information($"Arme de la copie {i} remplacée ({slot}, essai {count + 1})");
                arm.Original(parts, slot, shown, 1, 0, 1, 0, false);
            }
        }

        if (!any) tries.Clear();
    }

    private static bool IsMine(CustomizeData* customize)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return false;
        ref var mine = ref player->DrawData.CustomizeData;
        return new Span<byte>(customize, sizeof(CustomizeData)).SequenceEqual(mine.Data);
    }
}
