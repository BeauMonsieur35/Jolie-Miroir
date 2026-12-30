using Dalamud.Game.ClientState.Conditions;

namespace JolieMiroir;

// D'où vient le skin porté : choisit son icône.
public enum Origin { Skin, Surprise, Copy }

// Copie ou surprise mise pour un temps : à la fin, ce qui était porté avant revient tout seul.
public sealed partial class Disguise
{
    // Back : ce qui revient (null : le vrai personnage). Kind : pour l'effet, au retour comme à l'aller.
    public (Skin? Back, DateTime Until, Change? Kind)? Loan { get; private set; }
    public Origin From { get; private set; }
    private Origin fromBack; // celle du skin qui revient
    public Action<Skin?, Skin?>? Returned { get; set; } // la copie, et ce qui l'a remplacée

    // Pas retenue pour la reconnexion : c'est le skin d'avant qui se remettrait.
    public void Lend(Skin? skin, int minutes, Change? change = Change.Copy)
    {
        var back = Loan is { } running ? running.Back : Wanted; // une copie après l'autre : toujours le skin d'origine
        var origin = Loan != null ? fromBack : From;
        Set(skin, change, auto: true, from: change == Change.Copy ? Origin.Copy : Origin.Surprise);
        if (skin != null && ReferenceEquals(Wanted, skin)) (Loan, fromBack) = ((back, DateTime.UtcNow.AddMinutes(minutes), change), origin);
    }

    public void GiveBack()
    {
        if (Loan is not { } loan || Blocked(loan.Back?.Look) != null) return;
        var copy = Wanted;
        Set(loan.Back, loan.Kind, auto: true, from: fromBack); // met aussi fin au délai
        Returned?.Invoke(copy, loan.Back);
    }

    private Dictionary<uint, Piece> arms = new(); // armes choisies à la main, par type : gardées quand une surprise ou une copie s'en va

    // Avant chaque changement. Mettre une surprise ou une copie ne touche pas aux armes choisies ; en changer pendant ce temps, si.
    private void KeepArms(Skin? skin, Change? change, Origin from)
    {
        if (change != Change.Arm)
        {
            if (from == Origin.Skin) arms = Armory(skin);
            else if (From == Origin.Skin) arms = Armory(Wanted);
            return;
        }

        var (old, now) = (Armory(Wanted), Armory(skin));
        foreach (var kind in old.Keys.Union(now.Keys).Where(k => !now.TryGetValue(k, out var piece) || !piece.Same(old.GetValueOrDefault(k))).ToList())
        {
            Put(arms, kind);
            if (Loan is not { } loan) continue;
            var outfit = loan.Back?.Outfit.Copy() ?? new Outfit();
            Put(outfit.Weapons, kind);
            Loan = loan with { Back = Dressed(loan.Back?.Look, outfit, loan.Back?.Voice ?? 0) };
        }

        void Put(Dictionary<uint, Piece> to, uint kind)
        {
            if (now.TryGetValue(kind, out var piece)) to[kind] = piece.Copy();
            else to.Remove(kind);
        }

        static Dictionary<uint, Piece> Armory(Skin? worn) => worn?.Outfit.Copy().Weapons ?? new();
    }

    // null : plus rien de différent du vrai personnage.
    private Skin? Dressed(Look? look, Outfit outfit, byte voice) =>
        (look ?? OwnLook) is not { } shown || (voice == 0 && outfit.IsEmpty() && shown.Equals(OwnLook)) ? null : new Skin(shown, outfit, voice);

    // Clic droit sur l'icône. Une surprise ou une copie s'en va, l'arme choisie reste ; un skin s'en va avec son arme.
    public void Remove()
    {
        if (Loan != null) { GiveBack(); return; }
        if (From == Origin.Skin) { Set(null); return; }
        var (copy, next) = (Wanted, Dressed(null, new Outfit { Weapons = arms }.Copy(), 0));
        Set(next);
        if (ReferenceEquals(Wanted, next)) Returned?.Invoke(copy, next);
    }

    // Jamais en plein combat, ni pendant un chargement ou une cinématique : dès que possible.
    private void KeepLoan()
    {
        if (Loan is { } loan && DateTime.UtcNow >= loan.Until && !Plugin.Condition[ConditionFlag.InCombat]) GiveBack();
    }
}
