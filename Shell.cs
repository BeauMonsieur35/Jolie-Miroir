using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Habillage de la fenêtre, comme dans Jolie-Auras : colonne de gauche, bandeau de la page, barre du bas et fenêtre réduite.
public sealed partial class Window
{
    private readonly IFontHandle sectionFont = Fonts.Make(Ui.SectionSize, true);
    private bool reduced; // réduite à une petite barre
    private Vector2 signAt; // milieu du bouton « - » de la grande fenêtre
    private string? refusal; // pourquoi « Appliquer » est impossible, à l'image d'avant

    // Une phrase sous le titre de chaque page.
    private static string About(int page) => page switch
    {
        0 => "Visible seulement sur ton écran",
        1 => "La forme du visage et ses signes distinctifs",
        2 => "La forme et la couleur des yeux",
        3 => "Toutes les coiffures, même celles à débloquer",
        4 => "Plusieurs maquillages à la fois",
        GearPage => "Survole une pièce pour l'essayer, clique pour la choisir",
        WeaponPage => "Celles de ton job en cours",
        SkinPage => "Tout ce que tu as enregistré",
        SurprisePage => "Un look au hasard",
        CoinPage => "L'apparence d'un PNJ au hasard, pour un temps",
        AutoPage => "Un skin selon le job, le lieu ou le moment",
        SparklePage => "L'effet joué quand ton apparence change",
        MiragePage => "La coiffeuse et ses planches dans une seule fenêtre",
        _ => "Les boutons près de la mini-carte et les options",
    };

    // Ouvre, ferme, ou rouvre en grand quand elle est réduite.
    public void Toggle()
    {
        if (IsOpen && reduced) reduced = false;
        else IsOpen = !IsOpen;
    }

    public void Open() => (IsOpen, reduced) = (true, false);

    private void Close() => (IsOpen, reduced) = (false, false);

    // Sans barre de titre, c'est le haut de la fenêtre qui la déplace.
    private static void MoveWindow(Vector2 size)
    {
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.InvisibleButton("##deplacer", size);
        ImGui.SetItemAllowOverlap();
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left)) ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
    }

    private void DrawReduced()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var high = MathF.Round(46 * scale);
        var frame = ImGui.GetFrameHeight();
        const string name = "Jolie-Miroir";
        var text = ImGui.CalcTextSize(name);
        var width = MathF.Round(56 * scale) + text.X + MathF.Round(18 * scale) + frame * 2 + MathF.Round(8 * scale);
        Ui.PushStyle();
        // Son « + » se trouve là où était le « - » : la souris n'a pas à bouger.
        ImGui.SetNextWindowPos(new Vector2(MathF.Round(signAt.X - width + 8 * scale + frame * 1.5f), MathF.Round(signAt.Y - high / 2)), ImGuiCond.Appearing);
        ImGui.SetNextWindowSize(new Vector2(width, high));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        var shown = ImGui.Begin("Jolie-Miroir###joliemiroirreduit", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings);
        ImGui.PopStyleVar();
        Escape.Watch("###joliemiroirreduit", Close);
        if (shown)
        {
            var at = ImGui.GetWindowPos();
            MoveWindow(new Vector2(width, high));
            var draw = ImGui.GetWindowDrawList();
            var head = at + new Vector2(MathF.Round(7 * scale), 0);
            if (Plugin.Flower("fleur_grand") is { } flower) draw.AddImage(flower, head, head + new Vector2(high));
            draw.AddText(new Vector2(at.X + MathF.Round(58 * scale), MathF.Round(at.Y + (high - text.Y) / 2)), ImGui.GetColorU32(Ui.Cream), name);
            var spot = at + new Vector2(width - frame - MathF.Round(8 * scale), MathF.Round((high - frame) / 2));
            ImGui.SetCursorScreenPos(spot);
            if (WindowSign('x', frame, "Fermer")) Close();
            ImGui.SetCursorScreenPos(spot - new Vector2(frame, 0));
            if (WindowSign('+', frame, "Rouvrir la fenêtre")) reduced = false;
        }

        ImGui.End();
        Ui.PopStyle();
    }

    private static bool WindowSign(char sign, float side, string tip)
    {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##signe" + sign, new Vector2(side));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        var ink = ImGui.GetColorU32(ImGui.IsItemHovered() ? Vector4.One : Ui.Muted);
        var middle = at + new Vector2(side / 2);
        var arm = side * 0.2f;
        var draw = ImGui.GetWindowDrawList();
        if (sign == 'x')
        {
            draw.AddLine(middle - new Vector2(arm), middle + new Vector2(arm), ink, 1.6f);
            draw.AddLine(middle + new Vector2(-arm, arm), middle + new Vector2(arm, -arm), ink, 1.6f);
            return pressed;
        }

        arm *= 1.3f;
        draw.AddLine(middle - new Vector2(arm, 0), middle + new Vector2(arm, 0), ink, 1.8f);
        if (sign == '+') draw.AddLine(middle - new Vector2(0, arm), middle + new Vector2(0, arm), ink, 1.8f);
        return pressed;
    }

    // --- Colonne de gauche : la fleur et le nom, puis les pages.
    private void DrawSide(float width, float height, float banner)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetWindowPos();
        var draw = ImGui.GetWindowDrawList();
        var round = ImGui.GetStyle().WindowRounding;
        draw.AddRectFilled(at + Vector2.One, at + new Vector2(width, height - 1), ImGui.GetColorU32(Ui.Night(0.045f)), round, ImDrawFlags.RoundCornersLeft);
        // Un reflet de la couleur du plugin, qui s'éteint vers le bas.
        var none = ImGui.GetColorU32(Ui.Gold with { W = 0 });
        var tint = ImGui.GetColorU32(Ui.Gold with { W = 0.07f });
        draw.AddRectFilledMultiColor(at + new Vector2(1, round), at + new Vector2(width, banner * 0.6f), none, none, tint, tint);
        draw.AddRectFilledMultiColor(at + new Vector2(1, banner * 0.6f), at + new Vector2(width, height * 0.45f), tint, tint, none, none);
        draw.AddLine(at + new Vector2(width, 1), at + new Vector2(width, height - 1), ImGui.GetColorU32(Ui.Night(0.16f)));

        var side = MathF.Round(66 * scale);
        var head = at + new Vector2(MathF.Round(7 * scale), MathF.Round(5 * scale));
        if (Plugin.Flower("fleur_grand") is { } flower) draw.AddImage(flower, head, head + new Vector2(side));
        using (Fonts.Push(titleFont, TitleSize * scale))
        {
            const string name = "Jolie-Miroir";
            var size = ImGui.CalcTextSize(name);
            draw.AddText(new Vector2(head.X + side + MathF.Round(4 * scale), MathF.Round(head.Y + side * 0.56f - size.Y / 2)), ImGui.GetColorU32(Ui.Cream), name);
        }

        var y = side + MathF.Round(8 * scale);
        ImGui.SetCursorPos(new Vector2(1, y));
        if (ImGui.BeginChild("menu", new Vector2(width - 2, height - y - 2))) DrawMenu(scale);
        ImGui.EndChild();
    }

    // --- Bandeau : titre et phrase de la page, réduire, fermer, et le trait lumineux.
    private void DrawBanner(float left, float height)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowPos();
        var at = window + new Vector2(left + 1, 0);
        var end = window.X + ImGui.GetWindowSize().X - 1;
        var draw = ImGui.GetWindowDrawList();
        var line = MathF.Round(height - 6 * scale);

        // Rien tout en haut : le coin arrondi de la fenêtre reste net.
        Glow(draw, at.X, end, window.Y + ImGui.GetStyle().WindowRounding, window.Y + line);

        var x = at.X + MathF.Round(24 * scale);
        var top = window.Y + MathF.Round(13 * scale);
        float low;
        using (Fonts.Push(titleFont, TitleSize * scale))
        {
            draw.AddText(new Vector2(x, window.Y + MathF.Round(16 * scale)), ImGui.GetColorU32(Ui.Cream), Pages[page].Name);
            low = window.Y + MathF.Round(16 * scale) + ImGui.GetFontSize();
        }

        // Dessous, ce qui empêche d'appliquer passe avant la phrase de la page.
        var (words, ink) = glamourer ? ("Glamourer est activé : désactive-le, il change aussi l'apparence.", Warm)
            : refusal != null ? (refusal, Warm)
            : ($"{About(page)}   ·   {disguise.Status}", Ui.Muted);
        draw.PushClipRect(at, new Vector2(end - 8 * scale, window.Y + height), true);
        draw.AddText(new Vector2(x, low + MathF.Round(3 * scale)), ImGui.GetColorU32(ink), words);
        draw.PopClipRect();

        var frame = ImGui.GetFrameHeight();
        var spot = new Vector2(end - frame - MathF.Round(13 * scale), window.Y + MathF.Round(13 * scale));
        ImGui.SetCursorScreenPos(spot);
        if (WindowSign('x', frame, "Fermer")) Close();
        signAt = spot + new Vector2(-frame / 2, frame / 2);
        ImGui.SetCursorScreenPos(spot - new Vector2(frame, 0));
        if (WindowSign('-', frame, "Réduire, pour voir ton personnage")) reduced = true;

        // Pages qui s'activent en entier.
        if (page != AutoPage && page != SparklePage) return;
        ImGui.SetCursorScreenPos(new Vector2(x, top - 1));
        Ui.Right = spot.X - frame - MathF.Round(16 * scale);
        Ui.Row("##module");
        var on = page == AutoPage ? config.AutoSkins : config.Sparkle;
        if (Ui.Switch(ref on))
        {
            if (page == AutoPage) config.AutoSkins = on;
            else config.Sparkle = on;
            touched = true;
        }

        Ui.Word(on ? "Activé" : "Désactivé", on ? Ui.Cream : Ui.Muted);
        ImGui.PopID();
    }

    // Bandeau : un reflet qui descend jusqu'au trait de lumière. Le trait, de plus en plus vif vers la droite, y monte en une longue vague.
    private static void Glow(ImDrawListPtr draw, float from, float to, float top, float y)
    {
        if (Theme.On) return; // un thème a son propre cadre : ni reflet ni trait
        var scale = ImGuiHelpers.GlobalScale;
        var wide = to - from;
        var columns = Math.Clamp((int)(wide / (6 * scale)), 24, 300);
        var rise = MathF.Round(18 * scale);
        var half = MathF.Max(1, 1.5f * scale) / 2;

        float Wave(float part)
        {
            var t = Math.Clamp((part - 0.5f) / 0.36f, 0, 1);
            return y - rise * t * t * t * (t * (6 * t - 15) + 10);
        }

        static float Light(float part) => part < 0.8f ? part * 0.75f : 0.6f + (part - 0.8f) * 2;

        // Le reflet, puis la lueur en dégradé, puis le trait et ses bords adoucis.
        Ribbon([0, 1], [0, 0.16f], (part, row) => row == 0 ? top : Wave(part), false);
        float[] far = [-18, -12, -7.5f, -4, 0, 4, 7.5f, 12, 18];
        Ribbon(far, [0, 0.03f, 0.1f, 0.22f, 0.36f, 0.22f, 0.1f, 0.03f, 0], (part, row) => Wave(part) + far[row] * scale, true);
        float[] near = [-half - 0.8f, -half, half, half + 0.8f];
        Ribbon(near, [0, 0.95f, 0.95f, 0], (part, row) => Wave(part) + near[row], true);

        // Une bande de couleur d'un seul tenant : aucune couture entre ses morceaux.
        void Ribbon(float[] rows, float[] alphas, Func<float, int, float> height, bool lit)
        {
            var count = rows.Length;
            var white = ImGui.GetFontTexUvWhitePixel();
            draw.PrimReserve(columns * (count - 1) * 6, (columns + 1) * count);
            var first = draw.VtxCurrentIdx;
            for (var c = 0; c <= columns; c++)
            {
                var part = c / (float)columns;
                for (var r = 0; r < count; r++)
                    draw.PrimWriteVtx(new Vector2(from + wide * part, height(part, r)), white, ImGui.GetColorU32(Ui.Gold with { W = alphas[r] * (lit ? Light(part) : 1) }));
            }

            for (var c = 0; c < columns; c++)
                for (var r = 0; r < count - 1; r++)
                {
                    var corner = (uint)(first + c * count + r);
                    foreach (var add in new[] { 0, count, count + 1, 0, count + 1, 1 }) draw.PrimWriteIdx((ushort)(corner + add));
                }
        }
    }

    // --- Barre du bas des pages avec aperçu : elle vaut pour toutes. preview : largeur de l'aperçu, « Enregistrer » et « Appliquer » sont dessous.
    private void DrawFoot(float left, float top, float height, float previewWide)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(window + new Vector2(left + 1, top), window + size - Vector2.One, ImGui.GetColorU32(Ui.Night(0.05f)), ImGui.GetStyle().WindowRounding, ImDrawFlags.RoundCornersBottomRight);
        draw.AddLine(window + new Vector2(left + 1, top), window + new Vector2(size.X - 1, top), ImGui.GetColorU32(Ui.Night(0.16f)));

        var skin = Draft();
        refusal = disguise.Blocked(skin.Look);
        var space = ImGui.GetStyle().ItemSpacing.X;
        float Wide(string text) { using (Ui.Heading()) return ImGui.CalcTextSize(text).X + MathF.Round(26 * scale); }

        // Juste après un Retirer ou un Reset, le même bouton rend ce qu'il a enlevé, jusqu'au prochain changement.
        var back = beforeReset != null && ReferenceEquals(skin, bare);
        var undo = back && !undressed;
        var redress = back && undressed;
        ImGui.SetCursorPos(new Vector2(left + MathF.Round(16 * scale), top + MathF.Round((height - 42 * scale) / 2)));
        if (BigButton(undo ? "Annuler" : "Reset", MathF.Max(Wide("Annuler"), Wide("Reset")), false, !undo))
        {
            if (undo) { Load(beforeReset!, exact: true); beforeReset = null; }
            else Strip();
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip(undo ? "Rend tout ce que le Reset vient d'enlever." : "Remet ton apparence à toi : race, visage, coiffure, couleurs, maquillage et voix.\nRetire les vêtements et les armes choisies. En jeu, rien ne change avant « Appliquer ».");
        ImGui.SameLine(0, space);
        ImGui.PushID("retirer");
        var npc = Locked && !redress;
        ImGui.BeginDisabled(npc);
        if (BigButton(redress ? "Annuler" : "Retirer les vêtements", Wide("Retirer les vêtements"), false))
        {
            if (redress) { Load(beforeReset!, exact: true); beforeReset = null; }
            else Undress();
        }

        ImGui.EndDisabled();
        ImGui.PopID();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(npc ? "Un PNJ ne se modifie pas." : redress ? "Remet les vêtements que tu viens de retirer." : "Retire tous les vêtements, les bijoux et les lunettes.\nLe personnage et ses armes restent. En jeu, rien ne change avant « Appliquer ».");
        ImGui.SameLine(0, space);
        // Sous l'aperçu, ou à la suite des autres boutons dans une petite fenêtre.
        var end = size.X - MathF.Round(16 * scale);
        ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), end - previewWide));
        DrawKeep(MathF.Max(Wide("Enregistrer"), MathF.Round((end - ImGui.GetCursorPosX() - space) / 2)), window.X + end);
        ImGui.SameLine(0, space);
        ImGui.BeginDisabled(refusal != null);
        if (BigButton("Appliquer", MathF.Max(60 * scale, end - ImGui.GetCursorPosX()), true)) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(skin));
        ImGui.EndDisabled();
        if ((refusal != null || disguise.Locks != null) && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(refusal ?? "Ce qui est verrouillé ne changera pas.\nLes cadenas sont dans le panneau des skins.");
    }

    // Relu toutes les deux secondes : parcourir tous les plugins à chaque image coûte cher.
    private void SeekGlamourer()
    {
        if (DateTime.UtcNow <= glamourerAt) return;
        glamourerAt = DateTime.UtcNow.AddSeconds(2);
        glamourer = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Glamourer" && p.IsLoaded);
    }
}
