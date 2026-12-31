using Dalamud.Bindings.ImGui;

namespace JolieMiroir;

// La Pièce aux mille facettes : l'apparence d'un PNJ au hasard, mise tout de suite pour un temps.
public sealed partial class Window
{
    public const string CoinTitle = "Pièce aux mille facettes";
    private static readonly int[] CoinSpans = { 15, 30, 60 };

    // Des personnages qui comptent dans l'histoire ou dans une grande série de quêtes, par leur nom français dans les fiches du jeu.
    // Seulement ceux que le jeu décrit avec une race jouable : les autres (Zenos, Sphene...) ont un modèle à eux.
    private static readonly string[] Stars =
    {
        "Alphinaud", "Alisaie", "Y'shtola", "Krile", "Wuk Lamat", "Thancred", "G'raha Tia", "Urianger", "Estinien", "Erenville", "Lyse", "Tataru",
        "Nashu Mhakaracca", "Hildibrand", "Yugiri", "Minfilia", "Cid", "Ryne", "Gosetsu", "Hien", "Yda", "Biggs", "Wedge", "Varshahn", "Papalymo", "Raubahn",
        "X'rhun Tia", "Koana", "Hoary Boulder", "F'lhaminn", "Coultenet", "Lucia", "Aymeric", "Arenvald", "Emmanellain", "Artoirel", "Haurchefant", "Honoroit",
        "Francel", "Ysayle", "Pipin", "Godbert", "Hythlodaeus", "Ketenramm", "Jullus", "Fourchenault", "Ameliance", "Thémis", "Venat", "Gerolt", "Rowena",
        "Sidurgu", "Rielle", "Fray", "Myste", "Érichthonios", "Athéna", "Kan-E-Senna", "A-Ruhn-Senna", "Raya-O-Senna", "Nanamo Ul Namo", "Merlwyb", "Hermès",
        "Nero", "Gaius", "Leofard", "Unukalhai", "Lyna", "Chai-Nuzz", "Kai-Shirr", "Runar", "Maxima", "Moenbryda", "Fordola", "Yotsuyu", "Asahi", "Cirina",
        "Sadu", "Magnai", "M'naago", "Conrad", "Lahabrea", "Elidibus", "Emet-Selch", "Fandaniel", "Ardbert", "Louisoix", "Khloe Aliapoh", "Iroha", "Shatotto",
        "Ilberd", "Lolorito", "Teledji Adeledji", "Momodi", "Baderon", "Miounne", "Mide", "Hilda", "Mikoto", "Cahciua", "Otis", "Namikka", "Shale",
        "Ramza bas Lexentale", "Alma bas Lexentale", "Jenomis cen Lexentale",
    };

    // Lus une seule fois, sur un fil à part : les fiches du jeu en comptent des dizaines de milliers.
    private readonly Task<List<(string Name, List<NpcForm> Forms)>> stars = Task.Run(() =>
    {
        try { return NpcPast.Stars(Plugin.DataManager, Stars); }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Personnages de la pièce non lus");
            return new();
        }
    });

    private string lastFace = string.Empty; // jamais deux fois de suite le même
    private DateTime tossed;
    public float CoinLeft => MathF.Max(0, config.CoinWait - (float)(DateTime.UtcNow - tossed).TotalSeconds);

    // Rend la raison si c'est impossible.
    public string? TossCoin()
    {
        if (CoinLeft is > 0 and var left) return "Pièce en recharge. " + LeftWords(left) + ".";
        if (items() is not { } all) return "Liste des objets en préparation…";
        if (!config.CoinMine && !stars.IsCompleted) return "Personnages en préparation…";
        if ((config.CoinMine ? Saved() : Star(all)) is not { } face)
            return config.CoinMine ? "Aucun PNJ enregistré : cible un PNJ, copie-le, puis enregistre-le." : "Aucun personnage trouvé dans les fiches du jeu.";
        if (disguise.Blocked(face.Skin.Look) is { } refused) return refused;
        (lastFace, tossed) = (face.Name, DateTime.UtcNow);
        var minutes = Math.Clamp(config.CoinMinutes, 1, 60);
        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            disguise.Lend(face.Skin, minutes, null, Origin.Coin);
            if (ReferenceEquals(disguise.Wanted, face.Skin)) disguise.CoinFace = face.Name;
        });
        return null;
    }

    private (string Name, Skin Skin)? Saved()
    {
        var people = config.Npcs();
        if (people.Count == 0) return null;
        var forms = Other(people, p => p[0].Who());
        var form = forms[Random.Shared.Next(forms.Count)];
        return (form.Who(), new Skin(new Look(form.Look), form.Outfit.Copy(), form.Voice));
    }

    private (string Name, Skin Skin)? Star(ItemBook all)
    {
        var people = stars.Result.Select(s => (s.Name, Forms: s.Forms.Where(f => NpcPast.EraRank(f.Era) <= config.CoinUntil).ToList())).Where(s => s.Forms.Count > 0).ToList();
        if (people.Count == 0) return null;
        var (name, forms) = Other(people, p => p.Name);
        var form = forms[Random.Shared.Next(forms.Count)];
        // Comme une copie : les armes choisies pour les autres jobs restent.
        var outfit = Dress(all, form, disguise.Wanted?.Outfit.Copy().Weapons);
        return (name, new Skin(new Look(form.Look), outfit, NpcVoice(form.Look, 0)));
    }

    private T Other<T>(List<T> people, Func<T, string> name)
    {
        var fresh = people.Where(p => name(p) != lastFace).ToList();
        if (fresh.Count == 0) fresh = people;
        return fresh[Random.Shared.Next(fresh.Count)];
    }

    // La tenue d'un PNJ d'après sa fiche.
    private static Outfit Dress(ItemBook all, NpcForm form, Dictionary<uint, Piece>? arms = null)
    {
        var outfit = new Outfit { Npc = true, HatHidden = false, VisorUp = form.VisorUp, Size = form.Size, Weapons = arms ?? new() };
        PutGear(all, form.Gear, outfit, true);
        outfit.Gear[ItemBook.Face] = new Piece { Item = 0 };
        PutArms(all, [form.Main, form.Off], outfit, true);
        return outfit;
    }

    private void DrawCoinCard()
    {
        Ui.Card(CoinTitle, "L'apparence d'un PNJ au hasard, mise d'un clic : la pièce de la mini-carte, celle de la fenêtre des skins, ou « /miroir piece ». À la fin, ton skin d'avant revient tout seul, jamais en plein combat.");
        var mine = config.CoinMine ? 1 : 0;
        Ui.Row("Parmi", "Personnages du jeu : des figures importantes de l'histoire, jamais un garde ni un marchand.\nMes PNJ : ceux de ta liste, avec toutes leurs tenues.");
        if (Ui.Segments(ref mine, CoinFrom, 0, "piecequi")) { config.CoinMine = mine == 1; touched = true; }
        Ui.EndRow();
        ImGui.BeginDisabled(config.CoinMine);
        var until = Math.Clamp(config.CoinUntil, 0, NpcPast.Eras.Length - 1);
        Ui.Row("Jusqu'à", "Contre les spoilers : seulement les personnages et les tenues apparus jusqu'à cette extension.");
        if (Ui.Segments(ref until, NpcPast.Eras, 0, "pieceere")) { config.CoinUntil = until; touched = true; }
        Ui.EndRow();
        ImGui.EndDisabled();
        var span = Math.Max(0, Array.IndexOf(CoinSpans, config.CoinMinutes));
        Ui.Row("Minutes");
        if (Ui.Segments(ref span, CoinSpans.Select(s => s.ToString()).ToArray(), 0, "pieceduree")) { config.CoinMinutes = CoinSpans[span]; touched = true; }
        Ui.EndRow();
        var wait = config.CoinWait;
        if (Ui.Number("Recharge##piece", ref wait, 0, 7200, "Attente entre deux lancers, en secondes. 0 : aucune attente.", "%d s")) { config.CoinWait = wait; touched = true; }
        Ui.EndCard();
    }

    public static readonly string[] CoinFrom = { "Personnages du jeu", "Mes PNJ" };
}
