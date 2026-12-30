using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using Texture = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Texture;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace JolieMiroir;

// Aperçu du personnage, dessiné par le moteur d'aperçu du jeu (celui de la fiche de personnage) dans une image à part.
// L'apparence et la tenue se donnent au départ : pour en changer, l'aperçu repart de zéro.
// Ce que l'aperçu cadre : un os du personnage, l'agrandissement, et un décalage vers le haut. Sans os : tout le corps.
public readonly record struct Focus(string? Bone, float Scale = 1, float Up = 0)
{
    public static readonly Focus Body = new(null);
    public static readonly Focus Face = new("j_kao", 4.5f, 0.06f);
    public static readonly Focus Eyes = new("j_kao", 6, 0.06f);
    public static readonly Focus Hair = new("j_kao", 3, 0.04f);
}

public sealed unsafe class Preview : IDisposable
{
    // Une des 8 places du jeu : celle-ci ne sert qu'au portrait de groupe en fin de mission (voir Safe).
    private const uint Slot = 7;
    private const uint Ready = 6;

    private CharaView* view;
    private CharaViewModelData shown;
    private readonly Func<ItemBook?> items;
    private Skin? asked;
    private bool armed, hatTried;
    private DateTime askedAt, changedAt, comparedAt;
    private bool broken, placed, pending;
    private DateTime startedAt;
    private readonly delegate* unmanaged<void*, void> hold; // remet l'arme en place dans la main après un changement
    // Hauteur visible, dans l'unité du jeu : 3 au départ, de 0,5 (tout près) à 5. Un cran de molette vaut 0,2.
    public const float Far = 5, Near = 0.5f;
    private const float Start0 = 3, Notch = 0.2f, Mouse = 0.01f;
    private float yaw, height = Start0;
    private float crop = 1; // hauteur de l'image divisée par celle du cadre : la caméra recule d'autant, le personnage garde sa taille
    private Vector2 pan; // déplacement du personnage, dans la même unité
    private Focus focus = Focus.Body;
    private bool follow = true; // faux dès que la vue est réglée à la main, jusqu'au prochain cadrage
    private bool aim;
    private (float Height, Vector2 Pan)? goal; // cadrage vers lequel la vue glisse

    // Arme en main, ou rangée. Un personnage qui vient d'être chargé l'a toujours rangée.
    public bool Drawn { get; set; }

    // Ce que montre l'aperçu : le choix du skin, sinon le vrai personnage.
    public bool HatHidden => asked?.Outfit.HatHidden ?? (!hatTried && shown.HeadgearHidden);
    public bool VisorUp => asked?.Outfit.VisorUp ?? shown.VisorClosed;

    public Preview(Func<ItemBook?> items)
    {
        this.items = items;
        if (Plugin.Scanner.TryScanText("E8 ?? ?? ?? ?? 41 F6 86 7E 0D 00 00 40", out var at)) hold = (delegate* unmanaged<void*, void>)at;
        else Plugin.Log.Warning("Aperçu : l'arme se changera en rechargeant le personnage");
        Plugin.Framework.Update += Tick;
    }

    // À appeler sur le fil du jeu.
    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        Stop();
        Decor.Dispose();
    }

    // Demandé à chaque image tant que la page est ouverte ; sans demande, l'aperçu s'arrête.
    // withWeapon : montre aussi les armes. withHat : montre la coiffe même si le chapeau est masqué (coiffe survolée).
    public void Ask(Skin skin, bool withWeapon, bool withHat)
    {
        var now = DateTime.UtcNow;
        if (!ReferenceEquals(skin, asked) || armed != withWeapon || hatTried != withHat) (changedAt, pending) = (now, true);
        (asked, armed, hatTried, askedAt) = (skin, withWeapon, withHat, now);
    }

    // Image et taille ; null tant qu'elle n'est pas prête.
    public (ImTextureID Image, Vector2 Size, Vector2 Uv)? Picture()
    {
        if (view == null || view->State != Ready) return null;
        var targets = RenderTargetManager.Instance();
        var texture = targets == null ? null : targets->GetCharaViewTexture(Slot);
        if (texture == null || texture->D3D11ShaderResourceView == null || texture->AllocatedWidth == 0 || texture->AllocatedHeight == 0) return null;
        var size = new Vector2(texture->ActualWidth, texture->ActualHeight);
        return (new ImTextureID((nint)texture->D3D11ShaderResourceView), size, size / new Vector2(texture->AllocatedWidth, texture->AllocatedHeight));
    }

    // La vue est gardée en mémoire : l'aperçu repart de zéro à chaque changement d'apparence.
    public void Turn(float by) { yaw += by; if (Shown) view->SetCameraYawAndPitch(by, 0); }

    // Agrandissement : 1 au départ.
    public float Scale => Start0 / height;

    // at : point de l'image à garder en place, de -0,5 à 0,5 depuis le centre (vers la droite et vers le haut).
    public void ZoomTo(float scale, Vector2 at)
    {
        follow = false;
        goal = null;
        SetScale(scale, at);
    }

    private void SetScale(float scale, Vector2 at)
    {
        var next = Math.Clamp(Start0 / MathF.Max(0.1f, scale), Near, Far / crop);
        var by = next - height;
        if (by == 0) return;
        height = next;
        if (Shown) view->SetCameraDistance(by * crop / Notch);
        Shift(at * by);
    }

    // Plus grand réglage possible : la caméra du jeu ne recule pas plus loin.
    public const float MostCrop = Far / Start0;

    // Cadre plus large que l'image du jeu : elle est montrée plus grande, et dépasse en haut et en bas.
    public void Fill(float by)
    {
        by = Math.Clamp(by, 1, MostCrop);
        if (MathF.Abs(by - crop) < 0.0005f) return;
        if (height > Far / by) SetScale(Start0 * by / Far, Vector2.Zero);
        if (Shown && placed) view->SetCameraDistance(height * (by - crop) / Notch);
        crop = by;
    }

    // by : en pixels de l'image, tall : sa hauteur.
    public void Move(Vector2 by, float tall)
    {
        follow = false;
        goal = null;
        Shift(by / tall * height);
    }

    private void Shift(Vector2 by)
    {
        var before = pan;
        pan = Vector2.Clamp(pan + by, new Vector2(-1, -1.4f), new Vector2(1, 1.4f)); // limites du jeu
        if (Shown) Push(pan - before);
    }

    private void Push(Vector2 by)
    {
        if (by == Vector2.Zero) return;
        by /= Mouse * height * crop / Start0; // le jeu attend des pixels de souris, réduits quand on est près
        view->SetCameraXAndY(by.X, by.Y);
    }

    // Cadre une partie du corps ; se fait dès que le personnage est prêt, et se refait s'il change.
    public void Look(Focus at)
    {
        focus = at;
        follow = aim = true;
    }

    private void Aim()
    {
        if (focus.Bone == null)
        {
            aim = false;
            goal = (Start0 / focus.Scale, Vector2.Zero);
            return;
        }

        var body = view->GetCharacter();
        var human = body == null ? null : (CharacterBase*)body->DrawObject;
        if (human == null || human->Skeleton == null || human->Skeleton->PartialSkeletonCount == 0 || human->Skeleton->PartialSkeletons == null) return;
        var pose = human->Skeleton->PartialSkeletons[0].GetHavokPose(0);
        if (pose == null || pose->Skeleton == null || pose->ModelPose.Length == 0) return;
        for (var i = 0; i < pose->Skeleton->Bones.Length && i < pose->ModelPose.Length; i++)
        {
            if (pose->Skeleton->Bones[i].Name.String != focus.Bone) continue;
            var root = human->Skeleton->Transform;
            var bone = pose->ModelPose[i].Translation;
            var turn = new Quaternion(root.Rotation.X, root.Rotation.Y, root.Rotation.Z, root.Rotation.W);
            var place = Vector3.Transform(new Vector3(bone.X * root.Scale.X, (bone.Y + focus.Up) * root.Scale.Y, bone.Z * root.Scale.Z), turn) + new Vector3(root.Position.X, root.Position.Y, root.Position.Z);
            var ratio = view->ZoomRatio;
            if (ratio <= 0 || !float.IsFinite(place.X + place.Y)) return;
            aim = false;
            // La caméra vise 1,4 de haut ; tout est divisé par le rapport de taille de la race.
            goal = (Start0 / focus.Scale * (posing ? HeadRoom : 1), Vector2.Clamp(pan + new Vector2(-place.X * ratio, 1.4f - place.Y * ratio), new Vector2(-1, -1.4f), new Vector2(1, 1.4f)));
            return;
        }

        aim = false; // os absent : on garde la vue
    }

    // La vue glisse vers son cadrage au lieu d'y sauter.
    private void Glide(float seconds)
    {
        if (goal is not { } to) return;
        var close = MathF.Abs(to.Height - height) < 0.004f && Vector2.Distance(to.Pan, pan) < 0.002f;
        var part = close || posing ? 1 : 1 - MathF.Exp(-seconds * 9);
        SetScale(Start0 / (height + (to.Height - height) * part), Vector2.Zero);
        Shift((to.Pan - pan) * part);
        if (close || posing) goal = null;
    }

    // Pose pour une photo : tête de face, ou tout le corps pour une tenue. La vue d'avant est rendue ensuite.
    private bool posing;
    private float size = 1; // taille du PNJ montré
    private (float Height, Vector2 Pan, float Yaw, Focus Focus, bool Follow, (float, Vector2)? Goal) before;

    public void StartPose(bool whole)
    {
        if (posing) return;
        before = (height, pan, yaw, focus, follow, goal);
        posing = pending = true;
        Turn(-yaw);
        Look(whole ? new Focus(null, Start0 / Far) : new Focus("j_kao", 3.4f, 0.04f));
    }

    public void EndPose()
    {
        if (!posing) return;
        posing = false;
        pending = true;
        Turn(before.Yaw - yaw);
        goal = null;
        SetScale(Start0 / before.Height, Vector2.Zero);
        Shift(before.Pan - pan);
        (focus, follow, aim, goal) = (before.Focus, before.Follow, false, before.Goal);
    }

    // Le jeu agrandit les Lalafells pour remplir l'image : la photo de leur tête doit être prise d'autant plus loin.
    // Seulement eux : un petit personnage d'une autre race garde le même cadrage que les grands.
    public float HeadRoom => view != null && shown.CustomizeData.Race == 3 && float.IsFinite(view->ZoomRatio) ? Math.Clamp(view->ZoomRatio, 1, 1.8f) : 1;

    // Hauteur montrée par l'image entière.
    public float Span => height * crop;

    // Tout est chargé et la caméra ne bouge plus.
    public bool Settled
    {
        get
        {
            if (!Loaded || pending || aim || goal != null) return false;
            var body = view->GetCharacter();
            var human = body == null ? null : (CharacterBase*)body->DrawObject;
            return human != null && human->HasModelInSlotLoaded == 0 && human->HasModelFilesInSlotLoaded == 0;
        }
    }

    public void ResetView()
    {
        (focus, follow, aim) = (Focus.Body, true, false);
        Turn(-yaw);
        goal = (Start0, Vector2.Zero);
    }

    private bool Shown => view != null && view->State == Ready;

    private static bool Safe()
    {
        var c = Plugin.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.LoggingOut] || c[ConditionFlag.CreatingCharacter]) return false;
        if (c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78] || Plugin.ClientState.IsGPosing) return false;
        return MapButton.Find("BannerParty") == null;
    }

    private void Tick(IFramework framework)
    {
        if (broken) return;
        try
        {
            var now = DateTime.UtcNow;
            var player = Control.GetLocalPlayer();
            if (asked is not { Look.Valid: true } skin || (now - askedAt).TotalSeconds > 0.5 || player == null || player->DrawObject == null || !Safe()) { Stop(); return; }

            // Un choix : montré presque aussitôt. Vraie tenue : vérifiée une fois par seconde.
            if (view == null || pending && (now - comparedAt).TotalMilliseconds > 50 || (now - comparedAt).TotalSeconds > 1)
            {
                comparedAt = now;
                var data = new CharaViewModelData();
                data.CopyFromCharacter((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)player);
                data.CustomizeData = skin.Look.Data;
                // Une nuance invisible : sans elle, l'aperçu de sa vraie race passerait pour le vrai personnage et prendrait l'apparence choisie.
                data.CustomizeData.BustSize = (byte)(data.CustomizeData.BustSize > 0 ? data.CustomizeData.BustSize - 1 : 1);
                data.WeaponHidden = false; // toujours chargée, puis cachée hors de la page Armes : changer de page ne recharge rien
                if (items() is { } book)
                {
                    var worn = player->DrawData.EquipmentModelIds;
                    var main = data.WeaponModelIds[0].Value;
                    if (skin.Outfit.Gear.GetValueOrDefault(0) is { Item: > 0 } or { Model: > 0 }) data.HeadgearHidden = false; // une coiffe choisie se montre
                    for (var i = 0; i < worn.Length; i++) data.EquipmentModelIds[i].Value = book.Dress(i, worn[i].Value, main, skin.Outfit, skin.Look.Race, skin.Look.Sex);
                    for (var i = 0; i < 2; i++) data.WeaponModelIds[i].Value = book.Arm(i, data.WeaponModelIds[i].Value, main, skin.Outfit);
                }

                if (ItemBook.FaceOf(skin.Outfit) is { } face) data.GlassesIds[0] = face;
                data.HeadgearHidden = !hatTried && (skin.Outfit.HatHidden ?? data.HeadgearHidden);
                data.VisorClosed = skin.Outfit.VisorUp ?? data.VisorClosed;
                if (view != null && (Same(data, shown) || Adjust(data))) pending = false;
                // Il charge encore : la nouvelle pièce attend, plutôt que de tout reprendre.
                else if (view != null && !Loaded && Light(data) && (now - startedAt).TotalSeconds < 4) pending = true;
                else if (view == null || (now - changedAt).TotalMilliseconds > 150)
                {
                    pending = false;
                    startedAt = now;
                    Start(data);
                }
                else pending = true;
            }

            if (!pending) size = MathF.Min(skin.Outfit.Size, Size.MostShown);
            // Photo : tout le monde à la même taille, pour garder le même cadrage.
            if (Shown) Size.Put((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)view->GetCharacter(), posing ? 1 : size);
            if (view != null) view->Render(FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->FrameCounter);
            if (Shown && !placed)
            {
                placed = true;
                if (yaw != 0) view->SetCameraYawAndPitch(yaw, 0);
                if (height * crop != Start0) view->SetCameraDistance((height * crop - Start0) / Notch);
                Push(pan);
                aim = follow && focus.Bone != null;
            }
            else if (Loaded)
            {
                // Le jeu refuse parfois (arme pas encore chargée, demande trop récente) : redemandé tant que ce n'est pas fait.
                if (view->GetCharacter() is var body && body != null && body->IsWeaponDrawn != (armed && Drawn)) view->ToggleDrawWeapon(armed && Drawn);
                // Sans effet si la visière est déjà comme il faut ; redit car une nouvelle coiffe peut repartir de zéro.
                if (body != null) body->DrawData.SetVisor(shown.VisorClosed);
                if (aim || posing && focus.Bone != null) Aim(); // photo : la tête est suivie jusqu'au déclenchement, car le personnage bouge
                Glide((float)framework.UpdateDelta.TotalSeconds);
            }

            if (Shown)
            {
                ShowWeapons();
                PutBackdrop();
            }
        }
        catch (Exception e)
        {
            broken = true;
            Plugin.Log.Error(e, "Aperçu arrêté");
        }
    }

    private void ShowWeapons()
    {
        var body = view->GetCharacter();
        if (body == null) return;
        ref var parts = ref body->DrawData;
        if (parts.IsWeaponHidden != !armed) parts.HideWeapons(!armed);
        if (armed) return;
        // Le jeu montre toujours une arme en main : cachée tout de suite, sans attendre qu'elle soit rengainée.
        for (var i = 0; i < 3; i++)
            if (parts.WeaponData[i].Weapon is var weapon && weapon != null) ((DrawObject*)weapon)->IsVisible = false;
    }

    // Juste avant de dessiner un joueur, le jeu remplace ce qu'un joueur ne peut pas avoir (visages, coiffures et couleurs de PNJ),
    // et l'aperçu passe pour un joueur. Vrai si ce dessin est celui de l'aperçu, avec quelque chose de remplacé : exact est alors ce qu'il fallait.
    public bool Altered(CustomizeData* drawn, out CustomizeData exact)
    {
        exact = shown.CustomizeData;
        if (view == null || broken) return false;
        var body = view->GetCharacter();
        if (body == null || body->DrawObject != null) return false; // il n'attend pas d'être dessiné
        exact.Height = drawn->Height; // le jeu donne la même taille à tous ses aperçus
        if (drawn->Race != exact.Race || drawn->Sex != exact.Sex || drawn->Tribe != exact.Tribe) return false;
        var changed = false;
        for (var i = 0; i < sizeof(CustomizeData); i++)
        {
            var (got, wanted) = (drawn->Data[i], exact.Data[i]);
            if (got == wanted) continue;
            // Le jeu ne met que 0, 1 ou 50 à la place, et un visage ou une coiffure de joueur. Autre chose : c'est quelqu'un d'autre.
            if (i is not (ChoiceBook.Face or 6) && (got & 0x7F) is not (0 or 1 or 50)) return false;
            changed = true;
        }

        return changed;
    }

    // Les deux à faux : le personnage est fini de charger.
    private bool Loaded => Shown && !view->CharacterDataCopied && !view->CharacterLoaded;

    // Vrai si seuls les traits, les vêtements ou les armes changent : pas besoin de refaire le personnage.
    private bool Light(CharaViewModelData data)
    {
        var (a, b) = (shown.CustomizeData, data.CustomizeData);
        if (a.Race != b.Race || a.Sex != b.Sex || a.BodyType != b.BodyType || a.Tribe != b.Tribe || a.Face != b.Face) return false;
        var other = shown;
        other.CustomizeData = b;
        other.HeadgearHidden = data.HeadgearHidden;
        other.VisorClosed = data.VisorClosed;
        other.GlassesIds[0] = data.GlassesIds[0];
        for (var i = 0; i < 10; i++) other.EquipmentModelIds[i] = data.EquipmentModelIds[i];
        for (var i = 0; i < 2; i++) other.WeaponModelIds[i] = data.WeaponModelIds[i];
        return Same(data, other);
    }

    // Change sur place ce qui est différent : l'image reste, le personnage ne se recharge pas.
    private bool Adjust(CharaViewModelData data)
    {
        if (!Loaded || !Light(data)) return false;
        var body = view->GetCharacter();
        var human = body == null ? null : (Human*)body->DrawObject;
        if (human == null || ((CharacterBase*)human)->GetModelType() != CharacterBase.ModelType.Human) return false;
        var weapons = data.WeaponModelIds[0].Value != shown.WeaponModelIds[0].Value || data.WeaponModelIds[1].Value != shown.WeaponModelIds[1].Value;
        if (weapons && hold == null) return false;

        var (before, after) = (shown.CustomizeData, data.CustomizeData);
        if (!new Span<byte>(&before, sizeof(CustomizeData)).SequenceEqual(new Span<byte>(&after, sizeof(CustomizeData))))
        {
            var draw = new Human.DrawData();
            *(CustomizeData*)&draw = after;
            human->HairId = 0; // sinon le jeu croit la coiffure déjà en place
            if (!human->UpdateDrawData(&draw, true)) return false;
            body->DrawData.CustomizeData = after;
        }

        if (weapons)
        {
            for (var i = 0; i < 2; i++)
            {
                if (data.WeaponModelIds[i].Value == shown.WeaponModelIds[i].Value) continue;
                body->DrawData.LoadWeapon((DrawDataContainer.WeaponSlot)i, data.WeaponModelIds[i], 1, 0, 0, 0, false);
                // Comme le jeu : l'arme va dans la scène de l'aperçu, pas dans le monde.
                var weapon = body->DrawData.WeaponData[i].Weapon;
                if (weapon != null) ((delegate* unmanaged<void*, nint, void>)(*(void***)weapon)[31])(weapon, view->CameraManager);
            }

            hold(&body->Timeline);
        }

        var hat = data.HeadgearHidden != shown.HeadgearHidden;
        if (hat) body->DrawData.IsHatHidden = data.HeadgearHidden; // lu par le jeu juste en dessous
        for (var i = 0; i < 10; i++)
        {
            var model = data.EquipmentModelIds[i];
            if (model.Value != shown.EquipmentModelIds[i].Value || weapons && i == ItemBook.Hands || hat && i == 0) body->DrawData.LoadEquipment((DrawDataContainer.EquipmentSlot)i, &model, true);
        }

        if (data.GlassesIds[0] != shown.GlassesIds[0]) body->DrawData.SetGlasses(0, data.GlassesIds[0]);

        view->SetModelData(&data);
        shown = data;
        return true;
    }

    private static bool Same(CharaViewModelData a, CharaViewModelData b) =>
        new Span<byte>(&a, sizeof(CharaViewModelData)).SequenceEqual(new Span<byte>(&b, sizeof(CharaViewModelData)));

    // Le jeu colle une image grise derrière ses aperçus : la nôtre prend sa place, et la sienne est rendue à la fin.
    public Backdrop Decor { get; } = new();
    private Texture* backdrop, original;

    private void PutBackdrop()
    {
        var engine = OffscreenRenderingManager.Instance();
        if (engine == null) return;
        if (backdrop == null)
        {
            if (Decor.Picture is not { } picture) return;
            backdrop = (Texture*)Plugin.Textures.ConvertToKernelTexture(picture, true);
            if (backdrop == null) return;
        }

        ref var place = ref engine->BackgroundTextures[(int)Slot];
        if (place.Value == backdrop) return;
        if (original != null) original->DecRef();
        original = place.Value; // sa référence passe de la case à nous
        backdrop->IncRef();
        place = backdrop;
    }

    private void GiveBackdropBack()
    {
        var engine = OffscreenRenderingManager.Instance();
        if (engine != null && backdrop != null && engine->BackgroundTextures[(int)Slot].Value == backdrop)
        {
            engine->BackgroundTextures[(int)Slot] = original;
            backdrop->DecRef();
        }
        else if (original != null) original->DecRef();
        original = null;
        if (backdrop != null) backdrop->DecRef();
        backdrop = null;
    }

    private void Start(CharaViewModelData data)
    {
        if (view == null) view = IMemorySpace.GetUISpace()->Create<CharaView>();
        else view->Release();
        if (view == null) { broken = true; return; }
        view->Initialize(null, Slot, 0);
        view->SetModelData(&data);
        shown = data;
        placed = false;
    }

    private void Stop()
    {
        if (view == null) return;
        var old = view;
        view = null;
        old->Release();
        old->Dtor(0);
        IMemorySpace.Free(old);
        GiveBackdropBack();
    }
}
