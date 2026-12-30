using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Photo de la tête de chaque skin, prise dans l'aperçu quand la page « Mes skins » est ouverte.
public sealed partial class Window
{
    private const float Side = 0.43f; // côté de la photo, dans l'unité de la caméra : la tête, la coiffure et une coiffe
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
        if (posing != null && (page != SkinPage || !config.Skins.Contains(posing))) StopPose();
        if (posing == null && page == SkinPage && framed == page && config.Skins.Find(s => s.Photo.Length == 0 && !seen.Contains(s) && Look.Check(s.Look)) is { } next)
        {
            (posing, waited, steady) = (next, 0, 0);
            pose = new Skin(new Look(next.Look.ToArray()), next.Outfit.Copy(), next.Voice);
            preview.StartPose();
        }

        return posing == null ? null : pose;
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
            var tall = Side / preview.Span;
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
                    if (config.Skins.Contains(skin)) Plugin.PluginInterface.SavePluginConfig(config);
                    else DropPhoto(skin); // supprimé ou remplacé entre-temps
                });
            }
        }
        catch (Exception e) { Plugin.Log.Error(e, "Photo du skin impossible"); }
    }

    private static void DropPhoto(SavedSkin skin)
    {
        if (skin.Photo.Length == 0) return;
        try { File.Delete(PhotoPath(skin.Photo)); }
        catch (Exception e) { Plugin.Log.Information($"Photo non effacée : {e.GetType().Name}"); }
        skin.Photo = string.Empty;
    }

    // Vignette d'un skin : sa photo, ou le visage du jeu en attendant.
    public ImTextureID? Thumb(SavedSkin skin)
    {
        if (skin.Photo.Length > 0 && Plugin.Textures.GetFromFileAbsolute(PhotoPath(skin.Photo)).GetWrapOrDefault() is { } photo) return photo.Handle;
        return FaceIcon(skin.Look) is var icon and not 0 && Plugin.Textures.TryGetFromGameIcon(new GameIconLookup(icon), out var texture) ? texture.GetWrapOrDefault()?.Handle : null;
    }
}
