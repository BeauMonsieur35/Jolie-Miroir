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
}
