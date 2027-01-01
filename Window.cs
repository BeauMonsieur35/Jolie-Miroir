using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Fenêtre du plugin, sur le modèle des réglages de Jolie-Auras. Son habillage est dans Shell.cs.
public sealed partial class Window : IDisposable
{
    private const float TextSize = 20, TitleSize = 26;
    private static readonly (string Group, string Name)[] Pages = 
    {
        ("Personnage", "Race et corps"), ("Personnage", "Visage"), ("Personnage", "Yeux"), ("Personnage", "Cheveux"), ("Personnage", "Maquillage"),
        ("Tenue", "Vêtements"), ("Tenue", "Armes"), ("Skins", "Skins et tenues"), ("Skins", "Surprise"), ("Skins", "Mille facettes"), ("Skins", "Métamorphose"), ("Skins", "Maléfice"), ("Skins", "Automatique"), ("Skins", "Transformation"),
        ("Interface", "Boutons de la carte"),
    };

    private const int GearPage = 5, WeaponPage = 6, SkinPage = 7, SurprisePage = 8, CoinPage = 9, BeastPage = 10, HexPage = 11, AutoPage = 12, SparklePage = 13; // à partir de CoinPage : sans l'aperçu

    private readonly Func<ItemBook?> items;
    private readonly Config config;
    private readonly Disguise disguise;
    private readonly Preview preview;
    private readonly Mixes mixes;
    private readonly Sparkle sparkle;
    // Demandées dès le démarrage du plugin : prêtes bien avant la première ouverture.
    private readonly IFontHandle textFont = Fonts.Make(TextSize), titleFont = Fonts.Make(TitleSize, true), headFont = Fonts.Make(Ui.HeadSize, true);
    private int page;
    private bool touched;

    public bool IsOpen;
    internal ItemBook? Book => items();

    public Window(Config config, Disguise disguise, Preview preview, Mixes mixes, Sparkle sparkle, Func<ItemBook?> items)
    {
        (this.config, this.disguise, this.preview, this.mixes, this.sparkle, this.items) = (config, disguise, preview, mixes, sparkle, items);
        book.IsMix = mixes.Known;
        GiveVoices();
        GiveEras();
        GiveSizes();
    }

    public void Dispose()
    {
        Save();
        player.Dispose();
        toss.Dispose();
        Ui.HeadFont = null;
        textFont.Dispose();
        titleFont.Dispose();
        Ui.SectionFont = null;
        sectionFont.Dispose();
        headFont.Dispose();
    }

    public void Draw()
    {
        if (!IsOpen) { Save(); return; }
        // La fenêtre attend ses polices : elle s'affiche d'un coup, sans texte qui change de taille.
        if (!Fonts.Ready(textFont) || !Fonts.Ready(titleFont) || !Fonts.Ready(headFont) || !Fonts.Ready(sectionFont)) return;
        (Ui.HeadFont, Ui.SectionFont) = (headFont, sectionFont);
        var scale = ImGuiHelpers.GlobalScale;
        using var font = Fonts.Push(textFont, TextSize * scale);
        if (reduced)
        {
            DrawReduced();
            if (!ImGui.IsAnyItemActive()) Save();
            return;
        }

        Ui.PushStyle();
        Ui.PushFields();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * scale);
        // Grande au départ, sans dépasser de l'écran.
        ImGui.SetNextWindowSize(Vector2.Min(new Vector2(1340, 900) * scale, ImGui.GetMainViewport().Size * 0.9f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(1000, 520) * scale, new Vector2(4000, 4000));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var shown = ImGui.Begin("Jolie-Miroir###joliemiroirgrand", ref IsOpen, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse);
        ImGui.PopStyleVar();
        Escape.Watch("###joliemiroirgrand", Close);
        StayAhead();
        if (shown)
        {
            Ui.Strip();
            var size = ImGui.GetWindowSize();
            var side = MathF.Round(236 * scale);
            var banner = MathF.Round(96 * scale);
            var foot = MathF.Round(58 * scale);
            var room = size.X - side - MathF.Round(32 * scale);
            SeekGlamourer();
            MoveWindow(new Vector2(size.X, banner));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            DrawSide(side, size.Y, banner);
            DrawBanner(side, banner);

            // Les pages qui montrent le personnage ont la barre du bas ; les autres prennent toute la hauteur.
            if (page < CoinPage && draft == null) draft = Restore() ?? Mine();
            var acting = page < CoinPage && draft != null;
            var bottom = acting ? size.Y - foot : size.Y - 2;
            var gap = MathF.Round(16 * scale);
            var left = MathF.Round((room - gap) * 0.48f);
            ImGui.SetCursorPos(new Vector2(side + 1, banner));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 8) * scale);
            var visible = ImGui.BeginChild("page", new Vector2(size.X - side - 2, bottom - banner), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            ImGui.PopStyleVar();
            if (visible)
            {
                Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
                Ui.Page = Pages[page].Name;
                ImGui.PushID(page);
                if (page < CoinPage) DrawLook(left, gap);
                else if (page == CoinPage) DrawCoinPage();
                else if (page is BeastPage or HexPage) DrawSpell(Spells[page - BeastPage]);
                else if (page == AutoPage) DrawAuto();
                else if (page == SparklePage) DrawSparkle();
                else DrawButtonPage();
                ImGui.PopID();
            }

            ImGui.EndChild();
            if (acting && page < CoinPage) DrawFoot(side, bottom, foot, room - left - gap);
            else refusal = null;
            ImGui.PopStyleColor();
        }

        ImGui.End();
        ImGui.PopStyleVar();
        Ui.PopFields();
        Ui.PopStyle();
        if (!ImGui.IsAnyItemActive()) Save(); // une fois la souris relâchée
    }

    // Les éléments d'interface des plugins (icônes, barres, cadres…) passent derrière cette fenêtre.
    // Les vraies fenêtres gardent leur ordre : celle sur laquelle on clique vient devant.
    private static unsafe void StayAhead()
    {
        const ImGuiWindowFlags special = ImGuiWindowFlags.Tooltip | ImGuiWindowFlags.Popup | ImGuiWindowFlags.ChildWindow;
        const ImGuiWindowFlags element = ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBringToFrontOnFocus;
        var mine = ImGuiP.GetCurrentWindow();
        ref var windows = ref ImGui.GetCurrentContext().Windows;
        List<ImGuiWindowPtr>? moved = null;
        for (var i = ImGuiP.FindWindowDisplayIndex(mine) + 1; i < windows.Size; i++)
        {
            var other = windows[i];
            if (other.RootWindow.Handle == other.Handle && (other.Flags & special) == 0 && (other.Flags & element) != 0) (moved ??= new()).Add(other);
        }

        if (moved == null) return;
        foreach (var other in moved) ImGuiP.BringWindowToDisplayBehind(other, mine);
    }

    private void Save()
    {
        if (!touched) return;
        touched = false;
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    private void DrawMenu(float scale)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var high = MathF.Round(ImGui.GetFontSize() * 1.6f);
        var draw = ImGui.GetWindowDrawList();
        var group = string.Empty;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        for (var i = 0; i < Pages.Length; i++)
        {
            if (Pages[i].Group != group)
            {
                group = Pages[i].Group;
                ImGui.Dummy(new Vector2(1, (i == 0 ? 8 : 14) * scale));
                var title = ImGui.GetCursorScreenPos() + new Vector2(14 * scale, 0);
                using (Ui.Heading()) draw.AddText(title, ImGui.GetColorU32(Ui.Gold), group);
                ImGui.Dummy(new Vector2(1, ImGui.GetFontSize() + 5 * scale));
            }

            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##page" + i, new Vector2(width, high))) page = i;
            var hot = ImGui.IsItemHovered();
            var on = i == page;
            if (hot && !on) draw.AddRectFilled(at, at + new Vector2(width, high), ImGui.GetColorU32(Ui.Night(0.1f)));
            if (on)
            {
                var (strong, pale) = (ImGui.GetColorU32(Ui.Gold with { W = 0.32f }), ImGui.GetColorU32(Ui.Gold with { W = 0.03f }));
                draw.AddRectFilledMultiColor(at, at + new Vector2(width, high), strong, pale, pale, strong);
                draw.AddRectFilled(at, at + new Vector2(MathF.Round(3 * scale), high), ImGui.GetColorU32(Ui.Gold));
            }

            draw.AddText(at + new Vector2(24 * scale, (high - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(i == AutoPage && !config.AutoSkins || i == SparklePage && !config.Sparkle ? Ui.Dim : Ui.Cream), Pages[i].Name); // pâle : éteint
        }

        ImGui.PopStyleVar();

        // Tout en bas de la colonne, visible depuis toutes les pages.
        var edge = 10 * scale;
        var tall = MathF.Round(42 * scale);
        ImGui.SetCursorPos(new Vector2(edge, MathF.Max(ImGui.GetCursorPosY() + edge, ImGui.GetWindowSize().Y - tall - edge)));
        var why = disguise.Wanted == null && disguise.Loan == null ? "Aucun skin en place." : disguise.Blocked(null);
        ImGui.BeginDisabled(why != null);
        if (BigButton("Retirer le skin", width - edge * 2, false)) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(null));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(why ?? "Remet ta vraie apparence. Tes choix restent dans la fenêtre.");
    }

    private void DrawButtonPage()
    {
        Ui.Columns();
        Ui.Card("Boutons de la mini-carte", "Affiche ou masque chacun. Ceux qui restent se suivent, sans trou.");
        var on = config.ShowButton;
        if (Ui.Toggle("Fenêtre", ref on, "La fleur : ouvre cette fenêtre.")) { config.ShowButton = on; touched = true; }
        var skins = config.ShowSkinButton;
        if (Ui.Toggle("Skins", ref skins, "Le masque : ouvre le panneau des skins.")) { config.ShowSkinButton = skins; touched = true; }
        var die = config.ShowDieButton;
        if (Ui.Toggle("Surprise", ref die, "Le dé : un look au hasard, mis d'un clic. Clic droit : choisir ce qui est mélangé.")) { config.ShowDieButton = die; touched = true; }
        var coin = config.ShowCoinButton;
        if (Ui.Toggle("Mille facettes", ref coin, "La pièce : l'apparence d'un PNJ au hasard, mise d'un clic. Clic droit : ses réglages.")) { config.ShowCoinButton = coin; touched = true; }
        foreach (var spell in Spells)
        {
            var show = spell.Set.Button;
            if (Ui.Toggle(spell.Title, ref show, $"{spell.Drawing} : {spell.About}, mis d'un clic. Clic droit : ses réglages.")) { spell.Set.Button = show; touched = true; }
        }

        Ui.EndCard();

        Ui.Card("Taille et place");
        var (size, x, y) = (config.ButtonSize, config.ButtonX, -config.ButtonY);
        if (Ui.Number("Taille", ref size, 16, 64)) { config.ButtonSize = size; touched = true; }
        if (Ui.Number("Décalage X", ref x, -400, 400, "Depuis le coin de la mini-carte.")) { config.ButtonX = x; touched = true; }
        if (Ui.Number("Décalage Y", ref y, -400, 400, "Depuis le coin de la mini-carte. Il monte quand le nombre grandit.")) { config.ButtonY = -y; touched = true; }
        var side = config.SkinButtonSide;
        Ui.Row("Côté", "De quel côté du premier bouton les autres se rangent.");
        if (Ui.Segments(ref side, new[] { "À gauche", "À droite", "En haut", "En bas" })) { config.SkinButtonSide = side; touched = true; }
        Ui.EndRow();
        Ui.EndCard();

        Ui.Card("Cadres du panneau des skins", "En bas de la fenêtre des skins.");
        var gift = config.ShowSurpriseButton;
        if (Ui.Toggle("Surprise##cadre", ref gift, "Un look au hasard, mis d'un clic.")) { config.ShowSurpriseButton = gift; touched = true; }
        var purse = config.ShowCoinPanel;
        if (Ui.Toggle("Mille facettes##cadre", ref purse, "La Pièce aux mille facettes.")) { config.ShowCoinPanel = purse; touched = true; }
        foreach (var spell in Spells)
        {
            var show = spell.Set.Panel;
            if (Ui.Toggle(spell.Title + "##cadre", ref show, char.ToUpper(spell.About[0]) + spell.About[1..] + ".")) { spell.Set.Panel = show; touched = true; }
        }

        Ui.EndCard();
        Ui.SecondColumn();
        var timer = config.ShowTimer;
        if (Ui.Card("Icône du skin en cours", ref timer, "Tant que tu portes un skin : masque bleu, dé pour une surprise, pièce pour un PNJ au hasard, baguette pour une copie. Dessous, le temps restant, ou ∞ sans durée. Glisse-la à la souris pour la déplacer. Clic droit dessus : le skin s'en va, et celui d'avant revient s'il avait une durée.")) { config.ShowTimer = timer; touched = true; }
        var wide = config.TimerSize > 0 ? config.TimerSize : 34;
        if (Ui.Number("Taille##chrono", ref wide, 16, 150)) { config.TimerSize = wide; touched = true; }
        var when = config.TimerWhen;
        Ui.Row("Visible##chrono");
        if (Ui.Segments(ref when, new[] { "Toujours", "En combat", "Hors combat" }, 0, "quand")) { config.TimerWhen = when; touched = true; }
        Ui.EndRow();
        var locked = config.TimerLocked;
        if (Ui.Toggle("Verrouiller", ref locked, "L'icône ne se déplace plus à la souris. Le clic droit marche toujours.")) { config.TimerLocked = locked; touched = true; }
        TimerPlace();
        Ui.EndCard();
        var label = config.SheetLabel;
        if (Ui.Card("Fenêtre Personnage", ref label, "« Métamorphosé ! » dans la fenêtre Personnage du jeu : un clic y montre ton vrai personnage ou le skin. En jeu, rien ne change.")) { config.SheetLabel = label; touched = true; }
        Ui.EndCard();
        var frame = config.FrameScenes;
        if (Ui.Card("Cadrage des cinématiques (essai)", ref frame, "Donne la race et la taille du skin à la copie de ton personnage que le jeu montre en cinématique, pour qu'il la cadre comme telle. Ton vrai personnage n'est pas touché. À couper si une scène s'affiche mal.")) { config.FrameScenes = disguise.FrameScenes = frame; touched = true; }
        Ui.EndCard();
        Ui.Join();
    }

    // Comme les modules de Jolie-Auras : distance entre le milieu de l'écran et celui de l'icône, puis de quoi la centrer.
    private void TimerPlace()
    {
        if (config.TimerSpot is { } spot)
        {
            var room = ImGui.GetMainViewport().Size;
            var box = TimerIcon.SizeOf(config);
            var (x, y) = ((int)MathF.Round(spot.X + (box.X - room.X) / 2), -(int)MathF.Round(spot.Y + (box.Y - room.Y) / 2));
            if (Ui.Number("Position X", ref x, -4000, 4000, "Depuis le milieu de l'écran.")) Put(new Vector2(x + (room.X - box.X) / 2, spot.Y));
            if (Ui.Number("Position Y", ref y, -3000, 3000, "Depuis le milieu de l'écran. Elle monte quand le nombre grandit.")) Put(new Vector2(spot.X, (room.Y - box.Y) / 2 - y));
            Ui.Row("Centrer", "Au milieu de l'écran.");
            if (Ui.PlaceButton("En hauteur")) Put(new Vector2(spot.X, (room.Y - box.Y) / 2));
            if (Ui.PlaceButton("En largeur")) Put(new Vector2((room.X - box.X) / 2, spot.Y));
            Ui.EndRow();

            void Put(Vector2 to)
            {
                config.TimerSpot = Vector2.Clamp(to, Vector2.Zero, Vector2.Max(Vector2.Zero, room - box));
                touched = true;
            }
        }
        else Ui.Note("La place se règle une fois l'icône affichée, donc avec un skin sur toi.");

        Ui.Row("Place de départ");
        if (Ui.PlaceButton("Près des effets divers")) { config.TimerSpot = null; touched = true; }
        Ui.EndRow();
    }
}
