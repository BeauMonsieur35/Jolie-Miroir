using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Ce qui vient de changer : chacun a son effet.
// Copy : une copie de la cible, à la mise comme au retour.
public enum Change { Skin, Look, Outfit, Arm, Copy }

// Son de l'explosion colorée : le nôtre (Boom), le petit son <se.1> du jeu, ou aucun.
public enum Noise { Boom, Chat, None }

// Effet de transformation : un effet visuel du jeu, joué sur son propre personnage et sur cet écran seulement.
public sealed unsafe class Sparkle
{
    // Tous s'arrêtent d'eux-mêmes (durées relevées dans les fichiers du jeu).
    public static readonly (string Name, string File)[] All =
    {
        ("Transformation de Mog", "mog_transform0f"), ("Changement de classe", "classchng_sp1t"), ("Passage de niveau", "levelup1f"),
        ("Paillettes", "itm_kira_01f"), ("Étoiles", "itm_star_g0f"), ("Fleurs de cerisier", "itm_skhana0f"), ("Fleurs de prunier", "itm_umhana0f"),
        ("Explosion colorée", Burst.File), // dessinée par nous
    };

    // Un effet encore en accéléré reprend sa vitesse tout de suite.
    public void Settle()
    {
        if (rushed == 0) return;
        EnterCriticalSection(guard);
        try { if (Alive(rushed) && *(nint*)(rushed + 0x1B8) is var body and not 0) setSpeed(body, 1); }
        finally { LeaveCriticalSection(guard); }
        rushed = 0;
    }

    // Mog : un peu plus petit que dans le jeu.
    private static float SizeOf(string file) => file == "mog_transform0f" ? 0.55f : 1;

    // Secondes d'attente au début du fichier : 24 images sur 30 pour le passage de niveau. Elles passent en accéléré, puis l'effet reprend sa vitesse.
    private static float WaitOf(string file) => file == "levelup1f" ? 0.8f : 0;
    private const float Rush = 8;

    private readonly delegate* unmanaged<nint, float, void> setSpeed;
    private readonly nint guard, living; // liste des effets en cours, tenue par le jeu, et son verrou
    private nint rushed; // effet dont l'attente est en train de passer
    private float left, speed;
    private DateTime rushedAt;

    [DllImport("kernel32")] private static extern void EnterCriticalSection(nint section);
    [DllImport("kernel32")] private static extern void LeaveCriticalSection(nint section);

    // chemin, lanceur, cible, vitesse (négative : celle du jeu), puis trois options laissées à zéro, comme le fait le jeu.
    private readonly delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint> create;

    public Burst Burst { get; }

    public Sparkle(Config config)
    {
        Burst = new Burst(config);
        if (Plugin.Scanner.TryScanText("40 53 55 56 57 48 81 EC ?? ?? ?? ?? 0F 29 B4 24 ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 0F B6 AC 24 ?? ?? ?? ?? 0F 28 F3 49 8B F8", out var found))
            create = (delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint>)found;
        else Plugin.Log.Warning("Effet de transformation introuvable dans cette version du jeu");

        if (Plugin.Scanner.TryScanText("48 89 5C 24 08 57 48 83 EC 30 48 8B 59 60 0F 29 74 24 20 48 8B FB 0F 28 F1 48 C1 EF 20 F3 0F 11 71 70", out var change)
            && Plugin.Scanner.TryScanText("48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 40 48 8D 05 ?? ?? ?? ?? 48 8B D9 48 89 01 48 8D 41 10 B9 03 00 00 00", out var birth)
            && Target(birth + 0x7D, 0x8D, 0x0D) is var section and not 0 && Target(birth + 0xD3, 0x8B, 0x3D) is var list and not 0)
        {
            setSpeed = (delegate* unmanaged<nint, float, void>)change;
            (guard, living) = (section, list);
        }
        else Plugin.Log.Warning("Vitesse des effets introuvable : l'attente du début est gardée");
    }

    // Adresse visée par l'instruction, si c'est bien celle attendue ; sinon 0.
    private static nint Target(nint at, byte code, byte into)
    {
        var bytes = (byte*)at;
        return bytes[0] == 0x48 && bytes[1] == code && bytes[2] == into ? at + 7 + *(int*)(at + 3) : 0;
    }

    // L'effet existe encore : il est dans la liste du jeu (un arbre trié par adresse).
    private bool Alive(nint effect)
    {
        var head = *(nint*)living;
        if (head == 0) return false;
        var node = *(nint*)(head + 8);
        for (var i = 0; i < 64 && *(byte*)(node + 0x19) == 0; i++)
        {
            var key = *(nuint*)(node + 0x20);
            if (key == (nuint)effect) return true;
            node = *(nint*)(key < (nuint)effect ? node + 0x10 : node);
        }

        return false;
    }

    // À chaque image : compte l'attente déjà passée, et rend sa vitesse à l'effet dès qu'elle est finie.
    public void Tick(Dalamud.Plugin.Services.IFramework framework)
    {
        if (rushed == 0) return;
        EnterCriticalSection(guard);
        try
        {
            var body = Alive(rushed) ? *(nint*)(rushed + 0x1B8) : 0;
            if (body == 0) { rushed = 0; return; }
            var late = (DateTime.UtcNow - rushedAt).TotalSeconds > 3;
            if (*(int*)(body + 0x60) == 0 && !late) return; // fichier pas encore chargé : rien n'a commencé
            var frame = Math.Clamp((float)framework.UpdateDelta.TotalSeconds, 0.001f, 0.1f);
            left -= speed * frame;
            var next = late || left < 0.02f ? 1 : Math.Clamp(left / frame, 1, Rush); // la dernière image ne dépasse pas
            if (next != speed) setSpeed(body, speed = next);
            if (next == 1) rushed = 0;
        }
        finally { LeaveCriticalSection(guard); }
    }

    // À appeler sur le fil du jeu, une fois le personnage dessiné.
    // file : un des noms de All ; vide ou inconnu : aucun effet.
    public void Play(string file)
    {
        if (file == Burst.File) { Burst.Start(); return; }
        if (!All.Any(e => e.File == file)) return;
        var player = Control.GetLocalPlayer();
        if (create == null || player == null || player->DrawObject == null) return;
        var path = $"vfx/common/eff/{file}.avfx";
        if (!Plugin.DataManager.FileExists(path)) { Plugin.Log.Warning($"Effet absent du jeu : {path}"); return; }
        Settle();
        var wait = setSpeed == null ? 0 : WaitOf(file);
        nint made;
        fixed (byte* text = Encoding.ASCII.GetBytes(path + "\0")) made = create(text, (nint)player, (nint)player, wait > 0 ? Rush : -1, 0, 0, 0);
        if (made != 0 && wait > 0) (rushed, left, speed, rushedAt) = (made, wait, Rush, DateTime.UtcNow);
        var size = SizeOf(file);
        if (made == 0 || size == 1) return;
        // Sa place par rapport au personnage : une matrice 4 x 4, neutre au départ, que le jeu relit à chaque image.
        var place = (float*)(made + 0x10);
        if (place[0] != 1 || place[5] != 1 || place[10] != 1) { Plugin.Log.Warning("Taille de l'effet laissée telle quelle : réglage inattendu"); return; }
        place[0] = place[5] = place[10] = size;
    }
}
