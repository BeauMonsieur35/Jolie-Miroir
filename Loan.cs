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

    // Jamais en plein combat, ni pendant un chargement ou une cinématique : dès que possible.
    private void KeepLoan()
    {
        if (Loan is { } loan && DateTime.UtcNow >= loan.Until && !Plugin.Condition[ConditionFlag.InCombat]) GiveBack();
    }
}
