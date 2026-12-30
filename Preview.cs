using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace JolieMiroir;

// Aperçu du personnage, dessiné par le moteur d'aperçu du jeu (celui de la fiche de personnage) dans une image à part.
// L'apparence et la tenue se donnent au départ : pour en changer, l'aperçu repart de zéro.
public sealed unsafe class Preview : IDisposable
{
    // Une des 8 places du jeu : celle-ci ne sert qu'au portrait de groupe en fin de mission (voir Safe).
    private const uint Slot = 7;
    private const uint Ready = 6;

    private CharaView* view;
    private CharaViewModelData shown;
    private readonly Func<ItemBook?> items;
    private Skin? asked;
    private bool armed;
    private DateTime askedAt, changedAt, comparedAt;
    private bool broken, placed;
    private float yaw, zoom;
    private Vector2 pan;

    public Preview(Func<ItemBook?> items)
    {
        this.items = items;
        Plugin.Framework.Update += Tick;
    }

    // À appeler sur le fil du jeu.
    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        Stop();
    }

    // Demandé à chaque image tant que la page est ouverte ; sans demande, l'aperçu s'arrête.
    // withWeapon : montre aussi les armes.
    public void Ask(Skin skin, bool withWeapon)
    {
        var now = DateTime.UtcNow;
        if (!ReferenceEquals(skin, asked) || armed != withWeapon) changedAt = now;
        (asked, armed, askedAt) = (skin, withWeapon, now);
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
    public void Zoom(float by) { zoom = Math.Clamp(zoom + by, -40, 40); if (Shown) view->SetCameraDistance(by); }
    public void Move(Vector2 by) { pan += by; if (Shown) view->SetCameraXAndY(by.X, by.Y); }

    public void ResetView()
    {
        (yaw, zoom, pan) = (0, 0, Vector2.Zero);
        shown = default; // repart de zéro au prochain contrôle
        comparedAt = DateTime.MinValue;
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

            // Nouvelle race : tout de suite après le dernier choix. Nouvelle tenue : vérifiée une fois par seconde.
            if (view == null || changedAt > comparedAt && (now - changedAt).TotalMilliseconds > 150 || (now - comparedAt).TotalSeconds > 1)
            {
                comparedAt = now;
                var data = new CharaViewModelData();
                data.CopyFromCharacter((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)player);
                data.CustomizeData = skin.Look.Data;
                // Une nuance invisible : sans elle, l'aperçu de sa vraie race passerait pour le vrai personnage et prendrait l'apparence choisie.
                data.CustomizeData.BustSize = (byte)(data.CustomizeData.BustSize > 0 ? data.CustomizeData.BustSize - 1 : 1);
                data.WeaponHidden = !armed;
                if (items() is { } book)
                {
                    var worn = player->DrawData.EquipmentModelIds;
                    var main = data.WeaponModelIds[0].Value;
                    if (skin.Outfit.Gear.GetValueOrDefault(0)?.Item is > 0) data.HeadgearHidden = false; // une coiffe choisie se montre
                    for (var i = 0; i < worn.Length; i++) data.EquipmentModelIds[i].Value = book.Dress(i, worn[i].Value, main, skin.Outfit, skin.Look.Race, skin.Look.Sex);
                    for (var i = 0; i < 2; i++) data.WeaponModelIds[i].Value = book.Arm(i, data.WeaponModelIds[i].Value, main, skin.Outfit);
                }

                if (view == null || !Same(data, shown)) Start(data);
            }

            if (view != null) view->Render(FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance()->FrameCounter);
            if (Shown && !placed)
            {
                placed = true;
                if (yaw != 0) view->SetCameraYawAndPitch(yaw, 0);
                if (zoom != 0) view->SetCameraDistance(zoom);
                if (pan != Vector2.Zero) view->SetCameraXAndY(pan.X, pan.Y);
            }
        }
        catch (Exception e)
        {
            broken = true;
            Plugin.Log.Error(e, "Aperçu arrêté");
        }
    }

    private static bool Same(CharaViewModelData a, CharaViewModelData b) =>
        new Span<byte>(&a, sizeof(CharaViewModelData)).SequenceEqual(new Span<byte>(&b, sizeof(CharaViewModelData)));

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
    }
}
