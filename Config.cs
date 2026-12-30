using Dalamud.Configuration;

namespace JolieMiroir;

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Version 2 : chaque skin d'avant donne aussi son modèle et sa tenue, une seule fois. true : à enregistrer.
    public bool Upgrade()
    {
        if (Version >= 3) return false;
        if (Version < 2) foreach (var skin in Skins.Where(s => s.Part == Part.Both).ToList()) Skins.AddRange([skin.Only(Part.Look), skin.Only(Part.Outfit)]);
        Version = 3;
        // Version 3 : la case des ombrelles et des ailes devient celle des lunettes ; ce qu'elle contenait ne veut plus rien dire.
        foreach (var outfit in Skins.Select(s => s.Outfit).Append(DraftOutfit)) outfit.Gear.Remove(ItemBook.Face);
        return true;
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
    public Dictionary<ulong, SavedSkin> Selves { get; set; } = new(); // photo de la vraie tête de chaque personnage, pour « Moi »
    public Dictionary<ulong, SavedSkin> SelfFaces { get; set; } = new(); // la même sans coiffe, pour « Moi » dans les modèles
    // Panneau des skins, et son bouton à côté de la fleur : 0 à gauche, 1 à droite, 2 au-dessus, 3 en dessous.
    public bool SkinPanel { get; set; }
    public Part PanelList { get; set; } // liste ouverte dans le panneau
    public bool ShowSkinButton { get; set; } = true;
    public int SkinButtonSide { get; set; }
}

// Ce qu'un enregistrement remet : un skin, tout ; un modèle, l'apparence et la voix ; une tenue, les vêtements et les armes.
// C'est aussi le numéro de sa liste.
public enum Part { Both, Look, Outfit }

// Skin enregistré : l'apparence (26 octets) et la tenue. Ce que Part laisse de côté ne sert qu'à sa photo.
[Serializable]
public sealed class SavedSkin
{
    public string Name { get; set; } = string.Empty;
    public Part Part { get; set; }

    // Le modèle seul (photo sans coiffe) ou la tenue seule (l'apparence du moment sert de mannequin), indépendant de l'original.
    public SavedSkin Only(Part part) => new()
    {
        Name = Name, Part = part, Look = Look.ToArray(),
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
