using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using B = JolieMiroir.ChoiceBook;

namespace JolieMiroir;

// Ce que le bouton Surprise a le droit de changer.
[Flags]
public enum Blend { None = 0, Race = 1, Face = 2, Hair = 4, Makeup = 8, Gear = 16, Dyes = 32, Arm = 64, All = 127 }

// Page Surprise : un look au hasard dans les réglages. Rien ne change en jeu avant « Appliquer ».
public sealed partial class Window
{
    private const int Remembered = 20;
    private static readonly int[] Spans = { 0, 5, 15, 30, 60 };
    private static readonly string[] SpanNames = { "Sans limite", "5", "15", "30", "60" };
    private readonly List<SavedSkin> looks = new(); // ce qu'il y avait avant chaque surprise

    private void DrawSurprise()
    {
        Ui.Card("Surprise", "Crée un look au hasard. En jeu, rien ne change avant « Appliquer ».");
        var wide = Ui.Right - ImGui.GetCursorScreenPos().X;
        ImGui.BeginDisabled(config.SurpriseMix == Blend.None);
        if (BigButton("Surprise !", wide, true)) Surprise();
        ImGui.EndDisabled();
        ImGui.BeginDisabled(looks.Count == 0);
        if (ImGui.Button("Revenir au look d'avant", new System.Numerics.Vector2(wide, 0)) && looks.Count > 0)
        {
            Load(looks[^1], exact: true);
            looks.RemoveAt(looks.Count - 1);
        }

        ImGui.EndDisabled();
        Ui.EndCard();

        Ui.Card("À mélanger", "Ce qui est éteint reste comme maintenant.");
        Choice("Race et genre", Blend.Race, "La voix suit : une de celles de la race et du genre tirés.");
        Choice("Visage et corps", Blend.Face);
        Choice("Cheveux", Blend.Hair);
        Choice("Maquillage", Blend.Makeup);
        Choice("Vêtements", Blend.Gear);
        Choice("Arme", Blend.Arm, "Une arme au hasard, du même type que celle du job en cours.");
        Choice("Teintures", Blend.Dyes, "Les mêmes couleurs sur toute la tenue, sauf avec « Chaos ». Sans « Vêtements », seules les pièces déjà choisies sont teintes.");
        Ui.EndCard();

        Ui.Card("Vêtements");
        var chaos = config.SurpriseChaos;
        if (Ui.Toggle("Chaos", ref chaos, "Chaque pièce et chaque teinture est tirée à part : ni tenue, ni couleurs assorties. Aussi dans la fenêtre des skins.")) { config.SurpriseChaos = chaos; touched = true; }
        ImGui.BeginDisabled(config.SurpriseChaos);
        var loose = config.SurpriseLoose ? 1 : 0;
        Ui.Row("Tenue");
        if (Ui.Segments(ref loose, new[] { "Ensemble", "Dépareillée" })) { config.SurpriseLoose = loose == 1; touched = true; }
        Ui.EndRow();
        ImGui.EndDisabled();
        Ui.EndCard();

        Ui.Card("Durée", "Pour la surprise et la roulette. Se règle aussi dans la fenêtre des skins. À la fin, ton skin d'avant revient tout seul, jamais en plein combat.");
        var span = Math.Max(0, Array.IndexOf(Spans, config.SurpriseMinutes));
        Ui.Row("Minutes");
        if (Ui.Segments(ref span, SpanNames, 0, "dureesurprise")) { config.SurpriseMinutes = Spans[span]; touched = true; }
        Ui.EndRow();
        Ui.EndCard();

        Ui.Card("Lancer et recharge", "Attente entre deux surprises, avec le dé de la carte, la fenêtre des skins ou la commande. La roulette et le bouton de cette page n'attendent pas, et n'ont pas d'animation.");
        var wait = (config.SurpriseWait + 59) / 60; // enregistré en secondes
        if (Ui.Number("Minutes##recharge", ref wait, 0, 120, "0 : aucune attente.", "%d min")) { config.SurpriseWait = wait * 60; touched = true; }
        var flip = config.SurpriseToss;
        if (Ui.Toggle("Animation du lancer##de", ref flip, "Le dé s'envole en roulant, retombe sur toi et explose : tu changes à ce moment-là. Éteinte : le changement est immédiat.")) { config.SurpriseToss = flip; touched = true; }
        Ui.EndCard();

        Ui.Card("Garde-Robe", "Une de tes tenues enregistrées, au hasard, depuis la fenêtre des skins. À la fin de la durée, ta tenue d'avant revient toute seule, jamais en plein combat.");
        var stay = Math.Max(0, Array.IndexOf(Spans, config.WardrobeMinutes));
        Ui.Row("Durée", "En minutes.");
        if (Ui.Segments(ref stay, SpanNames, 0, "dureegarderobe")) { config.WardrobeMinutes = Spans[stay]; touched = true; }
        Ui.EndRow();
        var rest = (config.WardrobeWait + 59) / 60; // enregistré en secondes
        if (Ui.Number("Recharge##garderobe", ref rest, 0, 120, "Attente entre deux tirages, en minutes. 0 : aucune attente.", "%d min")) { config.WardrobeWait = rest * 60; touched = true; }
        Ui.EndCard();

        var roulette = config.SurpriseRoulette;
        if (Ui.Card("Surprise roulette", ref roulette, "Un look au hasard se met tout seul à chaque entrée dans une instance.")) { config.SurpriseRoulette = roulette; touched = true; }
        Ui.Note("Donjons, défis, raids et JcJ. Passe avant les skins automatiques, qui reprennent à la sortie.");
        Ui.EndCard();

        void Choice(string name, Blend part, string help = "")
        {
            var on = config.SurpriseMix.HasFlag(part);
            if (Ui.Toggle(name, ref on, help)) { config.SurpriseMix = on ? config.SurpriseMix | part : config.SurpriseMix & ~part; touched = true; }
        }
    }

    // Depuis le panneau ou à l'entrée d'une instance : un look au hasard à partir de ce qui est porté, mis tout de suite. Rend la raison si c'est impossible.
    // byHand : demandé par un clic ou une commande, donc soumis au temps de recharge ; la roulette ne l'est pas.
    private DateTime surprised;
    public float SurpriseLeft => MathF.Max(0, config.SurpriseWait - (float)(DateTime.UtcNow - surprised).TotalSeconds);
    public static string LeftWords(float left) => left >= 60 ? $"Encore {(int)MathF.Ceiling(left) / 60} min {(int)MathF.Ceiling(left) % 60:00} s" : $"Encore {MathF.Ceiling(left):0} s";

    public string? SurpriseNow(bool byHand = false)
    {
        if (byHand && SurpriseLeft is > 0 and var left) return "Surprise en recharge. " + LeftWords(left) + ".";
        var worn = disguise.Wanted;
        if (toss.Running) return InAir;
        if (items() == null) return "Liste des objets en préparation…";
        if ((disguise.Blocked(worn?.Look) ?? (disguise.OwnLook is { Valid: true } ? null : "Personnage pas encore chargé.")) is { } reason) return reason;
        var before = draft == null ? null : Saved(string.Empty);
        Follow(worn);
        Surprise();
        var skin = Draft();
        if (disguise.Blocked(skin.Look) is { } refused)
        {
            looks.RemoveAt(looks.Count - 1);
            if (before != null) Load(before, exact: true); else Follow(worn);
            return refused;
        }

        // Des réglages pas encore appliqués restent récupérables, avant ce qui était porté.
        if (before != null && !before.Same(looks[^1])) looks.Insert(looks.Count - 1, before);
        var minutes = config.SurpriseMinutes;
        // La roulette, elle, change tout de suite : on vient d'entrer en instance.
        var flip = byHand && config.SurpriseToss;
        if (byHand) surprised = DateTime.UtcNow;
        if (flip) toss.Start(true, () => Plugin.Framework.RunOnFrameworkThread(Land));
        else Plugin.Framework.RunOnFrameworkThread(Land);
        return null;

        void Land()
        {
            // Un combat ou un chargement a commencé pendant qu'il était en l'air : la recharge ne compte pas.
            if (flip && disguise.Blocked(skin.Look) is { } late)
            {
                surprised = default;
                Plugin.Chat.Print(late, "Jolie-Miroir");
                return;
            }

            BigBurst = flip;
            if (minutes > 0) disguise.Lend(skin, minutes, null, Origin.Surprise);
            else disguise.Set(skin, from: Origin.Surprise);
            if (!ReferenceEquals(disguise.Wanted, skin)) BigBurst = false;
        }
    }

    public void OpenSurprise() => (IsOpen, page) = (true, SurprisePage);
    public void OpenCoin() => (IsOpen, page) = (true, CoinPage);

    private void Surprise()
    {
        looks.Add(Saved(string.Empty));
        if (looks.Count > Remembered) looks.RemoveAt(0);
        // Un PNJ ne se modifie pas : le mélange repart du vrai personnage.
        if (Locked && disguise.OwnLook is { Valid: true } own) (draft, config.DraftOutfit, config.DraftVoice, ready) = (own.Bytes, new Outfit(), 0, null);
        var mix = config.SurpriseMix;
        var look = draft!.ToArray();
        if (mix.HasFlag(Blend.Race))
        {
            (look[4], look[1]) = ((byte)Random.Shared.Next(1, 17), (byte)Random.Shared.Next(2));
            look[12] = 0; // les signes distinctifs dépendent du visage
            book.Fix(look);
        }

        var c = book.Get(look[4], look[1]);
        if (mix.HasFlag(Blend.Face)) MixFace(look, c);
        book.Fix(look); // la coiffure dépend parfois du visage
        if (mix.HasFlag(Blend.Hair))
        {
            look[B.Hair] = One(c.HairFor(look[B.Face]).ToArray()).Value;
            look[B.HairColor] = Any(c.HairColors.Length);
            look[11] = Any(book.Highlights.Length);
            look[7] = (byte)(Chance(35) ? look[7] | 0x80 : look[7] & 0x7F);
        }

        if (mix.HasFlag(Blend.Makeup))
        {
            look[B.Paint] = Chance(60) ? One(c.Paints).Value : (byte)0;
            look[25] = B.TonedValue(Random.Shared.Next(192));
            if (c.Furs.Length == 0)
            {
                look[B.Mouth] = (byte)(Chance(50) ? look[B.Mouth] | 0x80 : look[B.Mouth] & 0x7F);
                look[B.Lip] = B.TonedValue(Random.Shared.Next(192));
            }
        }

        book.Fix(look);
        draft = look;
        // Une voix de sa race et de son genre : tirée avec eux, ou si celle du moment ne leur va pas.
        var voices = c.Voices.Where(v => v != 0).ToArray();
        var voice = config.DraftVoice != 0 ? config.DraftVoice : disguise.Own.Voice;
        if (voices.Length > 0 && (mix.HasFlag(Blend.Race) || !voices.Contains(voice))) config.DraftVoice = One(voices);
        if (items() is { } all)
        {
            if (mix.HasFlag(Blend.Gear)) MixGear(all, look);
            if (mix.HasFlag(Blend.Arm)) MixArm(all);
            if (mix.HasFlag(Blend.Dyes)) MixDyes(all);
        }

        Keep();
    }

    private void MixFace(byte[] look, Choices c)
    {
        look[B.Face] = One(c.Faces).Value;
        look[B.Tail] = One(c.Tails).Value;
        foreach (var part in new[] { B.Height, B.Muscle, B.Bust }) look[part] = Any(101);
        look[B.Skin] = Any(c.Skin.Length);
        look[B.Eyebrow] = Any(c.Eyebrows);
        look[B.Nose] = Any(c.Noses);
        look[B.Jaw] = Any(c.Jaws);
        look[B.Eye] = Any(c.Eyes);
        look[B.Mouth] = (byte)(look[B.Mouth] & 0x80 | Any(c.Mouths)); // le rouge à lèvres va avec le maquillage
        if (c.Furs.Length > 0) look[B.Lip] = One(c.Furs).Value;
        look[9] = Any(book.EyeColors.Length);
        look[B.EyeColor] = Chance(12) ? Any(book.EyeColors.Length) : look[9];
        look[B.Tattoo] = Any(book.EyeColors.Length);
        look[12] = 0;
        for (var i = 0; i < 7; i++) if (Chance(20)) look[12] |= (byte)(1 << i);
    }

    private void MixGear(ItemBook all, byte[] look)
    {
        var worn = NoGear();
        if (config.SurpriseLoose || config.SurpriseChaos)
            for (var slot = 0; slot <= 4; slot++)
            {
                var fit = all.ForSlot(slot).Where(g => all.Allows(g, (look[4] + 1) / 2, look[1])).ToArray();
                if (fit.Length > 0) worn[slot] = new Piece { Item = One(fit)!.Id };
            }
        else
        {
            // Une tenue connue du jeu, avec au moins quatre pièces ; tirée à partir d'un torse.
            var tops = all.ForSlot(1);
            for (var i = 0; i < 300 && tops.Count > 0; i++)
            {
                var sets = Sets(all, tops[Random.Shared.Next(tops.Count)]).Where(s => s.Pieces.Count >= 4).ToArray();
                if (sets.Length == 0) continue;
                foreach (var (slot, id) in One(sets)!.Pieces) worn[slot] = new Piece { Item = id };
                break;
            }
        }

        if (Chance(20) && all.ForSlot(ItemBook.Face) is { Count: > 0 } glasses) worn[ItemBook.Face] = new Piece { Item = glasses[Random.Shared.Next(glasses.Count)].Id };
        config.DraftOutfit.Gear = worn;
        config.DraftOutfit.HatHidden = false; // sinon la coiffe tirée ne se verrait pas
    }

    // Arme principale, et bouclier ou outil secondaire s'il y en a un.
    private static unsafe List<Gear> Held(ItemBook all)
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return [];
        var main = all.Weapon(player->DrawData.WeaponData[0].ModelId.Value);
        var off = all.Weapon(player->DrawData.WeaponData[1].ModelId.Value);
        if (off is { TwoHands: true } || off?.Category == main?.Category) off = null;
        return new[] { main, off }.OfType<Gear>().ToList();
    }

    // Une chance égale par apparence.
    private void MixArm(ItemBook all)
    {
        foreach (var real in Held(all))
            if (all.ByCategory.GetValueOrDefault(real.Category) is { } arms && One(arms.DistinctBy(g => g.Shape).ToArray()) is { } arm)
                config.DraftOutfit.SetArm(real.Category, new Piece { Item = arm.Id });
    }

    private void MixDyes(ItemBook all)
    {
        if (all.Dyes.Count == 0) return;
        byte Dye() => all.Dyes[Random.Shared.Next(all.Dyes.Count)].Id;
        var (one, two) = (Dye(), Dye());
        IEnumerable<Piece> pieces = config.DraftOutfit.Gear.Values;
        if (config.SurpriseChaos) pieces = pieces.Concat(Held(all).Select(g => config.DraftOutfit.Weapons.GetValueOrDefault(g.Category)).OfType<Piece>()).ToList();
        foreach (var piece in pieces)
        {
            if (config.SurpriseChaos) (one, two) = (Dye(), Dye()); // chacune les siennes
            if (piece.Item is not { } id || !all.ById.TryGetValue(id, out var gear)) continue;
            (piece.Dye1, piece.Dye2, piece.Copied) = (gear.Dyes >= 1 ? one : null, gear.Dyes >= 2 ? two : null, 0);
        }
    }

    private static bool Chance(int percent) => Random.Shared.Next(100) < percent;
    private static byte Any(int count) => (byte)Random.Shared.Next(Math.Max(1, count));
    private static T? One<T>(T[] from) => from.Length == 0 ? default : from[Random.Shared.Next(from.Length)];
}
