using Dalamud.Bindings.ImGui;

namespace JolieMiroir;

// Un sort : la métamorphose (créatures qui ont des animations de combat) ou le maléfice (les autres).
public sealed record Spell(string Title, string Image, string Drawing, string Call, string About, Origin From, bool Calm, SpellSettings Set)
{
    public string Last { get; set; } = string.Empty; // jamais deux fois de suite la même
    public DateTime Cast { get; set; }
    public string? Refusal { get; set; } // pourquoi le dernier essai depuis sa page n'a rien donné
    public float Left => MathF.Max(0, Set.Wait - (float)(DateTime.UtcNow - Cast).TotalSeconds);
}

// Le corps d'une créature au hasard, pour un temps. Se gère comme la pièce.
public sealed partial class Window
{
    private Spell[]? spells;
    public Spell[] Spells => spells ??=
    [
        new("Métamorphose", "sorciere", "Le chapeau", "Me métamorphoser !", "une créature qui sait se battre", Origin.Beast, false, config.Morph),
        new("Maléfice", "malefice", "La fiole", "Me maudire !", "une créature paisible", Origin.Hex, true, config.Hex),
    ];

    // L'extension de chaque créature, d'après sa fiche.
    private static readonly Dictionary<string, string> BeastEras = Beasts.All.ToDictionary(b => b.Name, b => NpcPast.EraOf(b.Id));

    // Rend la raison si c'est impossible. one : celle-là, pour l'essayer, sans temps de recharge.
    public string? Morph(Spell spell, string? one = null)
    {
        if (one == null && spell.Left is > 0 and var left) return spell.Title + " en recharge. " + LeftWords(left) + ".";
        if (toss.Running) return InAir;
        var open = Names(spell).Where(n => !config.BeastsOff.Contains(n)).ToList();
        if (one == null && open.Count == 0) return "Aucune créature permise : rallumes-en dans les réglages.";
        if (one == null && open.Count > 1) open.Remove(spell.Last);
        if (Beasts.Read(one ?? open[Random.Shared.Next(open.Count)]) is not { } beast) return "Créature absente des fiches du jeu.";
        if (disguise.OwnLook is not { Valid: true } own) return "Personnage pas encore chargé.";
        if (disguise.Blocked(own, beast) is { } refused) return refused;
        spell.Last = beast.Name;
        if (one == null) spell.Cast = DateTime.UtcNow;
        // L'arme n'a pas de place dans la main d'une créature : cachée tant qu'elle est rangée.
        var skin = new Skin(own, new Outfit { ArmHidden = true }, 0) { Beast = beast };
        var minutes = Math.Clamp(spell.Set.Minutes, 1, 60);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            disguise.Lend(skin, minutes, Change.Skin, spell.From);
            if (ReferenceEquals(disguise.Wanted, skin)) disguise.CoinFace = beast.Name;
        });
        return null;
    }

    // Ses créatures, sans celles des extensions cachées.
    private static IEnumerable<string> Names(Spell spell) => Beasts.All.Where(b => b.Arms.Length == 0 == spell.Calm && Beasts.Known(BeastEras[b.Name], spell.Set.Until)).Select(b => b.Name);

    public void OpenSpell(Spell spell) => (IsOpen, page) = (true, BeastPage + Array.IndexOf(Spells, spell));

    private void DrawSpell(Spell spell)
    {
        var set = spell.Set;
        if (!ImGui.BeginChild("creatures", ImGui.GetContentRegionAvail(), false, ImGuiWindowFlags.NoScrollWithMouse)) { ImGui.EndChild(); return; }
        var right = Ui.Right;
        Ui.Right = Ui.ScrollRight;
        Ui.Columns();
        Ui.Card(spell.Title, $"Le corps d'une créature au hasard, sur ton écran seulement. Aussi depuis la mini-carte, la fenêtre des skins, ou « /miroir {(spell.Calm ? "malefice" : "metamorphose")} ».");
        var left = spell.Left;
        ImGui.BeginDisabled(left > 0);
        if (BigButton(spell.Call, Ui.Right - ImGui.GetCursorScreenPos().X, true)) spell.Refusal = Morph(spell);
        ImGui.EndDisabled();
        if (left > 0) Ui.Note("En recharge. " + LeftWords(left) + ".");
        else if (spell.Refusal != null) Ui.Note(spell.Refusal);
        Ui.Note(spell.Calm ? "Sans animations de combat : dès qu'un combat commence ou que tu montes sur une monture, ton skin d'avant se remet, puis la créature revient."
            : "Avec des animations de combat, au moins pour certaines armes. Sur une monture, ton skin d'avant se remet, puis la créature revient.");
        Ui.Note("Essai : des animations peuvent rester figées. La créature s'en va pour de bon à l'entrée d'une instance.");
        Ui.EndCard();

        Ui.Card("Durée et recharge", "À la fin, ton skin d'avant revient tout seul, jamais en plein combat.");
        var span = Math.Max(0, Array.IndexOf(CoinSpans, set.Minutes));
        Ui.Row("Durée", "En minutes.");
        if (Ui.Segments(ref span, CoinSpans.Select(s => s.ToString()).ToArray(), 0, "creatureduree")) { set.Minutes = CoinSpans[span]; touched = true; }
        Ui.EndRow();
        var wait = (set.Wait + 59) / 60; // enregistré en secondes
        if (Ui.Number("Recharge##creature", ref wait, 0, 120, "Attente entre deux utilisations, en minutes. 0 : aucune attente.", "%d min")) { set.Wait = wait * 60; touched = true; }
        Ui.EndCard();

        Ui.Card("Spoilers");
        var until = Math.Clamp(set.Until, 0, NpcPast.Eras.Length - 1);
        Ui.Row("Jusqu'à", "Seulement les créatures apparues jusqu'à cette extension.");
        if (Ui.Segments(ref until, NpcPast.Eras, 0, "creatureere")) { set.Until = until; touched = true; }
        Ui.EndRow();
        Ui.EndCard();

        Ui.SecondColumn();
        Ui.Card("Créatures", "Éteins celles qui ne te plaisent pas. « Essayer » n'attend pas la recharge.");
        foreach (var name in Names(spell))
        {
            ImGui.PushID(name);
            var arms = Array.Find(Beasts.All, b => b.Name == name).Arms;
            Ui.Row(name, arms.Length > 0 ? "Animations de combat : " + arms + "." : "");
            var on = !config.BeastsOff.Contains(name);
            if (Ui.Switch(ref on)) { if (on) config.BeastsOff.Remove(name); else config.BeastsOff.Add(name); touched = true; }
            if (Ui.PlaceButton("Essayer")) spell.Refusal = Morph(spell, name);
            Ui.EndRow();
            ImGui.PopID();
        }

        Ui.EndCard();
        Ui.Join();
        Ui.SmoothScroll();
        Ui.Right = right;
        ImGui.EndChild();
    }
}
