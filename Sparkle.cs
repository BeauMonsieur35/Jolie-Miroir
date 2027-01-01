using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Ce qui vient de changer : chacun a son effet.
// Copy : une copie de la cible, à la mise comme au retour.
public enum Change { Skin, Look, Outfit, Arm, Copy }

// Effet de transformation : un effet visuel du jeu, joué sur son propre personnage et sur cet écran seulement.
public sealed unsafe class Sparkle
{
    // Tous s'arrêtent d'eux-mêmes (durées relevées dans les fichiers du jeu). Les sept premiers gardent leur place : les anciens réglages les retrouvent par leur numéro.
    public static readonly (string Name, string File)[] All =
    {
        ("Transformation de Mog", "mog_transform0f"), ("Changement de classe", "classchng_sp1t"), ("Passage de niveau", "levelup1f"),
        ("Paillettes", "itm_kira_01f"), ("Fleurs de cerisier", "itm_skhana0f"), ("Fleurs de prunier", "itm_umhana0f"),
        ("Explosion colorée", Burst.File), // dessinée par nous
        ("Crapaud", "toad_smk1t"), ("Fumée de ninja", "nin_smk01m"), ("Lumière", "ht_light_c0w"), ("Ténèbres", "ht_dark_c0w"), ("Changement de costume", "costumechng_sp1t"),
        ("Résurrection", "anc_gm_raise0f"), ("Plumes d'ange", "itm_hane01f"), ("Flammes de phénix", "u5d1_tori_trans01g"), ("Cristal de job", Crystal),
        ("Pièces d'or", "itm_gold_01f"), ("Diamants", "itm_dia_0h"), ("Gerberas", "itm_gerbera_h0c"), ("Confettis", "itm_kusudama_0c"), ("Feu d'artifice", "hanabi_1c1h"),
    };

    // Moment où chaque effet cache le mieux le personnage, en secondes après son début visible : le changement se fait là.
    // Relevé dans leur calendrier (30 images par seconde) : la fumée est épaisse en 5 images, la lumière de la résurrection éclate à la vingt-deuxième...
    private static float CoverOf(string file) => file switch
    {
        "nin_smk01m" => 0.13f,
        "mog_transform0f" or "toad_smk1t" => 0.17f,
        "levelup1f" => 0.5f,
        "u5d1_tori_trans01g" => 0.6f,
        "anc_gm_raise0f" => 0.8f,
        "itm_gerbera_h0c" => 0.9f,
        "itm_dia_0h" => 1,
        _ => 0.2f,
    };

    // Le cristal a un dessin par job ; les jobs qui n'en ont pas (Vipère, Pictomancien, Mage bleu, artisans) prennent le changement de classe.
    private const string Crystal = "cristal_job";
    private static string CrystalOf(uint job) => job switch
    {
        1 or 19 => "jobst_knig0c", 2 or 20 => "jobst_monk0c", 3 or 21 => "jobst_warr0c", 4 or 22 => "jobst_drag0c", 5 or 23 => "jobst_bard0c",
        6 or 24 => "jobst_whit0c", 7 or 25 => "jobst_blac0c", 26 or 27 => "jobst_summ0c", 28 => "jobst_sava0c", 29 or 30 => "jobst_ninj0c",
        31 => "jobst_machin0f", 32 => "jobst_dark0f", 33 => "jobst_astro0f", 34 => "jobst_sam0f", 35 => "jobst_red0f",
        37 => "jobst_bgb0f", 38 => "jobst_rdc0f", 39 => "jobst_rrp0c", 40 => "jobst_gff0t", _ => "classchng_sp1t",
    };

    // Un effet encore en accéléré reprend sa vitesse tout de suite.
    public void Settle()
    {
        Uncover();
        playing = null;
        if (rushed == 0) return;
        EnterCriticalSection(guard);
        try { if (Alive(rushed) && *(nint*)(rushed + 0x1B8) is var body and not 0) setSpeed(body, 1); }
        finally { LeaveCriticalSection(guard); }
        rushed = 0;
    }

    // Mog : un peu plus petit que dans le jeu.
    private static float SizeOf(string file) => file == "mog_transform0f" ? 0.55f : 1;

    // Secondes d'attente au début du fichier : 24 images sur 30 pour le passage de niveau. Elles passent en accéléré, puis l'effet reprend sa vitesse.
    // Pareil pour les cristaux de job : 17 images.
    private static float WaitOf(string file) => file == "levelup1f" ? 0.8f : file.StartsWith("jobst_", StringComparison.Ordinal) ? 0.55f : 0;
    private const float Rush = 8, Chase = 16; // Chase : effet relancé sur le nouveau personnage, qui rattrape ce qu'on a déjà vu

    // Effet en cours, jusqu'à ce que le changement soit fait.
    private (nint Effect, string File, float Wait)? playing;
    private Action? hide; // à prévenir quand le personnage est caché
    private float seen; // secondes déjà jouées, attente du début comprise
    private DateTime startedAt;

    private void Uncover()
    {
        var then = hide;
        hide = null;
        then?.Invoke();
    }

    private readonly delegate* unmanaged<nint, float, void> setSpeed;
    private readonly nint guard, living; // liste des effets en cours, tenue par le jeu, et son verrou
    private nint rushed; // effet dont l'attente est en train de passer
    private float left, speed, top;
    private DateTime rushedAt;

    [DllImport("kernel32")] private static extern void EnterCriticalSection(nint section);
    [DllImport("kernel32")] private static extern void LeaveCriticalSection(nint section);

    // chemin, lanceur, cible, vitesse (négative : celle du jeu), puis trois options laissées à zéro, comme le fait le jeu.
    private readonly delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint> create;

    public Burst Burst { get; } = new();

    public Sparkle()
    {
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
        Follow((float)framework.UpdateDelta.TotalSeconds);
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
            var next = late || left < 0.02f ? 1 : Math.Clamp(left / frame, 1, top); // la dernière image ne dépasse pas
            if (next != speed) setSpeed(body, speed = next);
            if (next == 1) rushed = 0;
        }
        finally { LeaveCriticalSection(guard); }
    }

    // Compte ce qui a été joué, et prévient quand le personnage est caché.
    private void Follow(float frame)
    {
        if (playing is not { } now) return;
        var late = (DateTime.UtcNow - startedAt).TotalSeconds > 2.5;
        if (Loaded(now.Effect) is not false) seen += Math.Clamp(frame, 0.001f, 0.1f) * (rushed == now.Effect ? speed : 1);
        if (late || seen >= now.Wait + CoverOf(now.File)) Uncover();
        if (late && hide == null && (DateTime.UtcNow - startedAt).TotalSeconds > 8) playing = null; // changement jamais fini
    }

    // false : son fichier n'est pas encore lu, rien ne se voit. null : on ne sait pas, ou il n'existe plus.
    private bool? Loaded(nint effect)
    {
        if (setSpeed == null) return null;
        EnterCriticalSection(guard);
        try { return Alive(effect) && *(nint*)(effect + 0x1B8) is var body and not 0 ? *(int*)(body + 0x60) != 0 : null; }
        finally { LeaveCriticalSection(guard); }
    }

    // Le nouveau personnage est là. Si l'effet est parti avec l'ancien, il reprend là où il en était.
    public void Resume()
    {
        if (playing is not { } now) return;
        (playing, hide) = (null, null);
        var kept = Loaded(now.Effect) != null;
        Plugin.Log.Information($"Effet {now.File} après le changement : {(kept ? "toujours là" : "relancé")}, {seen:0.00} s jouées");
        if (!kept && setSpeed != null && seen < now.Wait + CoverOf(now.File) + 1) Make(now.File, seen, Chase);
    }

    // À appeler sur le fil du jeu. file : un des noms de All ; vide ou inconnu : aucun effet.
    // hidden : appelé quand l'effet cache le personnage. Rend false s'il ne le sera pas : le changement se fait alors tout de suite.
    public bool Play(string file, Action? hidden = null)
    {
        if (file == Burst.File) { Burst.Start(); return false; }
        if (!All.Any(e => e.File == file)) return false;
        var player = Control.GetLocalPlayer();
        if (create == null || player == null || player->DrawObject == null) return false;
        if (file == Crystal) file = CrystalOf(player->ClassJob);
        Settle();
        var wait = WaitOf(file);
        var made = Make(file, wait, Rush);
        if (made == 0 || hidden == null) return false;
        (playing, hide, seen, startedAt) = ((made, file, wait), hidden, 0, DateTime.UtcNow);
        return true;
    }

    // skip : secondes du début à passer en accéléré.
    private nint Make(string file, float skip, float fast)
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->DrawObject == null) return 0;
        var path = $"vfx/common/eff/{file}.avfx";
        if (!Plugin.DataManager.FileExists(path)) { Plugin.Log.Warning($"Effet absent du jeu : {path}"); return 0; }
        var wait = setSpeed == null ? 0 : skip;
        nint made;
        fixed (byte* text = Encoding.ASCII.GetBytes(path + "\0")) made = create(text, (nint)player, (nint)player, wait > 0 ? fast : -1, 0, 0, 0);
        if (made != 0 && wait > 0) (rushed, left, speed, top, rushedAt) = (made, wait, fast, fast, DateTime.UtcNow);
        var size = SizeOf(file);
        if (made == 0 || size == 1) return made;
        // Sa place par rapport au personnage : une matrice 4 x 4, neutre au départ, que le jeu relit à chaque image.
        var place = (float*)(made + 0x10);
        if (place[0] != 1 || place[5] != 1 || place[10] != 1) { Plugin.Log.Warning("Taille de l'effet laissée telle quelle : réglage inattendu"); return made; }
        place[0] = place[5] = place[10] = size;
        return made;
    }
}
