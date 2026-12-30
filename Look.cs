using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace JolieMiroir;

// Apparence voulue : la race se déduit du clan (deux clans par race, dans l'ordre du jeu).
public readonly record struct Look(byte Tribe, byte Sex)
{
    public byte Race => (byte)((Tribe + 1) / 2);

    public bool Valid => Tribe is >= 1 and <= 16 && Sex <= 1;

    // Traits remis à des valeurs qui existent pour toutes les races ; taille et couleurs du vrai personnage gardées.
    public CustomizeData On(CustomizeData real)
    {
        // Sa propre race : rien à remplacer, on garde son vrai visage.
        if (real.Tribe == Tribe && real.Sex == Sex) return real;
        var look = real;
        look.Race = Race;
        look.Tribe = Tribe;
        look.Sex = Sex;
        look.BodyType = 1;
        look.Face = Race == 7 ? (byte)5 : (byte)1; // Hrothgar : visages numérotés de 5 à 8 (règle reprise de Glamourer)
        look.Hairstyle = 1;
        for (var i = 1; i <= 7; i++) Feature(ref look, i);
        look.LegacyTattoo = false;
        look.Eyebrows = 0;
        look.EyeShape = 0;
        look.Nose = 0;
        look.Jaw = 0;
        look.Mouth = 0;
        look.FacePaint = 0;
        look.TailShape = Race is 1 or 5 ? (byte)0 : (byte)1; // queue ou oreilles ; rien pour les Hyurs et les Roegadyns
        if (Race == 7) look.LipColorFurPattern = 1; // motif du pelage
        return look;
    }

    private static void Feature(ref CustomizeData look, int i)
    {
        switch (i)
        {
            case 1: look.FacialFeature1 = false; break;
            case 2: look.FacialFeature2 = false; break;
            case 3: look.FacialFeature3 = false; break;
            case 4: look.FacialFeature4 = false; break;
            case 5: look.FacialFeature5 = false; break;
            case 6: look.FacialFeature6 = false; break;
            case 7: look.FacialFeature7 = false; break;
        }
    }
}
