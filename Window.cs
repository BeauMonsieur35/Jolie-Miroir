using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Fenêtre du plugin, sur le modèle des réglages de Jolie-Auras : bandeau, menu à gauche, cartes à droite.
public sealed class Window : IDisposable
{
    private const float TextSize = 20, TitleSize = 26;
    private static readonly (string Group, string Name)[] Pages = { ("Personnage", "Apparence"), ("Interface", "Bouton de la carte") };

    private readonly Config config;
    private readonly Disguise disguise;
    private readonly Preview preview;
    private IFontHandle? textFont, titleFont;
    private int page;
    private int race = 1, clan, sex;
    private bool chosen, touched;

    public bool IsOpen;

    public Window(Config config, Disguise disguise, Preview preview) => (this.config, this.disguise, this.preview) = (config, disguise, preview);

    public void Dispose()
    {
        textFont?.Dispose();
        titleFont?.Dispose();
        Ui.HeadFont?.Dispose();
        Ui.HeadFont = null;
    }

    public void Draw()
    {
        if (!IsOpen) return;
        textFont ??= Fonts.Make(TextSize);
        titleFont ??= Fonts.Make(TitleSize, true);
        Ui.HeadFont ??= Fonts.Make(Ui.HeadSize, true);
        var scale = ImGuiHelpers.GlobalScale;
        using var font = Fonts.Push(textFont, TextSize * scale);

        Ui.PushStyle();
        Ui.PushFields();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 4) * scale);
        ImGui.SetNextWindowSize(new Vector2(1080, 720) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(720, 420) * scale, new Vector2(4000, 4000));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var shown = ImGui.Begin("Jolie-Miroir###joliemiroir", ref IsOpen, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse);
        ImGui.PopStyleVar();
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
                if (page == 0) DrawLook();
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

        using (Fonts.Push(titleFont!, TitleSize * scale))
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
                using (Ui.Heading()) draw.AddText(title, ImGui.GetColorU32(Ui.Muted), group);
                ImGui.Dummy(new Vector2(1, ImGui.GetFontSize() + 5 * scale));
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
    }

    private void DrawLook()
    {
        if (!chosen) StartFromMine();
        Ui.Split();
        Ui.Card("Race", "Visible par toi seule. Tes vraies données ne changent pas.");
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

        var look = new Look((byte)(race * 2 - 1 + clan), (byte)sex);
        var blocked = disguise.Blocked();
        Ui.Card("Mon personnage");
        Ui.Row("##actions");
        Ui.FromLeft = true;
        ImGui.BeginDisabled(blocked != null);
        if (Ui.PlaceButton("Appliquer")) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(look));
        if (Ui.PlaceButton("Vraie apparence")) Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(null));
        ImGui.EndDisabled();
        Ui.EndRow();
        Ui.Note(blocked ?? disguise.Status);
        if (Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Glamourer" && p.IsLoaded))
            Ui.Note("Glamourer est activé : désactive-le, il change aussi l'apparence.", new Vector4(1, 0.7f, 0.2f, 1));
        Ui.EndCard();

        Ui.SecondColumn();
        Ui.Card("Aperçu", "Glisse la souris pour tourner, molette pour zoomer.");
        DrawPreview(look);
        Ui.EndCard();
        Ui.Join();
    }

    private void DrawPreview(Look look)
    {
        preview.Ask(look);
        var at = ImGui.GetCursorScreenPos();
        var area = new Vector2(MathF.Max(80, Ui.Right - at.X), 540 * ImGuiHelpers.GlobalScale);
        ImGui.InvisibleButton("##apercu", area);
        ImGuiP.SetItemUsingMouseWheel(); // la molette zoome sans faire défiler la page
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + area, ImGui.GetColorU32(Ui.Night(0.065f)), 8 * ImGuiHelpers.GlobalScale);
        if (preview.Picture() is not { } picture)
        {
            const string wait = "Chargement…";
            draw.AddText(at + (area - ImGui.CalcTextSize(wait)) / 2, ImGui.GetColorU32(Ui.Muted), wait);
            return;
        }

        var io = ImGui.GetIO();
        if (ImGui.IsItemActive() && io.MouseDelta.X != 0) preview.Turn(io.MouseDelta.X);
        if (ImGui.IsItemHovered() && io.MouseWheel != 0) preview.Zoom(io.MouseWheel);
        var size = picture.Size * MathF.Min(area.X / picture.Size.X, area.Y / picture.Size.Y);
        var corner = at + (area - size) / 2;
        draw.AddImage(picture.Image, corner, corner + size, Vector2.Zero, picture.Uv);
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
        Ui.Join();
    }

    // Au départ, les choix sont ceux du vrai personnage.
    private unsafe void StartFromMine()
    {
        var player = Control.GetLocalPlayer();
        if (player == null) return;
        ref var mine = ref player->DrawData.CustomizeData;
        chosen = true;
        if (!new Look(mine.Tribe, mine.Sex).Valid) return;
        (race, clan, sex) = ((mine.Tribe + 1) / 2, (mine.Tribe + 1) % 2, mine.Sex);
    }

    private string RaceName(int id) => Plugin.DataManager.GetExcelSheet<Race>().GetRowOrDefault((uint)id) is { } row ? (sex == 0 ? row.Masculine : row.Feminine).ExtractText() : string.Empty;
    private string ClanName(int id) => Plugin.DataManager.GetExcelSheet<Tribe>().GetRowOrDefault((uint)id) is { } row ? (sex == 0 ? row.Masculine : row.Feminine).ExtractText() : string.Empty;
}
