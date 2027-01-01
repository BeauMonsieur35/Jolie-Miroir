using Dalamud.Bindings.ImGui;

namespace JolieMiroir;

// Métamorphose : le corps d'une créature au hasard, pour un temps. Se gère comme la pièce.
public sealed partial class Window
{
    public const string BeastTitle = "Métamorphose";
    private string lastBeast = string.Empty; // jamais deux fois de suite la même
    private DateTime morphed;
    private string? beastRefusal;
    public float BeastLeft => MathF.Max(0, config.BeastWait - (float)(DateTime.UtcNow - morphed).TotalSeconds);

    // L'extension de chaque créature, d'après sa fiche.
    private static readonly Dictionary<string, string> BeastEras = Beasts.All.ToDictionary(b => b.Name, b => NpcPast.EraOf(b.Id));

    // Rend la raison si c'est impossible. one : celle-là, pour l'essayer, sans temps de recharge.
    public string? Morph(string? one = null)
    {
        if (one == null && BeastLeft is > 0 and var left) return "Métamorphose en recharge. " + LeftWords(left) + ".";
        if (toss.Running) return "La pièce est déjà en l'air.";
        var open = Beasts.All.Select(b => b.Name).Where(n => !config.BeastsOff.Contains(n) && Beasts.Known(BeastEras[n], config.BeastUntil)).ToList();
        if (one == null && open.Count == 0) return "Aucune créature permise : rallumes-en dans les réglages.";
        if (one == null && open.Count > 1) open.Remove(lastBeast);
        if (Beasts.Read(one ?? open[Random.Shared.Next(open.Count)]) is not { } beast) return "Créature absente des fiches du jeu.";
        if (disguise.OwnLook is not { Valid: true } own) return "Personnage pas encore chargé.";
        if (disguise.Blocked(own, beast) is { } refused) return refused;
        lastBeast = beast.Name;
        if (one == null) morphed = DateTime.UtcNow;
        // L'arme n'a pas de place dans la main d'une créature : cachée tant qu'elle est rangée.
        var skin = new Skin(own, new Outfit { ArmHidden = true }, 0) { Beast = beast };
        var minutes = Math.Clamp(config.BeastMinutes, 1, 60);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            disguise.Lend(skin, minutes, Change.Skin, Origin.Beast);
            if (ReferenceEquals(disguise.Wanted, skin)) disguise.CoinFace = beast.Name;
        });
        return null;
    }

    public void OpenBeast() => (IsOpen, page) = (true, BeastPage);

    private void DrawBeastPage()
    {
        if (!ImGui.BeginChild("creatures", ImGui.GetContentRegionAvail(), false, ImGuiWindowFlags.NoScrollWithMouse)) { ImGui.EndChild(); return; }
        var right = Ui.Right;
        Ui.Right = Ui.ScrollRight;
        Ui.Columns();
        Ui.Card(BeastTitle, "Le corps d'une créature au hasard, sur ton écran seulement. Aussi depuis la sorcière de la mini-carte, celle de la fenêtre des skins, ou « /miroir metamorphose ».");
        var left = BeastLeft;
        ImGui.BeginDisabled(left > 0);
        if (BigButton("Me métamorphoser !", Ui.Right - ImGui.GetCursorScreenPos().X, true)) beastRefusal = Morph();
        ImGui.EndDisabled();
        if (left > 0) Ui.Note("En recharge. " + LeftWords(left) + ".");
        else if (beastRefusal != null) Ui.Note(beastRefusal);
        Ui.Note("Essai : certaines animations peuvent rester figées. Jamais en combat ni sur une monture, et la créature s'en va à l'entrée d'une instance.");
        Ui.EndCard();

        Ui.Card("Durée et recharge", "À la fin, ton skin d'avant revient tout seul, jamais en plein combat.");
        var span = Math.Max(0, Array.IndexOf(CoinSpans, config.BeastMinutes));
        Ui.Row("Durée", "En minutes.");
        if (Ui.Segments(ref span, CoinSpans.Select(s => s.ToString()).ToArray(), 0, "creatureduree")) { config.BeastMinutes = CoinSpans[span]; touched = true; }
        Ui.EndRow();
        var wait = (config.BeastWait + 59) / 60; // enregistré en secondes
        if (Ui.Number("Recharge##creature", ref wait, 0, 120, "Attente entre deux métamorphoses, en minutes. 0 : aucune attente.", "%d min")) { config.BeastWait = wait * 60; touched = true; }
        Ui.EndCard();

        Ui.Card("Spoilers");
        var until = Math.Clamp(config.BeastUntil, 0, NpcPast.Eras.Length - 1);
        Ui.Row("Jusqu'à", "Seulement les créatures apparues jusqu'à cette extension.");
        if (Ui.Segments(ref until, NpcPast.Eras, 0, "creatureere")) { config.BeastUntil = until; touched = true; }
        Ui.EndRow();
        Ui.EndCard();

        Ui.SecondColumn();
        Ui.Card("Créatures", "Éteins celles qui ne te plaisent pas. « Essayer » n'attend pas la recharge.");
        foreach (var (name, _, _) in Beasts.All)
        {
            if (!Beasts.Known(BeastEras[name], config.BeastUntil)) continue;
            ImGui.PushID(name);
            Ui.Row(name);
            var on = !config.BeastsOff.Contains(name);
            if (Ui.Switch(ref on)) { if (on) config.BeastsOff.Remove(name); else config.BeastsOff.Add(name); touched = true; }
            if (Ui.PlaceButton("Essayer")) beastRefusal = Morph(name);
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
