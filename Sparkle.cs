using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Ce qui vient de changer : chacun a son effet.
public enum Change { Skin, Look, Outfit, Arm }

// Effet de transformation : un effet visuel du jeu, joué sur son propre personnage et sur cet écran seulement.
public sealed unsafe class Sparkle
{
    // Tous s'arrêtent d'eux-mêmes (durées relevées dans les fichiers du jeu).
    public static readonly (string Name, string File)[] All =
    {
        ("Transformation de Mog", "mog_transform0f"), ("Changement de classe", "classchng_sp1t"), ("Passage de niveau", "levelup1f"),
        ("Paillettes", "itm_kira_01f"), ("Étoiles", "itm_star_g0f"), ("Fleurs de cerisier", "itm_skhana0f"), ("Fleurs de prunier", "itm_umhana0f"),
    };

    // Mog : un peu plus petit que dans le jeu.
    private static float SizeOf(string file) => file == "mog_transform0f" ? 0.75f : 1;

    // Passage de niveau : il ne commence qu'au bout de 0,8 s à la vitesse normale. Négative : celle du jeu.
    private static float SpeedOf(string file) => file == "levelup1f" ? 2 : -1;

    // chemin, lanceur, cible, vitesse (négative : celle du jeu), puis trois options laissées à zéro, comme le fait le jeu.
    private readonly delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint> create;

    public bool Ready => create != null;

    public Sparkle()
    {
        if (Plugin.Scanner.TryScanText("40 53 55 56 57 48 81 EC ?? ?? ?? ?? 0F 29 B4 24 ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 0F B6 AC 24 ?? ?? ?? ?? 0F 28 F3 49 8B F8", out var found))
            create = (delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint>)found;
        else Plugin.Log.Warning("Effet de transformation introuvable dans cette version du jeu");
    }

    // À appeler sur le fil du jeu, une fois le personnage dessiné.
    // file : un des noms de All ; vide ou inconnu : aucun effet.
    public void Play(string file)
    {
        if (!All.Any(e => e.File == file)) return;
        var player = Control.GetLocalPlayer();
        if (create == null || player == null || player->DrawObject == null) return;
        var path = $"vfx/common/eff/{file}.avfx";
        if (!Plugin.DataManager.FileExists(path)) { Plugin.Log.Warning($"Effet absent du jeu : {path}"); return; }
        nint made;
        fixed (byte* text = Encoding.ASCII.GetBytes(path + "\0")) made = create(text, (nint)player, (nint)player, SpeedOf(file), 0, 0, 0);
        var size = SizeOf(file);
        if (made == 0 || size == 1) return;
        // Sa place par rapport au personnage : une matrice 4 x 4, neutre au départ, que le jeu relit à chaque image.
        var place = (float*)(made + 0x10);
        if (place[0] != 1 || place[5] != 1 || place[10] != 1) { Plugin.Log.Warning("Taille de l'effet laissée telle quelle : réglage inattendu"); return; }
        place[0] = place[5] = place[10] = size;
    }
}
