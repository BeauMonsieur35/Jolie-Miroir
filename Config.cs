using Dalamud.Configuration;

namespace JolieMiroir;

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;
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
    // Panneau des skins, et son bouton à côté de la fleur : 0 à gauche, 1 à droite, 2 au-dessus, 3 en dessous.
    public bool SkinPanel { get; set; }
    public bool ShowSkinButton { get; set; } = true;
    public int SkinButtonSide { get; set; }
}

// Skin enregistré : l'apparence (26 octets) et la tenue.
[Serializable]
public sealed class SavedSkin
{
    public string Name { get; set; } = string.Empty;
    public byte[] Look { get; set; } = [];
    public Outfit Outfit { get; set; } = new();
    public byte Voice { get; set; } // 0 : la vraie
    public string Photo { get; set; } = string.Empty; // fichier de sa vignette ; vide : à prendre
    public string Of { get; set; } = string.Empty; // « Moi » seulement : ce que portait le personnage sur la photo
}
