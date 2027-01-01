using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Cadenas d'un personnage : ce qui est fermé, et ce qui était porté à ce moment-là. Rien ne le change plus, sauf la surprise et la pièce.
[Serializable]
public sealed class Locks
{
    public bool Look { get; set; }
    public bool Outfit { get; set; }
    public bool Arms { get; set; }
    public byte[] Face { get; set; } = []; // vide : le vrai personnage
    public byte Voice { get; set; }
    public Outfit Clothes { get; set; } = new();
    public Dictionary<uint, Piece> Weapons { get; set; } = new();
    public bool? ArmHidden { get; set; }

    public bool Any() => Look || Outfit || Arms;
}

public sealed unsafe partial class Disguise
{
    public Locks? Locks => Control.GetLocalPlayer() is var player && player != null && config.Locks.TryGetValue(player->ContentId, out var locks) && locks.Any() ? locks : null;

    // Ferme ou ouvre des cadenas. En fermer un garde ce qui est porté en ce moment.
    public void Lock(bool look, bool outfit, bool weapons, bool on)
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->ContentId == 0) return;
        if (!config.Locks.TryGetValue(player->ContentId, out var locks)) config.Locks[player->ContentId] = locks = new Locks();
        // Pendant une surprise ou une pièce, si un cadenas est déjà fermé : on garde l'apparence qui va revenir, sans mélanger les deux.
        var shown = Chance(From) && locks.Any() ? Held(Loan is { } loan ? loan.Back : Dressed(null, new Outfit { Weapons = arms }.Copy(), 0)) : Wanted;
        // Un PNJ se porte en entier : son personnage et sa tenue se verrouillent ensemble.
        if ((look || outfit) && (on ? shown?.Outfit.Npc == true : locks.Clothes.Npc && locks.Look && locks.Outfit)) look = outfit = true;
        var worn = shown?.Outfit.Copy() ?? new Outfit();
        if (on && look && !locks.Look) (locks.Face, locks.Voice) = (shown is { } now && !now.Look.Equals(OwnLook) ? now.Look.Bytes : [], shown?.Voice ?? 0);
        if (on && outfit && !locks.Outfit) locks.Clothes = worn;
        if (on && weapons && !locks.Arms) (locks.Weapons, locks.ArmHidden) = (worn.Copy().Weapons, worn.ArmHidden);
        if (look) locks.Look = on;
        if (outfit) locks.Outfit = on;
        if (weapons) locks.Arms = on;
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    private static bool Chance(Origin from) => from is Origin.Surprise or Origin.Coin;

    // La surprise et la pièce passent outre ; changer d'arme pendant ce temps ne touche pas à leur apparence.
    private bool Free(Change? change, Origin from) => Chance(from) || change == Change.Arm && Chance(From);

    public Skin? Held(Skin? skin, Change? change, Origin from) => Free(change, from) ? skin : Held(skin);

    // Cette apparence, avec ce qui est verrouillé à la place du sien. Rend le même objet si rien ne change.
    public Skin? Held(Skin? skin)
    {
        if (Locks is not { } locks || OwnLook is not { Valid: true } own) return skin;
        var from = skin;
        // Un PNJ se porte en entier ou pas du tout : on garde ce qui est porté.
        if (skin?.Outfit.Npc == true && (locks.Look || locks.Outfit)) from = Chance(From) ? Loan?.Back : Wanted;
        var (look, voice, outfit) = (from?.Look ?? own, from?.Voice ?? (byte)0, from?.Outfit.Copy() ?? new Outfit());
        if (locks.Look) (look, voice) = (Look.Check(locks.Face) ? new Look(locks.Face) : own, locks.Voice);
        if (locks.Outfit)
        {
            var clothes = locks.Clothes.Copy();
            (clothes.Weapons, clothes.Arms, clothes.ArmHidden) = (outfit.Weapons, outfit.Arms, outfit.ArmHidden);
            outfit = clothes;
        }

        if (locks.Arms) (outfit.Weapons, outfit.ArmHidden) = (locks.Weapons.ToDictionary(p => p.Key, p => p.Value.Copy()), locks.ArmHidden);
        var next = Dressed(look, outfit, voice);
        return Auto.Same(skin, next) ? skin : next;
    }

    // Pourquoi cette partie ne peut pas être mise ; null : rien ne l'empêche. npc : un PNJ entier.
    public string? Shut(Part part, bool npc = false)
    {
        if (Locks is not { } locks) return null;
        if (npc || part == Part.Npc) return locks.Look || locks.Outfit ? "Un PNJ se porte en entier : ouvre les cadenas « Personnage » et « Tenue »." : null;
        return part switch
        {
            Part.Look => locks.Look ? "Personnage verrouillé : ouvre son cadenas pour en changer." : null,
            Part.Outfit => locks.Outfit ? "Tenue verrouillée : ouvre son cadenas pour en changer." : null,
            _ => locks.Look && locks.Outfit ? "Personnage et tenue verrouillés : ouvre un cadenas pour en changer." : null,
        };
    }

    // « Retirer » ne changerait rien : tout ce qui est porté est verrouillé.
    public string? Stuck => Locks != null && Wanted != null && Auto.Same(Held(null), Wanted) ? "Ce que tu portes est verrouillé : ouvre d'abord ses cadenas." : null;

    // Le chapeau, la visière et l'arme se masquent toujours : le cadenas suit.
    private void FollowHidden(Skin? skin)
    {
        if (Chance(From) || Locks is not { } locks) return;
        (locks.Clothes.HatHidden, locks.Clothes.VisorUp, locks.ArmHidden) = (skin?.Outfit.HatHidden, skin?.Outfit.VisorUp, skin?.Outfit.ArmHidden);
        Plugin.PluginInterface.SavePluginConfig(config);
    }
}
