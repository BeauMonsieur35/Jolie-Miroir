using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using B = JolieMiroir.ChoiceBook;

namespace JolieMiroir;

// Pages d'apparence : les réglages à gauche, l'aperçu toujours visible à droite.
public sealed partial class Window
{
    private readonly ChoiceBook book = new(Plugin.DataManager.Excel, path => Plugin.DataManager.GetFile(path)?.Data);
    private byte[]? draft; // apparence en préparation, au format du jeu
    private Skin? ready;
    private float actionsHigh = 190;
    private bool drawnBefore; // arme dégainée ou non avant d'ouvrir la page des armes
    private int framed = -1;
    private bool glamourer;
    private DateTime glamourerAt;
    private Skin? tried, triedSkin;
    private (string, uint?, int) triedKey;

    private void DrawLook()
    {
        draft ??= Restore() ?? Mine();
        if (draft == null) { Ui.Note("Personnage pas encore chargé."); return; }

        var scale = ImGuiHelpers.GlobalScale;
        var room = ImGui.GetContentRegionAvail();
        var gap = MathF.Round(14 * scale);
        var left = MathF.Round((room.X - gap) * 0.47f);
        var right = Ui.Right;

        // Réglages en haut, boutons d'application toujours visibles en bas ; l'aperçu a toute la hauteur.
        ImGui.BeginGroup();
        if (ImGui.BeginChild("reglages", new Vector2(left, MathF.Max(120 * scale, room.Y - actionsHigh)), false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - 6 * scale;
            var c = book.Get(draft[4], draft[1]);
            if (page is >= 0 and <= 4 or GearPage or WeaponPage && Locked) DrawLocked();
            else switch (page)
            {
                case 0: DrawBody(c); break;
                case 1: DrawFace(c); break;
                case 2: DrawEyes(c); break;
                case 3: DrawHair(c); break;
                case 4: DrawMakeup(c); break;
                case GearPage: DrawGear(); break;
                case WeaponPage: DrawWeapons(); break;
                case SurprisePage: DrawSurprise(); break;
                default: DrawSkins(); break;
            }

            Ui.SmoothScroll();
        }

        ImGui.EndChild();
        if (ImGui.BeginChild("actions", new Vector2(left, actionsHigh), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - 6 * scale;
            DrawActions();
            actionsHigh = ImGui.GetCursorPosY() + 4 * scale; // hauteur exacte à l'image suivante
        }

        ImGui.EndChild();
        ImGui.EndGroup();
        Remember();
        ImGui.SameLine(0, gap);
        if (ImGui.BeginChild("apercu", new Vector2(room.X - left - gap, room.Y), false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
            Ui.Card("Aperçu", "Clic gauche : tourner. Clic droit : déplacer. Molette ou boutons : zoomer. Double-clic : vue de départ. La taille du personnage n'y change pas.");
            DrawZoom();
            DrawPreview();
            Ui.EndCard();
        }

        ImGui.EndChild();
        Ui.Right = right;
    }

    // Les réglages montrent un PNJ : il se garde tel quel.
    private bool Locked => config.DraftOutfit.Npc || draft != null && Draft().Look.Npc;

    private void DrawLocked()
    {
        Ui.Card("PNJ");
        Ui.Note("Un PNJ se porte tel quel : son apparence ne se modifie pas.");
        if (BigButton("Repartir de moi", Ui.Right - ImGui.GetCursorScreenPos().X, true)) Follow(null);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remet ton vrai personnage dans les réglages.\nEn jeu, rien ne change avant « Appliquer ».");
        Ui.EndCard();
    }

    private void DrawBody(Choices c)
    {
        var (race, clan, sex) = ((draft![4] + 1) / 2, (draft[4] + 1) % 2, (int)draft[1]);
        var before = (race, clan, sex);
        Ui.Card("Race", "Visible seulement sur ton écran. Tes vraies données ne changent pas.");
        Ui.Row("Race");
        Ui.List(RaceName(race), () =>
        {
            for (var i = 1; i <= 8; i++)
                if (ImGui.Selectable($"{RaceName(i)}##{i}", i == race)) race = i;
        });
        Ui.EndRow();
        Ui.Row("Clan");
        Ui.Segments(ref clan, new[] { ClanName(race * 2 - 1), ClanName(race * 2) });
        Ui.EndRow();
        Ui.Row("Genre");
        Ui.Segments(ref sex, new[] { "Homme", "Femme" });
        Ui.EndRow();
        Ui.EndCard();

        Ui.Card("Corps");
        Slider("Taille", B.Height);
        if (c.Muscle) Slider(Name(c, B.Muscle, "Musculature"), B.Muscle);
        if (c.Bust) Slider(Name(c, B.Bust, "Poitrine"), B.Bust);
        Colour(Name(c, B.Skin, "Couleur de peau"), c.Skin, B.Skin);
        if (c.Tails.Length > 0)
        {
            var name = Name(c, B.Tail, "Queue ou oreilles");
            if (c.Tails[0].Icon == 0) Shape(name, B.Tail, c.Tails.Length, 1);
            else Icons(name, c.Tails, draft[B.Tail], v => Set(B.Tail, v));
        }

        if (c.Furs.Length > 0) Icons(Name(c, B.Lip, "Motif du pelage"), c.Furs, draft[B.Lip], v => Set(B.Lip, v));
        Ui.EndCard();

        DrawVoice(c);

        // En dernier : la page en cours garde ses choix jusqu'au bout.
        if ((race, clan, sex) == before) return;
        draft[4] = (byte)(race * 2 - 1 + clan);
        draft[1] = (byte)sex;
        draft[12] = 0; // les signes distinctifs ne veulent plus rien dire sur un autre visage
        book.Fix(draft);
        // Autre clan ou genre : la voix de même rang dans sa liste.
        var rank = Array.IndexOf(c.Voices, config.DraftVoice);
        var voices = book.Get(draft[4], draft[1]).Voices;
        if (config.DraftVoice != 0) config.DraftVoice = rank >= 0 && rank < voices.Length ? voices[rank] : (byte)0;
        Keep();
    }

    private void DrawVoice(Choices c)
    {
        Ui.Card("Voix", "Cris de combat et sons des emotes. Toi seule l'entends. Un clic sur un numéro choisit la voix et la fait écouter, avec un cri de combat.");
        var index = Array.IndexOf(c.Voices, config.DraftVoice);
        const int half = 6;
        for (var line = 0; line * half < c.Voices.Length; line++)
        {
            var first = line * half;
            var at = index >= first && index < first + half ? index - first : -1;
            Ui.Row(line == 0 ? "Voix" : "##voix" + line);
            if (Ui.Segments(ref at, Enumerable.Range(first + 1, Math.Min(half, c.Voices.Length - first)).Select(i => i.ToString()).ToArray(), 0, "voix" + line))
            {
                config.DraftVoice = c.Voices[first + at];
                Keep();
                cry = 0;
                Listen();
            }

            Ui.EndRow();
        }

        Ui.Row("##ecouter");
        Ui.FromLeft = true;
        if (Ui.PlaceButton("Un autre cri")) { cry++; Listen(); }
        ImGui.BeginDisabled(config.DraftVoice == 0);
        if (Ui.PlaceButton("Ma vraie voix")) { config.DraftVoice = 0; Keep(); }
        ImGui.EndDisabled();
        Ui.EndRow();
        var volume = config.ListenVolume;
        if (Ui.Number("Volume de l'écoute", ref volume, 10, 100, "Seulement pour l'écoute dans cette fenêtre. En jeu, la voix suit les réglages de son du jeu.", "%d %%")) { config.ListenVolume = volume; touched = true; }
        Ui.Note(config.DraftVoice == 0 ? "Ta vraie voix." : "Clique sur « Appliquer » pour la garder en jeu.");
        Ui.EndCard();
    }

    private int cry; // cri de combat écouté : 0 ou 1

    private readonly VoicePlayer player = new();

    private void Listen()
    {
        var (voice, tribe) = config.DraftVoice != 0 ? (config.DraftVoice, draft![4]) : disguise.Own;
        if (voice is >= 1 and <= 168 && tribe != 0) player.Play(voice, tribe, cry, config.ListenVolume / 100f);
    }

    private void DrawFace(Choices c)
    {
        Ui.Card(Name(c, B.Face, "Visage"));
        Icons(string.Empty, c.Faces, draft![B.Face], v =>
        {
            draft[B.Face] = v;
            book.Fix(draft); // chez les Hrothgars, les coiffures dépendent du visage
            Keep();
        });
        Shape(Name(c, B.Jaw, "Mâchoire"), B.Jaw, c.Jaws);
        Shape(Name(c, B.Eyebrow, "Sourcils"), B.Eyebrow, c.Eyebrows);
        Shape(Name(c, B.Nose, "Nez"), B.Nose, c.Noses);
        Shape(Name(c, B.Mouth, "Bouche"), B.Mouth, c.Mouths);
        Ui.EndCard();

        Ui.Card("Signes distinctifs", "Cicatrices, tatouages, barbe, écailles… Plusieurs choix possibles.");
        var at = Array.FindIndex(c.Faces, f => f.Value == draft[B.Face]);
        if (at >= 0)
        {
            // Sept signes propres au visage, et l'ancien tatouage commun à tous.
            var icons = c.Features[at].Append(137905u).Select((icon, i) => new Pick((byte)(1 << i), icon)).ToArray();
            Grid("signes", icons, p => (draft[12] & p.Value) != 0, p => Set(12, (byte)(draft[12] ^ p.Value)));
        }

        Colour(Name(c, B.Tattoo, "Couleur des tatouages"), book.EyeColors, B.Tattoo);
        Ui.EndCard();
    }

    private void DrawEyes(Choices c)
    {
        Ui.Card("Yeux");
        Shape(Name(c, B.Eye, "Forme des yeux"), B.Eye, c.Eyes);
        Flag("Petit iris", B.Eye);
        var both = draft![9] == draft[B.EyeColor];
        Colour(both ? "Couleur des yeux" : "Œil droit", book.EyeColors, 9, both ? B.EyeColor : -1);
        Colour("Œil gauche", book.EyeColors, B.EyeColor);
        Ui.EndCard();
        Ui.Note("Pour des yeux de deux couleurs, change l'œil gauche.");
    }

    private void DrawHair(Choices c)
    {
        Ui.Card("Couleurs");
        Colour(Name(c, B.HairColor, "Couleur des cheveux"), c.HairColors, B.HairColor);
        Flag("Mèches", 7);
        if ((draft![7] & 0x80) != 0) Colour("Couleur des mèches", book.Highlights, 11);
        Ui.EndCard();
        Ui.Card(Name(c, B.Hair, "Coupe de cheveux"), "Toutes les coiffures du jeu, même celles que tu n'as pas débloquées.");
        Icons(string.Empty, c.HairFor(draft[B.Face]).ToArray(), draft[B.Hair], v => Set(B.Hair, v), 3); // de grandes images : 3 par 3, le reste en défilant
        Ui.EndCard();
    }

    private void DrawMakeup(Choices c)
    {
        // Maquillage, son inversion et rouge à lèvres. Les Hrothgars n'ont pas de rouge à lèvres : leur bouche reste telle quelle.
        var lips = c.Furs.Length == 0 && (draft![B.Mouth] & 0x80) != 0;
        ImGui.BeginDisabled(draft![B.Paint] == 0 && !lips);
        if (ImGui.Button("Retirer tout", new Vector2(Ui.Right - ImGui.GetCursorScreenPos().X, 0)))
        {
            draft[B.Paint] = 0;
            if (lips) draft[B.Mouth] &= 0x7F;
            Keep();
        }

        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Retire le maquillage et le rouge à lèvres. Les couleurs choisies restent en mémoire.");

        // Les Hrothgars ont un motif de pelage à la place du rouge à lèvres.
        if (c.Furs.Length == 0)
        {
            Ui.Card("Lèvres");
            Flag("Rouge à lèvres", B.Mouth);
            Colour(Name(c, B.Lip, "Couleur des lèvres"), book.LipColors, B.Lip, toned: true);
            Ui.EndCard();
        }

        var parts = mixes.Parts((byte)(draft![B.Paint] & 0x7F));
        Ui.Card(Name(c, B.Paint, "Maquillage"), mixes.Ready ? "Clique sur plusieurs images pour les superposer, reclique pour en enlever une. La couleur est la même pour toutes." : "En superposer plusieurs demande Penumbra.");
        Colour(Name(c, 25, "Couleur du maquillage"), book.PaintColors, 25, toned: true);
        Flag("Inversé", B.Paint);
        Grid("maquillage", c.Paints, p => p.Value == 0 ? parts.Length == 0 : parts.Contains(p.Value), p => AddPaint(p.Value), 3);
        Ui.EndCard();
    }

    // Ajoute ou enlève un maquillage ; 0 les enlève tous. Sans Penumbra, un seul à la fois.
    private void AddPaint(byte value)
    {
        var now = (byte)(draft![B.Paint] & 0x7F);
        // Seulement ceux de la liste : un maquillage qu'on ne peut plus voir ni enlever ne reste pas.
        var offered = book.Get(draft[4], draft[1]).Paints;
        var parts = mixes.Parts(now).Where(p => offered.Any(o => o.Value == p)).ToArray();
        byte[] next = value == 0 ? [] : parts.Contains(value) ? parts.Where(p => p != value).ToArray() : mixes.Ready ? [.. parts, value] : [value];
        if (!mixes.Ready && next.Length > 1) next = [value];
        // Les numéros des skins enregistrés et de ce qui est affiché ne sont pas repris.
        var used = config.Skins.Concat(config.Worn.Values).Where(s => Look.Check(s.Look)).Select(s => s.Look[B.Paint]).Append(now).Append(disguise.Wanted?.Look.Bytes[B.Paint] ?? 0).Append(disguise.Loan?.Back?.Look.Bytes[B.Paint] ?? 0).Concat(past.Concat(future).Select(s => s.Look.Bytes[B.Paint])).Select(p => (byte)(p & 0x7F));
        if (mixes.Value(next, used) is { } number) Set(B.Paint, (byte)(draft[B.Paint] & 0x80 | number));
    }

    private SavedSkin? beforeReset; // réglages d'avant le dernier Reset ou Retirer
    private Skin? bare; // et ce qu'il a donné
    private bool undressed; // c'était Retirer

    private static Dictionary<int, Piece> NoGear() => GearOrder.Append(ItemBook.Face).ToDictionary(slot => slot, _ => new Piece { Item = 0 });

    // Tous les vêtements, bijoux et lunettes ; le modèle, la voix et les armes restent.
    private void Undress()
    {
        (beforeReset, undressed) = (Saved(string.Empty), true);
        config.DraftOutfit.Gear = NoGear();
        Keep();
        bare = Draft();
    }

    // Modèle de base du clan et du genre : premier choix partout, sans vêtements ni maquillage.
    private void Strip()
    {
        (beforeReset, undressed) = (Saved(string.Empty), false);
        var look = new byte[Look.Size];
        (look[1], look[4]) = (draft![1], draft[4]);
        look[B.Height] = look[B.Muscle] = look[B.Bust] = 50;
        // La première couleur est le blanc : un brun neutre pour les cheveux et les yeux.
        look[B.HairColor] = Closest(book.Get(look[4], look[1]).HairColors, 90, 60, 40);
        look[9] = look[B.EyeColor] = Closest(book.EyeColors, 100, 70, 45);
        book.Fix(look);
        draft = look;
        config.DraftOutfit = new Outfit { Gear = NoGear() };
        config.DraftVoice = 0;
        Keep();
        bare = Draft();

        static byte Closest(uint[] colours, int red, int green, int blue)
        {
            int Off(uint c) => Math.Abs((int)(c & 0xFF) - red) + Math.Abs((int)(c >> 8 & 0xFF) - green) + Math.Abs((int)(c >> 16 & 0xFF) - blue);
            return colours.Length == 0 ? (byte)0 : (byte)Array.IndexOf(colours, colours.MinBy(Off));
        }
    }

    private void DrawActions()
    {
        var skin = Draft();
        var blocked = disguise.Blocked(skin.Look);
        Ui.Plain("actions");
        var space = ImGui.GetStyle().ItemSpacing.X;
        var wide = Ui.Right - ImGui.GetCursorScreenPos().X;
        var reset = MathF.Round((wide - space * 2) * 0.27f);
        ImGui.BeginDisabled(blocked != null);
        if (BigButton("Appliquer", wide - (space + reset) * 2, true)) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(skin));
        ImGui.EndDisabled();
        ImGui.SameLine(0, space);
        // Juste après un Retirer ou un Reset, le même bouton rend ce qu'il a enlevé, jusqu'au prochain changement.
        var back = beforeReset != null && ReferenceEquals(skin, bare);
        var redress = back && undressed;
        ImGui.PushID("retirer");
        var npc = Locked && !redress;
        ImGui.BeginDisabled(npc);
        if (BigButton(redress ? "Annuler" : "Retirer", reset, false))
        {
            if (redress) { Load(beforeReset!); beforeReset = null; }
            else Undress();
        }

        ImGui.EndDisabled();
        ImGui.PopID();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(npc ? "Un PNJ ne se modifie pas." : redress ? "Remet les vêtements que tu viens de retirer." : "Retire tous les vêtements, les bijoux et les lunettes.\nLe personnage et ses armes restent. En jeu, rien ne change avant « Appliquer ».");
        ImGui.SameLine(0, space);
        var undo = back && !undressed;
        if (BigButton(undo ? "Annuler" : "Reset", reset, false, !undo))
        {
            if (undo) { Load(beforeReset!); beforeReset = null; }
            else Strip();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip(undo ? "Rend tout ce que le Reset vient d'enlever." : "Retire tout : vêtements, armes choisies, maquillage, coiffure, visage, couleurs et voix.\nLa race, le clan et le genre restent. En jeu, rien ne change avant « Appliquer ».");

        Ui.Note(blocked ?? disguise.Status);
        // Relu toutes les deux secondes : parcourir tous les plugins à chaque image coûte cher.
        if (DateTime.UtcNow > glamourerAt)
        {
            glamourerAt = DateTime.UtcNow.AddSeconds(2);
            glamourer = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Glamourer" && p.IsLoaded);
        }

        if (glamourer)
            Ui.Note("Glamourer est activé : désactive-le, il change aussi l'apparence.", new Vector4(1, 0.7f, 0.2f, 1));
        Ui.EndCard();
    }

    // Gros bouton, dans la police des titres. main : plein, de la couleur du plugin ; red : plein, en rouge.
    private static bool BigButton(string label, float width, bool main, bool red = false)
    {
        var fill = red ? new Vector4(0.82f, 0.2f, 0.22f, 1) : Ui.StripColor with { W = 1 };
        if (main || red)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, fill with { W = 0.85f });
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, fill);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, fill with { W = 0.7f });
            ImGui.PushStyleColor(ImGuiCol.Text, red ? Vector4.One : new Vector4(0.03f, 0.05f, 0.05f, 1));
        }

        bool pressed;
        using (Ui.Heading()) pressed = ImGui.Button(label, new Vector2(width, MathF.Round(42 * ImGuiHelpers.GlobalScale)));
        if (main || red) ImGui.PopStyleColor(4);
        return pressed;
    }

    // Rangée de zoom : moins, le curseur, plus. Dessous : ce que le personnage montre.
    private void DrawZoom()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var space = ImGui.GetStyle().ItemSpacing.X;
        var percent = (int)MathF.Round(preview.Scale * 100);
        var button = new Vector2(ImGui.GetFrameHeight());
        ImGui.PushButtonRepeat(true);
        if (ImGui.Button("-##loin", button)) preview.ZoomTo(preview.Scale / 1.1f, Vector2.Zero);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(MathF.Max(60 * scale, Ui.Right - ImGui.GetCursorScreenPos().X - button.X - space));
        if (ImGui.SliderInt("##zoom", ref percent, 60, 600, "%d %%", ImGuiSliderFlags.Logarithmic | ImGuiSliderFlags.AlwaysClamp)) preview.ZoomTo(percent / 100f, Vector2.Zero);
        ImGui.SameLine();
        if (ImGui.Button("+##pres", button)) preview.ZoomTo(preview.Scale * 1.1f, Vector2.Zero);
        ImGui.PopButtonRepeat();

        var wide = MathF.Floor((Ui.Right - ImGui.GetCursorScreenPos().X - space * 2) / 3);
        if (Lit("chapeau", preview.HatHidden, "Masquer le chapeau", "Montrer le chapeau", wide)) { config.DraftOutfit.HatHidden = !preview.HatHidden; Keep(); }
        ImGui.SameLine();
        if (Lit("visiere", preview.VisorUp, "Baisser la visière", "Lever la visière", wide, "\nSeules certaines coiffes ont une visière.")) { config.DraftOutfit.VisorUp = !preview.VisorUp; Keep(); }
        ImGui.SameLine();
        if (Lit("degainer", preview.Drawn, "Dégainer", "Rengainer", wide)) preview.Drawn = !preview.Drawn;
    }

    // Bouton jaune tant que son effet est en place ; son nom dit ce que fera le clic.
    internal static bool Lit(string id, bool on, string start, string stop, float width, string more = "", string where = ", dans l'aperçu seulement.")
    {
        if (on)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(1, 0.76f, 0.12f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1, 0.84f, 0.35f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.88f, 0.65f, 0.08f, 1));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.06f, 0.05f, 0.03f, 1));
        }

        var name = on ? stop : start;
        var pressed = ImGui.Button(name + "###" + id, new Vector2(width, 0));
        if (on) ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(name + where + more);
        return pressed;
    }

    private SavedSkin? pointed, lastPointed; // enregistrement survolé dans la liste ; à l'image d'avant
    private (object From, Part Part, Look? Own) listedKey;
    private Skin? listed;

    // Page des enregistrements : celui survolé, sinon les réglages en cours. Skins : tout. Personnages : avec le vrai mirage du moment.
    // Tenues : sur le vrai personnage. Le même choix garde le même objet : l'aperçu ne repart pas à chaque image.
    private Skin Listed()
    {
        var from = pointed is { } saved && Look.Check(saved.Look) ? saved : null;
        var part = from == null && Locked ? Part.Npc : (Part)list; // un PNJ se montre toujours en entier, avec sa tenue
        var own = part == Part.Outfit ? disguise.OwnLook : null;
        var key = ((object?)from ?? Draft(), part, own);
        if (listed != null && ReferenceEquals(listedKey.From, key.Item1) && listedKey.Part == part && Equals(listedKey.Own, own)) return listed;
        listedKey = key;
        var full = from == null ? Draft() : new Skin(new Look(from.Look.ToArray()), from.Outfit.Copy(), from.Voice);
        return listed = part switch
        {
            Part.Look => full with { Outfit = new Outfit() },
            Part.Outfit => full with { Look = own ?? full.Look, Voice = 0 },
            _ => full,
        };
    }

    private void DrawPreview()
    {
        var photo = Pose();
        // Page ouverte : la vue va sur ce qu'on y règle. Vêtements et armes : vue d'ensemble, gardée telle quelle en passant de l'un à l'autre.
        if (page != framed)
        {
            var stay = framed is GearPage or WeaponPage && page is GearPage or WeaponPage;
            // Page des armes : dégainée d'office. En la quittant, retour à ce qui était choisi avant.
            if (page == WeaponPage) (drawnBefore, preview.Drawn) = (preview.Drawn, true);
            else if (framed == WeaponPage) preview.Drawn = drawnBefore;
            framed = page;
            if (!stay) preview.Look(page switch { 1 or 4 => Focus.Face, 2 => Focus.Eyes, 3 => Focus.Hair, _ => Focus.Body });
        }

        // Objet survolé dans une liste : montré sans être choisi.
        if (photo != null) preview.Ask(photo, false, false);
        else preview.Ask(tried ?? (page == SkinPage ? Listed() : Draft()), page == WeaponPage || preview.Drawn, tried != null && page == GearPage && gearSlot == 0);
        if (tried == null) triedKey = default;
        tried = null;
        (lastPointed, pointed) = (pointed, null);
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y - 18 * scale;
        var area = new Vector2(MathF.Max(80, Ui.Right - at.X), MathF.Max(200 * scale, bottom - at.Y));
        var arrow = MathF.Round(28 * scale);
        var spot = at + new Vector2(6 * scale);
        var undo = photo != null || covered ? default : UndoButton(spot, arrow);
        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton("##vue", area, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        ImGuiP.SetItemUsingMouseWheel(); // la molette zoome sans faire défiler la page
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + area, ImGui.GetColorU32(Ui.Night(0.065f)), 8 * scale);

        // L'image prend au moins toute la hauteur ; ce qui dépasse du cadre est coupé.
        var picture = preview.Picture();
        var tall = area.Y;
        // Cadre plus large que l'image : elle est agrandie pour le remplir, afin que le personnage puisse aller partout.
        var shape = picture?.Size ?? new Vector2(3, 5);
        var crop = Math.Clamp(area.X * shape.Y / shape.X / area.Y, 1, Preview.MostCrop);
        preview.Fill(crop);
        preview.Decor.Draw(crop);
        DrawBackdrop(draw, at, area, shape * (tall * crop / shape.Y));
        var io = ImGui.GetIO();
        var hovered = ImGui.IsItemHovered();
        if (photo != null || covered) hovered = false; // on ne bouge plus
        else if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) preview.ResetView();
        else if (ImGui.IsItemActive() && io.MouseDelta != Vector2.Zero)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Right)) preview.Move(new Vector2(io.MouseDelta.X, -io.MouseDelta.Y), tall);
            else preview.Turn(io.MouseDelta.X);
        }

        if (hovered && io.MouseWheel != 0)
        {
            // Le point sous la souris reste en place.
            var from = (io.MousePos - at - area / 2) / tall;
            preview.ZoomTo(preview.Scale * MathF.Pow(1.12f, io.MouseWheel), new Vector2(from.X, -from.Y));
        }

        TakePhoto(picture);
        if (Cover()) { DrawCover(draw, at, area); return; }
        if (picture is not { } image)
        {
            const string wait = "Chargement…";
            draw.AddText(at + (area - ImGui.CalcTextSize(wait)) / 2, ImGui.GetColorU32(Ui.Muted), wait);
            return;
        }

        var size = image.Size * (tall * crop / image.Size.Y);
        var corner = at + (area - size) / 2;
        draw.PushClipRect(at, at + area, true);
        draw.AddImage(image.Image, corner, corner + size, Vector2.Zero, image.Uv);
        draw.PopClipRect();
        if (undo.Shown) DrawUndo(draw, spot, arrow, undo.Hot, past.Count > 0);
    }

    // Le même décor que celui posé derrière le personnage ; si la fenêtre est plus large que l'image, ses bords se prolongent.
    private void DrawBackdrop(ImDrawListPtr draw, Vector2 at, Vector2 area, Vector2 size)
    {
        if (preview.Decor.Picture is not { } decor) return;
        var from = at + (area - size) / 2;
        var (left, right) = (from.X, from.X + size.X);
        draw.PushClipRect(at, at + area, true);
        if (left > at.X)
        {
            draw.AddImage(decor.Handle, new Vector2(at.X, from.Y), new Vector2(left, from.Y + size.Y), new Vector2(0.002f, 0), new Vector2(0.002f, 1));
            draw.AddImage(decor.Handle, new Vector2(right, from.Y), new Vector2(at.X + area.X, from.Y + size.Y), new Vector2(0.998f, 0), new Vector2(0.998f, 1));
        }

        draw.AddImage(decor.Handle, from, from + size);
        draw.PopClipRect();
    }

    // --- Réglages d'un octet de l'apparence.

    private void Slider(string label, int index)
    {
        int value = draft![index];
        if (Ui.Number(label, ref value, 0, 100)) Set(index, (byte)Math.Clamp(value, 0, 100));
    }

    // Formes numérotées ; le bit le plus haut (case à cocher) est gardé.
    private void Shape(string label, int index, int count, int first = 0)
    {
        if (count == 0) return;
        var value = (draft![index] & 0x7F) - first;
        Ui.Row(label);
        if (Ui.Segments(ref value, Enumerable.Range(1, count).Select(i => i.ToString()).ToArray())) Set(index, (byte)(draft[index] & 0x80 | value + first));
        Ui.EndRow();
    }

    private void Flag(string label, int index)
    {
        var on = (draft![index] & 0x80) != 0;
        if (Ui.Toggle(label, ref on)) Set(index, (byte)(draft[index] ^ 0x80));
    }

    // Images par rangée, sauf coiffures et maquillage (3), vêtements et armes (6) : agrandir la fenêtre agrandit les images, sans en changer le nombre.
    private const int GridColumns = 4;

    private void Icons(string label, Pick[] picks, byte value, Action<byte> pick, int columns = GridColumns)
    {
        if (label.Length > 0) { Ui.Row(label); Ui.EndRow(); }
        Grid(label, picks, p => p.Value == value, p => pick(p.Value), columns);
    }

    private static void Grid(string id, Pick[] picks, Func<Pick, bool> on, Action<Pick> pick, int columns = GridColumns)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var gap = MathF.Round(4 * scale);
        var width = Ui.Right - at.X;
        var side = MathF.Floor((width - gap * (columns - 1)) / columns);
        var start = at;
        if (columns == 3)
        {
            // Trois rangées entières à l'écran, même dans une fenêtre large et basse ; la grille est alors centrée.
            var top = at.Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY();
            side = MathF.Max(64 * scale, MathF.Min(side, MathF.Floor((ImGui.GetWindowSize().Y - top - 8 * scale) / 3 - gap)));
            at.X += MathF.Max(0, MathF.Floor((width - 3 * side - 2 * gap) / 2));
        }

        var draw = ImGui.GetWindowDrawList();
        ImGui.PushID("grille" + id);
        for (var i = 0; i < picks.Length; i++)
        {
            var corner = at + new Vector2(i % columns, i / columns) * (side + gap);
            ImGui.SetCursorScreenPos(corner);
            if (ImGui.InvisibleButton("##" + i, new Vector2(side))) pick(picks[i]);
            if (!ImGui.IsItemVisible()) continue; // hors de vue : son image n'est pas chargée
            var hot = ImGui.IsItemHovered();
            draw.AddRectFilled(corner, corner + new Vector2(side), ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 5 * scale);
            var image = Plugin.Textures.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(picks[i].Icon), out var icon) ? icon.GetWrapOrDefault() : null;
            if (image != null)
            {
                var size = image.Size * (side - 4 * scale) / MathF.Max(image.Size.X, image.Size.Y);
                var from = corner + (new Vector2(side) - size) / 2;
                draw.AddImage(image.Handle, from, from + size);
            }

            if (on(picks[i])) draw.AddRect(corner, corner + new Vector2(side), ImGui.GetColorU32(Ui.Gold), 5 * scale, ImDrawFlags.None, 2.5f * scale);
            if (hot) ImGui.SetTooltip((i + 1).ToString());
        }

        ImGui.PopID();
        var rows = (picks.Length + columns - 1) / columns;
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, rows * (side + gap)));
    }

    // Pastille de couleur ; un clic ouvre la palette du jeu. also : deuxième octet qui suit le premier.
    private void Colour(string label, uint[] colours, int index, int also = -1, bool toned = false)
    {
        if (colours.Length == 0) return;
        var scale = ImGuiHelpers.GlobalScale;
        var now = toned ? B.TonedIndex(draft![index]) : draft![index];
        Ui.Row(label);
        ImGui.PushStyleColor(ImGuiCol.Button, now >= 0 && now < colours.Length ? colours[now] : 0xFF000000);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, now >= 0 && now < colours.Length ? colours[now] : 0xFF000000);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, now >= 0 && now < colours.Length ? colours[now] : 0xFF000000);
        if (Ui.PlaceSwatch("##couleur", ImGui.GetFontSize() * 4)) ImGui.OpenPopup("palette");
        ImGui.PopStyleColor(3);
        PlaceMenu((colours.Length + 15) / 16 * MathF.Round(22 * scale) + 8 * scale);
        if (ImGui.BeginPopup("palette"))
        {
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(22 * scale);
            var draw = ImGui.GetWindowDrawList();
            // Rangées de 8 comme dans le jeu, deux côte à côte.
            for (var i = 0; i < colours.Length; i++)
            {
                var corner = at + new Vector2(i % 16 * side + (i % 16 >= 8 ? 6 * scale : 0), i / 16 * side + (toned && i >= 96 ? 8 * scale : 0));
                ImGui.SetCursorScreenPos(corner);
                if (ImGui.InvisibleButton("##c" + i, new Vector2(side)))
                {
                    var value = toned ? B.TonedValue(i) : (byte)i;
                    if (also >= 0) draft[also] = value;
                    Set(index, value);
                }

                draw.AddRectFilled(corner, corner + new Vector2(side - 1), colours[i]);
                if (i == now || ImGui.IsItemHovered()) draw.AddRect(corner, corner + new Vector2(side - 1), i == now ? ImGui.GetColorU32(Ui.Gold) : 0xFFFFFFFF, 0, ImDrawFlags.None, 2 * scale);
            }

            ImGui.EndPopup();
        }

        Ui.EndRow();
    }

    private void Set(int index, byte value)
    {
        draft![index] = value;
        Keep();
    }

    private void Keep()
    {
        config.Draft = draft!.ToArray();
        ready = null;
        touched = true;
    }

    // Copie figée des réglages en cours, refaite seulement quand ils changent.
    private Skin Draft() => ready ??= new Skin(new Look(draft!), config.DraftOutfit.Copy(), config.DraftVoice);

    private byte[]? Restore()
    {
        if (!Look.Check(config.Draft)) return null;
        var saved = config.Draft!.ToArray();
        // Le visage et la coiffure d'un PNJ copié n'existent pas chez les joueurs : ils restent. Seul un mélange de maquillages perdu est corrigé.
        var usual = saved.ToArray();
        book.Fix(usual);
        saved[B.Paint] = usual[B.Paint];
        return saved;
    }

    private static unsafe byte[]? Mine()
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return null;
        var mine = player->DrawData.CustomizeData.Data.ToArray();
        return Look.Check(mine) ? mine : null;
    }

    private static string Name(Choices c, int index, string other) => c.Names.GetValueOrDefault(index) is { Length: > 0 } name ? name : other;
    private string RaceName(int id) => Plugin.DataManager.GetExcelSheet<Race>().GetRowOrDefault((uint)id) is { } row ? (draft![1] == 0 ? row.Masculine : row.Feminine).ExtractText() : string.Empty;
    private string ClanName(int id) => Plugin.DataManager.GetExcelSheet<Tribe>().GetRowOrDefault((uint)id) is { } row ? (draft![1] == 0 ? row.Masculine : row.Feminine).ExtractText() : string.Empty;
}
