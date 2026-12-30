using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using PlayerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace JolieMiroir;

// Photo de chaque skin (la tête) et de chaque tenue (tout le corps), prise dans l'aperçu quand leur page est ouverte.
public sealed partial class Window
{
    private const float Side = 0.43f; // côté de la photo, dans l'unité de la caméra : la tête, la coiffure et une coiffe
    private const float WholeSide = 2.9f; // pour une tenue : des pieds à la tête
    private const float Steady = 1; // secondes sans rien qui charge avant la photo : les cheveux ont fini de bouger
    private static readonly Guid Png = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf"); // format d'image de Windows

    private readonly HashSet<SavedSkin> seen = new(); // déjà photographiés, ou impossibles : pas de nouvel essai
    private SavedSkin? posing;
    private Skin? pose;
    private float waited, steady;

    private static string PhotoPath(string name) => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "photos", name);

    // Le skin à montrer pour sa photo ; null : rien à photographier.
    private Skin? Pose()
    {
        if (posing != null && (page != SkinPage || posing.Of.Length == 0 && !config.Skins.Contains(posing))) StopPose();
        if (posing == null && page == SkinPage && framed == page && (Myself(false) ?? Myself(true) ?? config.Skins.Find(s => s.Photo.Length == 0 && !seen.Contains(s) && Look.Check(s.Look))) is { } next)
        {
            (posing, waited, steady) = (next, 0, 0);
            // Une tenue est photographiée sur le vrai personnage, comme dans l'aperçu.
            pose = new Skin(next.Part == Part.Outfit && disguise.OwnLook is { Valid: true } own ? own : new Look(next.Look.ToArray()), next.Outfit.Copy(), next.Voice);
            if (next.Part == Part.Look && HoodedTop()) pose.Outfit.Gear[1] = new Piece { Item = 0 };
            preview.StartPose(next.Part == Part.Outfit);
        }

        return posing == null ? null : pose;
    }

    private string triedSelf = string.Empty, triedFace = string.Empty; // dernier état photographié ou essayé : pas de nouvel essai

    // Le haut porté en ce moment cache la tête (costume entier).
    private unsafe bool HoodedTop()
    {
        var player = Control.GetLocalPlayer();
        return player != null && items()?.Worn(1, player->DrawData.EquipmentModelIds[1].Value) is { } top && (top.Blocks & 1) != 0;
    }

    // « Moi » : la photo enregistrée du personnage en cours ; null : pas encore prise.
    public SavedSkin? Me => config.Selves.GetValueOrDefault(OwnId());
    public SavedSkin? MyFace => config.SelfFaces.GetValueOrDefault(OwnId()); // sans coiffe

    // Le vrai personnage, avec son propre mirage, s'il a changé depuis sa dernière photo ; null sinon. bare : sans coiffe.
    private unsafe SavedSkin? Myself(bool bare)
    {
        var player = Control.GetLocalPlayer();
        if (player == null || PlayerState.Instance()->ContentId == 0) return null;
        ref var worn = ref player->DrawData;
        var look = worn.CustomizeData.Data.ToArray();
        if (!Look.Check(look)) return null;
        // Seul ce qui se voit sur la photo compte : la tête, la coiffe et le haut. Le premier chiffre change avec le cadrage, pour la refaire.
        var now = $"2-{PlayerState.Instance()->ContentId:X}-{Convert.ToHexString(look)}-{(bare || worn.IsHatHidden ? 0 : worn.EquipmentModelIds[0].Value):X}-{worn.EquipmentModelIds[1].Value:X}";
        if (now == (bare ? triedFace : triedSelf) || (bare ? MyFace : Me) is { Photo.Length: > 0 } old && old.Of == now && File.Exists(PhotoPath(old.Photo))) return null;
        if (bare) triedFace = now;
        else triedSelf = now;
        return new SavedSkin { Name = "Moi", Look = look, Of = now, Part = bare ? Part.Look : Part.Both, Outfit = bare ? SavedSkin.BareHead() : new Outfit() };
    }

    private void StopPose()
    {
        (posing, pose) = (null, null);
        preview.EndPose();
    }

    // Après le dessin de l'aperçu : la photo se fait dès que le personnage est prêt.
    private void TakePhoto((ImTextureID Image, Vector2 Size, Vector2 Uv)? picture)
    {
        if (posing is not { } skin) return;
        var passed = ImGui.GetIO().DeltaTime;
        waited += passed;
        steady = picture != null && preview.Settled ? steady + passed : 0;
        if (steady < Steady && waited < 15) return;
        seen.Add(skin);
        if (steady >= Steady && picture is { } image) Shoot(skin, image);
        else Plugin.Log.Warning($"Pas de photo pour « {skin.Name} » : l'aperçu n'était pas prêt");
        StopPose();
    }

    private void Shoot(SavedSkin skin, (ImTextureID Image, Vector2 Size, Vector2 Uv) image)
    {
        try
        {
            var size = new Vector2(192);
            // Jamais plus large que l'image : la photo serait déformée.
            var tall = MathF.Min((skin.Part == Part.Outfit ? WholeSide : Side * preview.HeadRoom) / preview.Span, image.Size.X / image.Size.Y);
            var half = Vector2.Min(new Vector2(tall * image.Size.Y / image.Size.X, tall), Vector2.One) / 2 * image.Uv;
            var canvas = Plugin.Textures.CreateDrawListTexture("Jolie-Miroir : photo");
            canvas.Size = size;
            canvas.ClearColor = new Vector4(0.12f, 0.09f, 0.2f, 1);
            var list = ImGui.ImDrawList(ImGui.GetDrawListSharedData());
            list._ResetForNewFrame();
            list.PushClipRect(Vector2.Zero, size);
            list.AddImage(image.Image, Vector2.Zero, size, image.Uv / 2 - half, image.Uv / 2 + half);
            list.PopClipRect();
            canvas.Draw(list, Vector2.Zero, Vector2.One);

            var name = Guid.NewGuid().ToString("N") + ".png";
            Directory.CreateDirectory(Path.GetDirectoryName(PhotoPath(name))!);
            var owner = OwnId();
            _ = Write();

            async Task Write()
            {
                var fine = false;
                try
                {
                    await Plugin.Readback.SaveToFileAsync(canvas, Png, PhotoPath(name), leaveWrapOpen: true);
                    fine = true;
                }
                catch (Exception e) { Plugin.Log.Error(e, "Photo du skin non enregistrée"); }

                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    canvas.Dispose();
                    list.Destroy();
                    if (!fine) return;
                    skin.Photo = name;
                    if (skin.Of.Length > 0)
                    {
                        // La nouvelle photo de « Moi » remplace l'ancienne.
                        var mine = skin.Part == Part.Look ? config.SelfFaces : config.Selves;
                        if (mine.GetValueOrDefault(owner) is { } old) DropPhoto(old);
                        mine[owner] = skin;
                        Plugin.PluginInterface.SavePluginConfig(config);
                    }
                    else if (config.Skins.Contains(skin)) Plugin.PluginInterface.SavePluginConfig(config);
                    else DropPhoto(skin); // supprimé ou remplacé entre-temps
                });
            }
        }
        catch (Exception e) { Plugin.Log.Error(e, "Photo du skin impossible"); }
    }

    private static unsafe ulong OwnId() => PlayerState.Instance()->ContentId;

    internal static void DropPhoto(SavedSkin skin)
    {
        if (skin.Photo.Length == 0) return;
        try { File.Delete(PhotoPath(skin.Photo)); }
        catch (Exception e) { Plugin.Log.Information($"Photo non effacée : {e.GetType().Name}"); }
        skin.Photo = string.Empty;
    }

    // Vignette d'un skin : sa photo, ou en attendant le visage du jeu, ou l'image du haut pour une tenue.
    public ImTextureID? Thumb(SavedSkin skin)
    {
        if (skin.Photo.Length > 0 && Plugin.Textures.GetFromFileAbsolute(PhotoPath(skin.Photo)).GetWrapOrDefault() is { } photo) return photo.Handle;
        var icon = skin.Part != Part.Outfit ? FaceIcon(skin.Look)
            : skin.Outfit.Gear.GetValueOrDefault(1)?.Item is { } top && items()?.ById.GetValueOrDefault(top) is { } gear ? gear.Icon : ItemBook.EmptyIcons[1];
        return icon != 0 && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture) ? texture.GetWrapOrDefault()?.Handle : null;
    }
}
