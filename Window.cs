using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Fenêtre du plugin, sur le modèle des réglages de Jolie-Auras : bandeau, menu à gauche, cartes à droite.
public sealed partial class Window : IDisposable
{
    private const float TextSize = 20, TitleSize = 26;
    private static readonly (string Group, string Name)[] Pages = 
    {
        ("Personnage", "Race et corps"), ("Personnage", "Visage"), ("Personnage", "Yeux"), ("Personnage", "Cheveux"), ("Personnage", "Maquillage"),
        ("Tenue", "Vêtements"), ("Tenue", "Armes"), ("Skins", "Skins et tenues"), ("Skins", "Surprise"), ("Skins", "Automatique"), ("Skins", "Transformation"),
        ("Interface", "Boutons de la carte"),
    };

    private const int GearPage = 5, WeaponPage = 6, SkinPage = 7, SurprisePage = 8, AutoPage = 9, SparklePage = 10;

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
        Ui.HeadFont = null;
        textFont.Dispose();
        titleFont.Dispose();
        headFont.Dispose();
    }

    public void Draw()
    {
        if (!IsOpen) { Save(); return; }
        // La fenêtre attend ses polices : elle s'affiche d'un coup, sans texte qui change de taille.
        if (!Fonts.Ready(textFont) || !Fonts.Ready(titleFont) || !Fonts.Ready(headFont)) return;
        Ui.HeadFont = headFont;
        var scale = ImGuiHelpers.GlobalScale;
        using var font = Fonts.Push(textFont, TextSize * scale);

        Ui.PushStyle();
        Ui.PushFields();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * scale);
        // Grande au départ, sans dépasser de l'écran.
        ImGui.SetNextWindowSize(Vector2.Min(new Vector2(1280, 900) * scale, ImGui.GetMainViewport().Size * 0.9f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(720, 420) * scale, new Vector2(4000, 4000));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var shown = ImGui.Begin("Jolie-Miroir###joliemiroirgrand", ref IsOpen, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse);
        ImGui.PopStyleVar();
        Escape.Watch("###joliemiroirgrand", () => IsOpen = false);
        StayAhead();
        if (shown)
        {
            Ui.Strip();
            var top = MathF.Round(48 * scale);
            var side = MathF.Round(186 * scale);
            DrawTopBar(top);
            var size = ImGui.GetWindowSize();

            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            ImGui.SetCursorPos(new Vector2(1, top + 1));
            if (ImGui.BeginChild("menu", new Vector2(side - 2, size.Y - top - 2))) DrawMenu(scale);
            ImGui.EndChild();

            ImGui.SetCursorPos(new Vector2(side + 1, top + 1));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 12) * scale);
            var visible = ImGui.BeginChild("page", new Vector2(size.X - side - 2, size.Y - top - 2), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            ImGui.PopStyleVar();
            if (visible)
            {
                Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
                Ui.Page = Pages[page].Name;
                var (none, tab) = (false, 0);
                Ui.Head(Pages[page].Name, Fonts.Push(titleFont, TitleSize * scale), ref none, false, Array.Empty<string>(), ref tab);
                ImGui.PushID(page);
                if (page < AutoPage) DrawLook();
                else if (page == AutoPage) DrawAuto();
                else if (page == SparklePage) DrawSparkle();
                else DrawButtonPage();
                ImGui.PopID();
            }

            ImGui.EndChild();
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

    private void DrawTopBar(float height)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var frame = ImGui.GetFrameHeight();

        // Sans barre de titre, c'est ce bandeau qui déplace la fenêtre.
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.InvisibleButton("##deplacer", new Vector2(width, height));
        ImGui.SetItemAllowOverlap();
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left)) ImGui.SetWindowPos(at + ImGui.GetIO().MouseDelta);

        // La fleur, à cheval sur l'angle de la fenêtre, puis le nom.
        var draw = ImGui.GetWindowDrawList();
        var side = MathF.Round(76 * scale);
        var head = at - new Vector2(MathF.Round(22 * scale), MathF.Round(24 * scale));
        if (Plugin.Flower("fleur_grand") is { } flower)
        {
            // Elle dépasse de la fenêtre : sans cela, elle serait coupée à son bord.
            draw.PushClipRectFullScreen();
            draw.AddImage(flower, head, head + new Vector2(side));
            draw.PopClipRect();
        }

        using (Fonts.Push(titleFont, TitleSize * scale))
            draw.AddText(at + new Vector2(56 * scale, (height - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(Ui.Cream), "Jolie-Miroir");

        ImGui.SetCursorPos(new Vector2(width - frame - 10 * scale, MathF.Round((height - frame) / 2)));
        if (CloseCross(frame)) IsOpen = false;
    }

    private static bool CloseCross(float side)
    {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##fermer", new Vector2(side));
        var ink = ImGui.GetColorU32(ImGui.IsItemHovered() ? Vector4.One : Ui.Muted);
        var middle = at + new Vector2(side / 2);
        var arm = side * 0.2f;
        var draw = ImGui.GetWindowDrawList();
        draw.AddLine(middle - new Vector2(arm), middle + new Vector2(arm), ink, 1.6f);
        draw.AddLine(middle + new Vector2(-arm, arm), middle + new Vector2(arm, -arm), ink, 1.6f);
        return pressed;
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
                // Titre de catégorie : en couleur et souligné, comme dans Jolie-Auras.
                using (Ui.Heading())
                {
                    var size = ImGui.CalcTextSize(group);
                    var line = MathF.Round(title.Y + size.Y + 1 * scale);
                    draw.AddText(title, ImGui.GetColorU32(Ui.Gold), group);
                    draw.AddLine(new Vector2(title.X, line), new Vector2(title.X + size.X, line), ImGui.GetColorU32(Ui.Gold with { W = 0.75f }), MathF.Max(1, MathF.Round(1.5f * scale)));
                }
                ImGui.Dummy(new Vector2(1, ImGui.GetFontSize() + 9 * scale));
            }

            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton("##page" + i, new Vector2(width, high))) page = i;
            var hot = ImGui.IsItemHovered();
            var on = i == page;
            if (on || hot) draw.AddRectFilled(at, at + new Vector2(width - 4 * scale, high), ImGui.GetColorU32(Ui.Night(on ? 0.15f : 0.1f)), 8 * scale, ImDrawFlags.RoundCornersRight);
            if (on) draw.AddRectFilled(at, at + new Vector2(MathF.Round(3 * scale), high), ImGui.GetColorU32(Ui.Gold));
            draw.AddText(at + new Vector2(14 * scale, (high - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), Pages[i].Name);
        }

        ImGui.PopStyleVar();

        // Tout en bas de la colonne, visible depuis toutes les pages.
        var edge = 10 * scale;
        var tall = MathF.Round(42 * scale);
        ImGui.SetCursorPos(new Vector2(edge, MathF.Max(ImGui.GetCursorPosY() + edge, ImGui.GetWindowSize().Y - tall - edge)));
        var why = disguise.Wanted == null ? "Aucun skin en place." : disguise.Blocked(null);
        ImGui.BeginDisabled(why != null);
        if (BigButton("Retirer le skin", width - edge * 2, false)) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(null));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(why ?? "Remet ta vraie apparence. Tes choix restent dans la fenêtre.");
    }

    private void DrawButtonPage()
    {
        Ui.Split();
        var on = config.ShowButton;
        if (Ui.Card("Bouton", ref on, "La fleur à côté de la mini-carte.")) { config.ShowButton = on; touched = true; }
        var (size, x, y) = (config.ButtonSize, config.ButtonX, -config.ButtonY);
        if (Ui.Number("Taille", ref size, 16, 64)) { config.ButtonSize = size; touched = true; }
        if (Ui.Number("Décalage X", ref x, -400, 400)) { config.ButtonX = x; touched = true; }
        if (Ui.Number("Décalage Y", ref y, -400, 400)) { config.ButtonY = -y; touched = true; }
        Ui.EndCard();
        var skins = config.ShowSkinButton;
        if (Ui.Card("Bouton des skins", ref skins, "Ouvre le panneau des skins. Même taille que la fleur, qu'il suit partout.")) { config.ShowSkinButton = skins; touched = true; }
        var side = config.SkinButtonSide;
        Ui.Row("Place");
        if (Ui.Segments(ref side, new[] { "Gauche", "Droite", "Dessus", "Dessous" })) { config.SkinButtonSide = side; touched = true; }
        Ui.EndRow();
        Ui.EndCard();
        var gift = config.ShowSurpriseButton;
        if (Ui.Card("Bouton Surprise", ref gift, "Le dé magique, en bas à droite de la fenêtre des skins : un look au hasard, mis d'un clic.")) { config.ShowSurpriseButton = gift; touched = true; }
        Ui.EndCard();
        var timer = config.ShowTimer;
        if (Ui.Card("Icône du skin en cours", ref timer, "Tant que tu portes un skin : masque bleu, dé vert pour une surprise, baguette verte pour une copie. Dessous, le temps restant, ou ∞ sans durée. Glisse-la à la souris pour la déplacer. Clic droit dessus : le skin s'en va, et celui d'avant revient s'il avait une durée.")) { config.ShowTimer = timer; touched = true; }
        var wide = config.TimerSize > 0 ? config.TimerSize : 34;
        if (Ui.Number("Taille##chrono", ref wide, 16, 150)) { config.TimerSize = wide; touched = true; }
        var locked = config.TimerLocked;
        if (Ui.Toggle("Verrouiller", ref locked, "L'icône ne se déplace plus à la souris. Le clic droit marche toujours.")) { config.TimerLocked = locked; touched = true; }
        Ui.Row("Position");
        if (Ui.PlaceButton("Près des effets divers")) { config.TimerSpot = null; touched = true; }
        Ui.EndRow();
        Ui.EndCard();
        var label = config.SheetLabel;
        if (Ui.Card("Fenêtre Personnage", ref label, "« Métamorphosé ! » dans la fenêtre Personnage du jeu : un clic y montre ton vrai personnage ou le skin. En jeu, rien ne change.")) { config.SheetLabel = label; touched = true; }
        Ui.EndCard();
        var frame = config.FrameScenes;
        if (Ui.Card("Cadrage des cinématiques (essai)", ref frame, "Donne la race et la taille du skin à la copie de ton personnage que le jeu montre en cinématique, pour qu'il la cadre comme telle. Ton vrai personnage n'est pas touché. À couper si une scène s'affiche mal.")) { config.FrameScenes = disguise.FrameScenes = frame; touched = true; }
        Ui.EndCard();
        Ui.Join();
    }
}
