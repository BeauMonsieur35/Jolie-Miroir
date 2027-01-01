using Dalamud.Configuration;

namespace JolieMiroir;

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public const int Latest = 10;
    public int Version { get; set; } = 1;

    // Version 2 : chaque skin d'avant donne aussi son modèle et sa tenue, une seule fois. true : à enregistrer.
    public bool Upgrade()
    {
        if (Version >= Latest) return false;
        if (Version < 2) foreach (var skin in Skins.Where(s => s.Part == Part.Both).ToList()) Skins.AddRange([skin.Only(Part.Look), skin.Only(Part.Outfit)]);
        // Version 3 : la case des ombrelles et des ailes devient celle des lunettes ; ce qu'elle contenait ne veut plus rien dire.
        if (Version < 3) foreach (var outfit in Skins.Select(s => s.Outfit).Append(DraftOutfit)) outfit.Gear.Remove(ItemBook.Face);
        if (Version < 4) LinkOld();
        if (Version < 6) SurpriseMix |= Blend.Arm; // version 6 : l'arme se mélange aussi. Versions 5 et 7 : seulement des photos à refaire (voir Plugin)
        if (Version < 8) SortNpcs();
        // Version 9 : l'effet « Étoiles » (le cinquième) n'existe plus ; les paillettes le remplacent.
        if (Version < 9)
        {
            foreach (var change in Effects.Where(e => e.Value == "itm_star_g0f").Select(e => e.Key).ToList()) Effects[change] = "itm_kira_01f";
            if (SparkleKind >= 4) SparkleKind--;
        }

        // Version 10 : la métamorphose et le maléfice ont chacun leurs réglages.
        if (Version < 10) Morph = new() { Button = ShowBeastButton, Panel = ShowBeastPanel, Minutes = BeastMinutes, Wait = BeastWait, Until = BeastUntil };
        Version = Latest;
        return true;
    }

    // Version 8 : les PNJ déjà copiés passent dans leur liste ; leur personnage et leur tenue restent où ils sont, à part.
    // Un objet connu, gardé avec son modèle exact, ne vient que d'un PNJ.
    private void SortNpcs()
    {
        foreach (var outfit in Skins.Where(s => s.Part == Part.Both).Concat(Worn.Values).Select(s => s.Outfit).Append(DraftOutfit))
            outfit.Npc = outfit.Gear.Values.Any(p => p is { Model: not null, Item: not null });
        foreach (var skin in Skins.Where(s => s.Part == Part.Both && s.Outfit.Npc).ToList())
        {
            foreach (var half in Skins.Where(s => s != skin && s.With(skin))) half.Group = string.Empty;
            skin.Part = Part.Npc;
        }
    }

    // Version 4 : chaque skin est relié à son personnage et à sa tenue. On les retrouve par leur nom, sinon par leur contenu.
    private void LinkOld()
    {
        var skins = Skins.Where(s => s.Part == Part.Both && s.Group.Length == 0).ToList();
        foreach (var skin in skins) skin.Group = Guid.NewGuid().ToString("N");
        foreach (var byName in new[] { true, false })
            foreach (var skin in skins)
                foreach (var part in new[] { Part.Look, Part.Outfit })
                {
                    if (Skins.Exists(s => s.Part == part && s.Group == skin.Group)) continue;
                    var right = skin.Only(part);
                    var free = Skins.Where(s => s.Part == part && s.Group.Length == 0).ToList();
                    if ((byName ? free.Where(s => s.Name == skin.Name).OrderByDescending(right.Same).FirstOrDefault() : free.Find(right.Same)) is { } half)
                    {
                        if (right.Same(half)) (half.Group, half.Name) = (skin.Group, skin.Name);
                        else
                        {
                            // Le skin a changé depuis : son contenu l'emporte, l'ancien reste à part.
                            Skins.Insert(Skins.IndexOf(half), right);
                            half.Name += " (avant)";
                        }
                    }
                    else if (!byName) Skins.Add(right);
                }
    }

    // Enregistre un skin, avec son personnage et sa tenue ; ou un personnage ou une tenue seuls.
    public void Add(SavedSkin made)
    {
        Skins.Add(made);
        if (made.Part is Part.Both or Part.Npc) made.Group = Guid.NewGuid().ToString("N");
        if (made.Part != Part.Both) return;
        Skins.AddRange([made.Only(Part.Look), made.Only(Part.Outfit)]);
    }

    // Met made à la place de old, et la même chose dans ce qui lui est relié. Rend ceux qui ne servent plus.
    public List<SavedSkin> Replace(SavedSkin old, SavedSkin made)
    {
        var gone = new List<SavedSkin>();
        for (var i = 0; i < Skins.Count; i++)
        {
            var one = Skins[i];
            if (!one.With(old)) continue;
            // Une tenue ne dit rien du personnage, et un personnage rien de la tenue.
            if (old.Part == Part.Outfit && one.Part == Part.Look) continue;
            var look = old.Part == Part.Outfit && one.Group.Length > 0 ? one : made;
            var next = new SavedSkin
            {
                Name = one.Name, Group = one.Group, Look = look.Look.ToArray(), Voice = look.Voice,
                Outfit = (old.Part == Part.Look ? one : made).Outfit.Copy(),
            };
            Skins[i] = one.Part == Part.Both ? next : next.Only(one.Part);
            gone.Add(one);
        }

        return gone;
    }

    // Les PNJ, chacun avec toutes ses tenues.
    public List<List<SavedSkin>> Npcs() => Skins.Where(s => s.Part == Part.Npc && JolieMiroir.Look.Check(s.Look)).GroupBy(s => s.Who()).Select(g => g.ToList()).ToList();
    public bool NpcEras { get; set; } // les PNJ copiés avant la 0.1.36 ont reçu leur extension
    public bool NpcSizes { get; set; } // ceux copiés avant la 0.1.37 ont reçu leur taille

    public void Rename(SavedSkin skin, string name)
    {
        foreach (var one in Skins.Where(s => s.With(skin)).ToList()) one.Name = name;
    }

    // Bouton fixé à la mini-carte : taille et décalage (depuis son coin bas droit), à l'échelle de la carte.
    public bool ShowButton { get; set; } = true;
    public int ButtonSize { get; set; } = 28;
    public int ButtonX { get; set; }
    public int ButtonY { get; set; }
    // Apparence en préparation dans la fenêtre (26 octets) ; jamais appliquée toute seule.
    public byte[]? Draft { get; set; }
    public Outfit DraftOutfit { get; set; } = new();
    public byte DraftVoice { get; set; } // 0 : la vraie
    public int ListenVolume { get; set; } = 70; // écoute des voix dans la fenêtre, en %
    public Dictionary<byte, byte[]> Mixes { get; set; } = new(); // maquillages réunis, par numéro donné au jeu
    public HashSet<uint> Favorites { get; set; } = new(); // objets marqués d'une étoile
    public List<SavedSkin> Skins { get; set; } = new();
    public Dictionary<ulong, SavedSkin> Worn { get; set; } = new(); // mis à la main par chaque personnage, à remettre à la reconnexion
    public Dictionary<ulong, SavedSkin> Selves { get; set; } = new(); // photo de la vraie tête de chaque personnage, pour « Moi »
    public Dictionary<ulong, SavedSkin> SelfFaces { get; set; } = new(); // la même sans coiffe, pour « Moi » dans les modèles
    // Panneau des skins, et son bouton à côté de la fleur : 0 à gauche, 1 à droite, 2 au-dessus, 3 en dessous.
    public bool SkinPanel { get; set; }
    public Part PanelList { get; set; } // liste ouverte dans le panneau
    public bool PanelArms { get; set; } // ou celle des armes favorites
    public bool ShowSkinButton { get; set; } = true;
    public int SkinButtonSide { get; set; }
    public bool ShowDieButton { get; set; } = true; // le dé, à la suite sur la mini-carte
    public bool ShowCoinButton { get; set; } = true; // la pièce, à la suite du dé
    public bool ShowCoinPanel { get; set; } = true; // son cadre dans le panneau des skins
    // Pièce aux mille facettes.
    public bool CoinMine { get; set; } // parmi les PNJ enregistrés ; sinon des personnages importants du jeu
    public int CoinUntil { get; set; } = 5; // dernière extension permise (rang dans NpcPast.Eras)
    public int CoinMinutes { get; set; } = 60;
    public int CoinWait { get; set; } // secondes entre deux lancers ; 0 : aucune attente
    public bool CoinToss { get; set; } = true; // la pièce s'envole et explose avant le changement
    public SpellSettings Morph { get; set; } = new(); // métamorphose
    public SpellSettings Hex { get; set; } = new(); // maléfice
    // Réglages de la métamorphose avant la version 10 : relus une seule fois.
    public bool ShowBeastButton { get; set; } = true;
    public bool ShowBeastPanel { get; set; } = true;
    public int BeastMinutes { get; set; } = 30;
    public int BeastWait { get; set; }
    public int BeastUntil { get; set; } = 5;
    public HashSet<string> BeastsOff { get; set; } = new(); // créatures éteintes
    public bool SheetLabel { get; set; } = true; // « Métamorphosé ! » dans la fenêtre Personnage
    public bool ShowTimer { get; set; } = true; // skin en cours : temps restant, ou infini
    public System.Numerics.Vector2? TimerSpot { get; set; } // nulle : placée au premier affichage, à la suite des effets divers du jeu
    public int TimerSize { get; set; } // largeur ; 0 : celle des effets du jeu, au premier affichage
    public bool TimerLocked { get; set; }
    public int TimerWhen { get; set; } // 0 toujours, 1 en combat, 2 hors combat
    public Dictionary<ulong, Origin> WornFrom { get; set; } = new(); // surprise ou copie sans durée, par personnage : pour l'icône à la reconnexion
    public bool FrameScenes { get; set; } // essai : cinématiques cadrées pour la race du skin
    public bool SheetSkin { get; set; } = true; // cette fenêtre montre le skin ; faux : le vrai personnage
    public int CopyMinutes { get; set; } = 15; // durée d'une copie de la cible, avant le retour au skin d'avant ; 0 : sans limite
    public Dictionary<Part, int> ListMinutes { get; set; } = new(); // durée de ce qu'on met depuis chaque liste du panneau ; absente ou 0 : sans limite
    public int ArmMinutes { get; set; } // la même, pour les armes favorites
    public bool ShowSurpriseButton { get; set; } = true; // en bas à droite du panneau des skins
    // Skins mis tout seuls : numéro du skin (son Group), « moi », ou vide pour ne rien changer.
    public bool AutoSkins { get; set; }
    public Dictionary<uint, string> JobSkins { get; set; } = new();
    public Dictionary<ulong, Dictionary<string, string>> SetSkins { get; set; } = new(); // par personnage, puis par ensemble d'équipement (voir Gearsets)
    public Dictionary<Moment, string> MomentSkins { get; set; } = new();
    public SavedSkin? SkinOf(string choice) => choice.Length == 0 ? null : Skins.Find(s => s.Part is Part.Both or Part.Npc && s.Group == choice && JolieMiroir.Look.Check(s.Look));
    // Effet joué sur le personnage quand son apparence change.
    public bool Sparkle { get; set; } = true;
    public int SparkleKind { get; set; } // le seul choix d'avant la 0.1.18 : sert tant que rien n'est choisi ci-dessous
    public Dictionary<Change, string> Effects { get; set; } = new(); // fichier de l'effet de chaque changement ; vide : aucun
    public string EffectOf(Change change) => Effects.GetValueOrDefault(change)
        ?? (change == Change.Copy && EffectOf(Change.Skin) is { Length: > 0 } skin ? skin // tant que rien n'est choisi : comme un skin
        : change == Change.Arm ? string.Empty : JolieMiroir.Sparkle.All[Math.Clamp(SparkleKind, 0, JolieMiroir.Sparkle.All.Length - 1)].File);
    // Bouton Surprise.
    public Blend SurpriseMix { get; set; } = Blend.All;
    public int SurpriseMinutes { get; set; } // durée d'une surprise mise en jeu, avant le retour au skin d'avant ; 0 : sans limite
    public int SurpriseWait { get; set; } // secondes entre deux surprises demandées à la main ; 0 : aucune attente
    public bool SurpriseToss { get; set; } = true; // le dé s'envole et explose avant le changement
    public bool SurpriseRoulette { get; set; } // un look au hasard à chaque entrée en instance
    public bool SurpriseLoose { get; set; } // pièces dépareillées
    public bool SurpriseChaos { get; set; } // chaque pièce et chaque teinture tirée à part
}

// Métamorphose ou maléfice.
[Serializable]
public sealed class SpellSettings
{
    public bool Button { get; set; } = true; // sur la mini-carte
    public bool Panel { get; set; } = true; // dans la fenêtre des skins
    public int Minutes { get; set; } = 30;
    public int Wait { get; set; } // secondes ; 0 : aucune attente
    public int Until { get; set; } = 5; // dernière extension permise
}

// Ce qu'un enregistrement remet : un skin, tout ; un personnage, l'apparence et la voix ; une tenue, les vêtements et les armes.
// C'est aussi le numéro de sa liste.
// Npc : un PNJ copié en entier, dans sa propre liste, sans personnage ni tenue à part.
public enum Part { Both, Look, Outfit, Npc }

// Skin enregistré : l'apparence (26 octets) et la tenue. Ce que Part laisse de côté ne sert qu'à sa photo.
[Serializable]
public sealed class SavedSkin
{
    public string Name { get; set; } = string.Empty;
    public Part Part { get; set; }
    public string Group { get; set; } = string.Empty; // le même pour un skin, son personnage et sa tenue ; vide : seul
    public bool With(SavedSkin other) => this == other || Group.Length > 0 && Group == other.Group;

    // PNJ : son nom sans l'extension de sa tenue, et cette extension. « Autre » : tenue d'une seule scène.
    public string Who() => Dated.Match(Name) is { Success: true } m ? m.Groups[1].Value : Name;
    public string Version() => Dated.Match(Name) is { Success: true } m ? m.Groups[2].Value + m.Groups[3].Value : "Autre";
    private static readonly System.Text.RegularExpressions.Regex Dated = new(@"^(.*?) \((ARR|HW|SB|ShB|EW|DT|Autre)\)( \d+)?$");

    // Le personnage seul (photo sans coiffe) ou la tenue seule (l'apparence du moment sert de mannequin), relié à l'original.
    public SavedSkin Only(Part part) => new()
    {
        Name = Name, Part = part, Group = Group, Look = Look.ToArray(),
        Outfit = part == Part.Look ? BareHead() : Outfit.Copy(),
        Voice = part == Part.Outfit ? (byte)0 : Voice,
    };

    // Remet exactement la même chose : inutile de l'enregistrer deux fois. Le nom ne compte pas.
    public bool Same(SavedSkin other) => Part == other.Part
        && (Part == Part.Outfit || Voice == other.Voice && Look.AsSpan().SequenceEqual(other.Look))
        && (Part == Part.Look || Outfit.Same(other.Outfit));

    // Ni coiffe ni lunettes : on voit le visage.
    public static Outfit BareHead() => new() { Gear = { [0] = new Piece { Item = 0 }, [ItemBook.Face] = new Piece { Item = 0 } } };

    public byte[] Look { get; set; } = [];
    public Outfit Outfit { get; set; } = new();
    public byte Voice { get; set; } // 0 : la vraie
    public string Photo { get; set; } = string.Empty; // fichier de sa vignette ; vide : à prendre
    public string Of { get; set; } = string.Empty; // « Moi » seulement : ce que portait le personnage sur la photo
}
