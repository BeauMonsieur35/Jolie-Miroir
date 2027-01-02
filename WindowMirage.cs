using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Fenêtre « Mirages », à la place de la coiffeuse du jeu : les planches, celle qui est ouverte, et tout ce qu'on peut y mettre.
public sealed partial class Window
{
    private const string MirageId = "###joliemiroirmirages";
    private static readonly string[] PlateSlots = { "Arme", "Main gauche", "Tête", "Torse", "Mains", "Jambes", "Pieds", "Oreilles", "Cou", "Poignets", "Anneau droit", "Anneau gauche" };
    private static readonly int[] LeftSlots = { 0, 2, 3, 4, 5, 6 }, RightSlots = { 1, 7, 8, 9, 10, 11 };
    private static readonly string[] MirageKinds = { "Tout", "Armes", "Tête", "Torse", "Mains", "Jambes", "Pieds", "Bijoux", "Tenues" };
    private static readonly Vector4 Copper = new(0xE0 / 255f, 0x93 / 255f, 0x5A / 255f, 1), CopperBack = new(0.071f, 0.039f, 0.027f, 0.98f);

    internal Mirages Dresser { get; set; } = null!;
    private int mirageKind, plateSlot = -1;
    private bool mirageJob, mirageLoved, mirageAdd, mirageNew = true; // mirageAdd : onglet « Ajouter » ; mirageNew : seulement ce qui n'est pas déjà en mirage
    private string mirageSearch = string.Empty, plateName = string.Empty;
    private Mirage? miragePick;
    private List<Mirage> mirageFound = new();
    private (object, object?, int, int, bool, bool, string, uint) mirageAsked;
    private Action? mirageLeave; // ce qui attend qu'on abandonne les changements

    private string? NameOf(int plate) => config.PlateNames.GetValueOrDefault(OwnId())?.GetValueOrDefault(plate);

    public void DrawMirages()
    {
        if (!Dresser.Open) { (miragePick, mirageLeave, plateSlot, mirageAdd) = (null, null, -1, false); return; }
        if (!Fonts.Ready(textFont) || !Fonts.Ready(titleFont) || !Fonts.Ready(headFont) || !Fonts.Ready(sectionFont)) return;
        (Ui.HeadFont, Ui.SectionFont) = (headFont, sectionFont);
        using var font = Fonts.Push(textFont, TextSize * ImGuiHelpers.GlobalScale);
        if (Dresser.Game) InCopper(DrawMirageReturn);
        else if (Dresser.Dialog) return; // la question du jeu serait derrière nous
        else if (mirageAdd) InCopper(DrawMirageWindow);
        else DrawMirageWindow();
    }

    // « Ajouter » et les fenêtres du jeu sont cuivrées, pour ne pas les confondre avec la coiffeuse.
    private static void InCopper(Action draw)
    {
        var (strip, back) = (Ui.StripColor, Ui.BackColor);
        (Ui.StripColor, Ui.BackColor) = (Copper, CopperBack);
        try { draw(); }
        finally { (Ui.StripColor, Ui.BackColor) = (strip, back); }
    }

    // Les fenêtres du jeu sont montrées : une petite barre cuivrée, au-dessus, ramène aux mirages.
    private void DrawMirageReturn()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Ui.PushStyle();
        Ui.PushFields();
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().Pos + Vector2.Max(Vector2.Zero, Dresser.BoxAt - new Vector2(0, 62 * scale)), ImGuiCond.Appearing);
        if (ImGui.Begin("Mirages###joliemiroirretour", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing))
        {
            Ui.Strip();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Dresser.Trouble ?? "Fenêtres du jeu");
            ImGui.SameLine();
            if (Ui.GoldButton("Revenir aux mirages")) Dresser.Back();
        }

        ImGui.End();
        Ui.PopFields();
        Ui.PopStyle();
    }

    private void DrawMirageWindow()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Ui.PushStyle();
        Ui.PushFields();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6) * scale);
        ImGui.SetNextWindowSize(Vector2.Min(new Vector2(1320, 730) * scale, ImGui.GetMainViewport().Size * 0.9f), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(1120, 620) * scale, new Vector2(4000, 4000));
        var shown = ImGui.Begin("Mirages" + MirageId, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse);
        Escape.Watch(MirageId, () => Leave(Dresser.Close));
        StayAhead();
        if (shown)
        {
            Ui.Strip();
            var pad = ImGui.GetStyle().WindowPadding;
            var size = ImGui.GetWindowSize();
            var head = MathF.Round(50 * scale);
            var at = ImGui.GetWindowPos();
            MoveWindow(new Vector2(size.X, head));
            using (Fonts.Push(titleFont, TitleSize * scale)) ImGui.GetWindowDrawList().AddText(at + new Vector2(pad.X + 4 * scale, MathF.Round((head - ImGui.GetFontSize()) / 2)), ImGui.GetColorU32(Ui.TitleInk), "Mirages");
            var frame = ImGui.GetFrameHeight();
            ImGui.SetCursorPos(new Vector2(size.X - frame - pad.X, MathF.Round((head - frame) / 2)));
            if (WindowSign('x', frame, "Fermer la coiffeuse")) Leave(Dresser.Close);
            const string game = "Fenêtres du jeu";
            ImGui.SetCursorPos(new Vector2(size.X - frame - pad.X - ImGui.CalcTextSize(game).X - 34 * scale, MathF.Round((head - frame) / 2)));
            if (ImGui.Button(game)) Dresser.ToGame(); // les changements en cours y restent
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Pour teindre, récupérer une pièce, ou appliquer un mirage directement à l'équipement.");
            if (Dresser.Trouble is { } trouble)
            {
                var wide = ImGui.CalcTextSize(trouble).X;
                ImGui.GetWindowDrawList().AddText(at + new Vector2((size.X - wide) / 2, MathF.Round((head - ImGui.GetFontSize()) / 2)), ImGui.GetColorU32(Warm), trouble);
            }

            var high = size.Y - head - pad.Y;
            var gap = MathF.Round(10 * scale);
            var (plates, middle) = (MathF.Round(220 * scale), MathF.Round(390 * scale));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, Ui.Night(0.105f));
            ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8 * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10) * scale);
            Column("planches", pad.X, plates, DrawPlates);
            Column("planche", pad.X + plates + gap, middle, DrawPlate);
            Column("coiffeuse", pad.X + plates + middle + gap * 2, size.X - pad.X * 2 - plates - middle - gap * 2, DrawDresser);
            ImGui.PopStyleVar(2);
            ImGui.PopStyleColor();
            DrawLeave();

            void Column(string id, float x, float wide, Action<float> inside)
            {
                ImGui.SetCursorPos(new Vector2(x, head));
                if (ImGui.BeginChild(id, new Vector2(wide, high), true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) inside(scale);
                ImGui.EndChild();
            }
        }

        ImGui.End();
        ImGui.PopStyleVar();
        Ui.PopFields();
        Ui.PopStyle();
    }

    private static void MirageTitle(string text)
    {
        using (Ui.Heading()) ImGui.TextColored(Ui.TitleInk, text);
    }

    // --- Changements pas encore enregistrés : on demande avant de les perdre.
    private void Leave(Action then)
    {
        if (!Dresser.Changed) { then(); return; }
        mirageLeave = then;
    }

    private void DrawLeave()
    {
        const string id = "Changements non enregistrés###quitterplanche";
        if (mirageLeave == null) return;
        if (!ImGui.IsPopupOpen(id)) ImGui.OpenPopup(id);
        ImGui.SetNextWindowPos(ImGui.GetWindowPos() + ImGui.GetWindowSize() / 2, ImGuiCond.Appearing, new Vector2(0.5f));
        if (!ImGui.BeginPopupModal(id, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove)) return;
        ImGui.TextUnformatted("Cette planche a des changements qui ne sont pas enregistrés.");
        if (Ui.GoldButton("Rester ici")) { mirageLeave = null; ImGui.CloseCurrentPopup(); }
        ImGui.SameLine();
        if (ImGui.Button("Abandonner les changements"))
        {
            var then = mirageLeave;
            mirageLeave = null;
            ImGui.CloseCurrentPopup();
            then?.Invoke();
        }

        ImGui.EndPopup();
    }

    // --- À gauche : les vingt planches.
    private void DrawPlates(float scale)
    {
        MirageTitle("Planches");
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        if (ImGui.BeginChild("liste", Vector2.Zero, false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            var wide = ImGui.GetContentRegionAvail().X;
            var high = MathF.Round(ImGui.GetFontSize() * 1.45f);
            var draw = ImGui.GetWindowDrawList();
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 1) * scale);
            for (var i = 0; i < Mirages.Plates; i++)
            {
                var plate = i;
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.InvisibleButton("##planche" + i, new Vector2(wide, high)) && Dresser.Ready && i != Dresser.Current) Leave(() => Dresser.Go(plate));
                var hot = ImGui.IsItemHovered();
                var on = Dresser.Ready && i == Dresser.Current;
                if (on || hot) draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(on ? Ui.Gold with { W = 0.26f } : Ui.Night(0.17f)), 5 * scale);
                var number = (i + 1).ToString();
                var y = (high - ImGui.GetFontSize()) / 2;
                draw.AddText(at + new Vector2(28 * scale - ImGui.CalcTextSize(number).X, y), ImGui.GetColorU32(Ui.Gold), number);
                var name = NameOf(i);
                draw.PushClipRect(at, at + new Vector2(wide - 4 * scale, high), true);
                draw.AddText(at + new Vector2(38 * scale, y), ImGui.GetColorU32(name != null || on ? Ui.Cream : Ui.Muted), name ?? "Planche " + number);
                draw.PopClipRect();
                if (hot) ImGui.SetTooltip((name != null ? name + "\n" : string.Empty) + "Clic droit : renommer, copier");
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6) * scale);
                if (ImGui.BeginPopupContextItem("##menu" + i)) { PlateMenu(plate, scale); ImGui.EndPopup(); }
                ImGui.PopStyleVar();
            }

            ImGui.PopStyleVar();
            Ui.SmoothScroll();
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private void PlateMenu(int plate, float scale)
    {
        if (ImGui.IsWindowAppearing()) { plateName = NameOf(plate) ?? string.Empty; ImGui.SetKeyboardFocusHere(); }
        ImGui.TextDisabled("Nom de la planche " + (plate + 1));
        ImGui.SetNextItemWidth(230 * scale);
        var done = ImGui.InputTextWithHint("##nom", "Planche " + (plate + 1), ref plateName, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if (Ui.GoldButton("OK") || done)
        {
            if (!config.PlateNames.TryGetValue(OwnId(), out var names)) config.PlateNames[OwnId()] = names = new();
            if (plateName.Trim() is { Length: > 0 } name) names[plate] = name;
            else names.Remove(plate);
            touched = true;
            ImGui.CloseCurrentPopup();
        }

        if (!Dresser.Ready || plate == Dresser.Current) return;
        if (ImGui.Selectable($"Copier sur « {NameOf(Dresser.Current) ?? "Planche " + (Dresser.Current + 1)} »")) Dresser.CopyFrom(plate);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Met les pièces de cette planche sur celle qui est ouverte.\nRien n'est gardé avant « Enregistrer ».");
    }

    // --- Au milieu : la planche ouverte, autour du personnage.
    private void DrawPlate(float scale)
    {
        MirageTitle(!Dresser.Ready ? "Ouverture…" : NameOf(Dresser.Current) ?? "Planche " + (Dresser.Current + 1));
        if (Dresser.Changed)
        {
            ImGui.SameLine();
            ImGui.TextColored(Ui.Gold, "modifiée");
        }

        var at = ImGui.GetCursorScreenPos();
        var room = ImGui.GetContentRegionAvail();
        var foot = MathF.Round(42 * scale);
        var high = room.Y - foot - 10 * scale;
        var side = MathF.Round(MathF.Min(54 * scale, high / 6 - 6 * scale));
        var step = (high - side) / 5;
        ImGui.BeginDisabled(!Dresser.Ready);
        for (var i = 0; i < 6; i++)
        {
            PlateBox(LeftSlots[i], at + new Vector2(0, MathF.Round(step * i)), side, scale);
            PlateBox(RightSlots[i], at + new Vector2(room.X - side, MathF.Round(step * i)), side, scale);
        }

        ImGui.EndDisabled();
        DrawMirageView(at + new Vector2(side + 8 * scale, 0), new Vector2(room.X - side * 2 - 16 * scale, high), scale);

        ImGui.SetCursorScreenPos(at + new Vector2(0, high + 10 * scale));
        var space = 6 * scale;
        var wide = MathF.Floor((room.X - space * 2) / 3);
        ImGui.BeginDisabled(!Dresser.Changed || Dresser.Saving);
        if (BigButton("Enregistrer", wide, true)) Dresser.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Le jeu demande confirmation, comme d'habitude.\nCette fenêtre se cache le temps de répondre.");
        ImGui.SameLine(0, space);
        if (BigButton("Annuler", wide, false)) Dresser.Undo();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Remet la planche comme elle est enregistrée.");
        ImGui.EndDisabled();
        ImGui.SameLine(0, space);
        ImGui.BeginDisabled(!Dresser.Ready || Dresser.Changed);
        if (BigButton("Appliquer", wide, false)) Dresser.Wear();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(Dresser.Changed ? "Enregistre d'abord la planche." : "Remet ton ensemble d'équipement en cours avec cette planche.");
    }

    private void PlateBox(int slot, Vector2 at, float side, float scale)
    {
        ImGui.SetCursorScreenPos(at);
        var pressed = ImGui.InvisibleButton("##case" + slot, new Vector2(side));
        var hot = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var piece = Dresser.Pieces[slot];
        var gear = Dresser.Ready && piece.Item != 0 ? items()?.ById.GetValueOrDefault(piece.Item) : null;
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(hot ? 0.24f : 0.15f)), 5 * scale);
        if (gear != null) { Picture(draw, gear.Icon, at, side); DyeDots(draw, gear, piece.Dye1, piece.Dye2, at, side, scale); }
        else if (slot >= 2 && SkinPanel.Icon(ItemBook.EmptyIcons[slot - 2]) is { } empty) draw.AddImage(empty, at, at + new Vector2(side), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.16f)));
        draw.AddRect(at, at + new Vector2(side), ImGui.GetColorU32(slot == plateSlot ? Ui.TitleInk : Ui.Night(0.27f)), 5 * scale, ImDrawFlags.None, slot == plateSlot ? 2 * scale : 1);
        if (pressed)
        {
            // Un second clic montre de nouveau tout.
            plateSlot = plateSlot == slot ? -1 : slot;
            mirageKind = plateSlot < 0 ? 0 : KindOfSlot(slot);
        }

        if (!hot) return;
        if (gear != null && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) Dresser.Remove(slot);
        ImGui.SetTooltip(gear == null ? PlateSlots[slot] + " : rien sur la planche" : $"{gear.Name}\n{PlateSlots[slot]}{DyeWords(piece.Dye1, piece.Dye2)}\nClic droit : retirer de la planche");
    }

    private static int KindOfSlot(int slot) => slot < 2 ? 1 : slot < 7 ? slot : 7;

    private void DrawMirageView(Vector2 at, Vector2 area, float scale)
    {
        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton("##vuemirage", area);
        ImGuiP.SetItemUsingMouseWheel();
        var io = ImGui.GetIO();
        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) Dresser.Center();
        else if (ImGui.IsItemActive() && io.MouseDelta.X != 0) Dresser.Turn(io.MouseDelta.X);
        if (ImGui.IsItemHovered() && io.MouseWheel != 0) Dresser.Zoom(-io.MouseWheel);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + area, ImGui.GetColorU32(Ui.Night(0.065f)), 8 * scale);
        if (Dresser.Picture() is not { } image)
        {
            const string wait = "Chargement…";
            draw.AddText(at + (area - ImGui.CalcTextSize(wait)) / 2, ImGui.GetColorU32(Ui.Muted), wait);
            return;
        }

        // L'image remplit le cadre ; ce qui dépasse est coupé.
        var size = image.Size * MathF.Max(area.X / image.Size.X, area.Y / image.Size.Y);
        var corner = at + (area - size) / 2;
        draw.PushClipRect(at, at + area, true);
        draw.AddImage(image.Image, corner, corner + size, Vector2.Zero, image.Uv);
        draw.PopClipRect();
    }

    // --- À droite : la coiffeuse et le bahut.
    private void DrawDresser(float scale)
    {
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var add = mirageAdd;
        if (Tab_("Coiffeuse", $"{Dresser.Used} / {Mirages.Room}", !add) && add)
        {
            (mirageAdd, miragePick) = (false, null);
            Dresser.Untry();
        }

        ImGui.SameLine(0, 24 * scale);
        if (Tab_("Ajouter", $"{Dresser.Prisms} prisme{(Dresser.Prisms > 1 ? "s" : string.Empty)}", add) && !add) (mirageAdd, miragePick) = (true, null);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Transformer en mirage une pièce de ton sac ou de ton arsenal.");
        ImGui.Dummy(new Vector2(1, 2 * scale));

        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 6) * scale);
        for (var i = 0; i < MirageKinds.Length; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorPosX() + ImGui.CalcTextSize(MirageKinds[i]).X + ImGui.GetStyle().FramePadding.X * 2 > right) ImGui.NewLine();
            }

            var on = i == mirageKind;
            ImGui.PushStyleColor(ImGuiCol.Button, on ? Ui.Gold with { W = 0.38f } : Ui.Night(0.155f));
            if (ImGui.Button(MirageKinds[i])) (mirageKind, plateSlot) = (i, -1);
            ImGui.PopStyleColor();
        }

        ImGui.PopStyleVar();

        const string fresh = "Cacher celles que j'ai déjà";
        var checks = ImGui.GetFrameHeight() * (add ? 1 : 2) + ImGui.CalcTextSize(add ? fresh : "Pour mon jobFavoris").X + (add ? 30 : 50) * scale;
        ImGui.PushID("mirages");
        Ui.Search("##recherche", ref mirageSearch, MathF.Max(120 * scale, ImGui.GetContentRegionAvail().X - checks));
        ImGui.PopID();
        ImGui.SameLine(0, 14 * scale);
        if (add) ImGui.Checkbox(fresh, ref mirageNew);
        else
        {
            ImGui.Checkbox("Pour mon job", ref mirageJob);
            ImGui.SameLine(0, 14 * scale);
            ImGui.Checkbox("Favoris", ref mirageLoved);
        }

        var list = MirageList();
        var foot = MathF.Round(66 * scale);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (ImGui.BeginChild("grille", new Vector2(0, ImGui.GetContentRegionAvail().Y - foot), false, ImGuiWindowFlags.NoScrollWithMouse)) MirageGrid(list, scale);
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        DrawMiragePick(scale, foot);

        bool Tab_(string name, string note, bool on)
        {
            var at = ImGui.GetCursorScreenPos();
            Vector2 size;
            using (Ui.Heading()) size = ImGui.CalcTextSize(name);
            var wide = size.X + (note.Length > 0 ? ImGui.CalcTextSize(note).X + 8 * scale : 0);
            var pressed = ImGui.InvisibleButton("##" + name, new Vector2(wide, size.Y + 8 * scale));
            var draw = ImGui.GetWindowDrawList();
            using (Ui.Heading()) draw.AddText(at, ImGui.GetColorU32(on ? Ui.TitleInk : ImGui.IsItemHovered() ? Ui.Cream : Ui.Muted), name);
            if (note.Length > 0) draw.AddText(at + new Vector2(size.X + 8 * scale, size.Y - ImGui.GetFontSize()), ImGui.GetColorU32(Ui.Muted), note);
            if (on) draw.AddRectFilled(at + new Vector2(0, size.Y + 5 * scale), at + new Vector2(wide, size.Y + 7 * scale), ImGui.GetColorU32(Ui.Gold));
            return pressed;
        }
    }

    private List<Mirage> MirageList()
    {
        uint job;
        unsafe { job = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance()->CurrentClassJobId; }
        var (add, all) = (mirageAdd, mirageAdd ? Dresser.Bags : Dresser.All);
        var fresh = add && mirageNew;
        var (mine, loved) = (!add && mirageJob, !add && mirageLoved);
        var asked = ((object)all, fresh ? (object?)Dresser.All : null, mirageKind, plateSlot, mine, loved, mirageSearch + "|" + (loved ? config.Favorites.Count : 0), job);
        if (asked.Equals(mirageAsked)) return mirageFound;
        mirageAsked = asked;
        var words = Gear.Flat(mirageSearch).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var have = fresh ? Dresser.All.Select(m => m.Gear.Id).ToHashSet() : null;
        return mirageFound = all.Where(m => Kind(m) && have?.Contains(m.Gear.Id) != true && (!mine || Dresser.ForJob(m.Gear)) && (!loved || config.Favorites.Contains(m.Gear.Id))
            && words.All(w => m.Gear.Plain.Contains(w, StringComparison.Ordinal))).ToList();

        bool Kind(Mirage m) => plateSlot >= 0 ? Mirages.Fits(m.Gear, plateSlot) : mirageKind switch
        {
            0 => true, 1 => m.Gear.Slot < 0, 7 => m.Gear.Slot >= 5, 8 => m.Set, _ => m.Gear.Slot == mirageKind - 2,
        };
    }

    private void MirageGrid(List<Mirage> list, float scale)
    {
        var size = ImGui.GetWindowSize();
        var space = MathF.Round(7 * scale);
        var side = MathF.Round(54 * scale);
        var step = side + space;
        var columns = Math.Max(1, (int)((size.X - ImGui.GetStyle().ScrollbarSize - 4 * scale + space) / step));
        var rows = (list.Count + columns - 1) / columns;
        var top = ImGui.GetCursorPos() + new Vector2(2 * scale);
        var first = Math.Max(0, (int)(ImGui.GetScrollY() / step));
        var last = Math.Min(list.Count, (first + (int)(size.Y / step) + 2) * columns);
        var draw = ImGui.GetWindowDrawList();
        for (var i = first * columns; i < last; i++)
        {
            var one = list[i];
            ImGui.SetCursorPos(top + new Vector2(i % columns * step, i / columns * step));
            var at = ImGui.GetCursorScreenPos();
            var pressed = ImGui.InvisibleButton("##m" + i, new Vector2(side));
            var hot = ImGui.IsItemHovered();
            draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(hot ? 0.28f : 0.15f)), 5 * scale);
            Picture(draw, one.Gear.Icon, at, side);
            DyeDots(draw, one.Gear, one.Dye1, one.Dye2, at, side, scale);
            var star = at + new Vector2(11 * scale, 11 * scale);
            var loved = config.Favorites.Contains(one.Gear.Id);
            var onStar = hot && Vector2.Distance(ImGui.GetIO().MousePos, star) < 12 * scale;
            if (loved || hot) Star(draw, star, (onStar ? 11 : 9) * scale, loved ? new Vector4(1, 0.9f, 0.25f, 1) : new Vector4(0.8f, 0.8f, 0.82f, onStar ? 1 : 0.65f));
            var worn = Dresser.Wears(one.Gear);
            if (one == miragePick) draw.AddRect(at - Vector2.One, at + new Vector2(side + 1), ImGui.GetColorU32(Ui.TitleInk), 5 * scale, ImDrawFlags.None, 2 * scale);
            if (worn)
            {
                // Déjà sur la planche : une coche.
                var gold = ImGui.GetColorU32(Ui.Gold);
                var tick = at + new Vector2(side - 17 * scale, side - 11 * scale);
                draw.AddRectFilled(at + new Vector2(side - 20 * scale), at + new Vector2(side), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.6f)), 5 * scale);
                draw.AddLine(tick, tick + new Vector2(4, 5) * scale, gold, 2.5f * scale);
                draw.AddLine(tick + new Vector2(4, 5) * scale, tick + new Vector2(12, -5) * scale, gold, 2.5f * scale);
            }

            if (pressed && onStar)
            {
                if (!config.Favorites.Remove(one.Gear.Id)) config.Favorites.Add(one.Gear.Id);
                touched = true;
            }
            else if (pressed) PickMirage(one);
            if (!hot) continue;
            if (onStar) { ImGui.SetTooltip(loved ? "Retirer des favoris" : "Ajouter aux favoris"); continue; }
            ImGui.SetTooltip($"{one.Gear.Name}\n{MirageWords(one)}\n{(one.From != null ? "Clic : essayer dans l'aperçu" : "Clic : mettre sur la planche")}");
        }

        ImGui.SetCursorPos(top);
        if (list.Count == 0) ImGui.TextDisabled(mirageAdd ? "Rien à transformer ici." : Dresser.All.Count == 0 ? "Lecture de la coiffeuse…" : "Aucun mirage ici.");
        else ImGui.Dummy(new Vector2(1, rows * step));
        Ui.SmoothScroll();
    }

    // Un clic suffit : un mirage va sur la planche, une pièce du sac se voit seulement dans l'aperçu.
    private void PickMirage(Mirage one)
    {
        var again = one == miragePick;
        miragePick = one;
        if (one.From != null)
        {
            if (again) { miragePick = null; Dresser.Untry(); }
            else Dresser.Try(one, Dresser.SlotOf(one.Gear, plateSlot));
            return;
        }

        // Déjà posée : un second clic ne la met pas aussi à l'autre main.
        if (WornAt(one) < 0) Dresser.Put(one, Dresser.SlotOf(one.Gear, plateSlot));
    }

    // Où cette pièce est posée ; -1 : nulle part. Pour un anneau, l'emplacement choisi compte seul.
    private int WornAt(Mirage one)
    {
        for (var i = 0; i < Mirages.Slots; i++)
            if (Mirages.Fits(one.Gear, i) && (plateSlot is not (10 or 11) || one.Gear.Slot != 8 || i == plateSlot) && Dresser.Pieces[i] == new PlatePiece(one.Gear.Id, one.Dye1, one.Dye2)) return i;
        return -1;
    }

    private string MirageWords(Mirage one) =>
        $"Niveau {one.Gear.Need}{DyeWords(one.Dye1, one.Dye2)}{(one.From is { } bag ? ((int)bag.Where < 4 ? ", dans le sac" : ", dans l'arsenal") + (bag.Damaged ? ", à réparer d'abord" : string.Empty) : one.Source == FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMiragePrismMiragePlateData.ItemSource.Cabinet ? ", dans le bahut" : one.Set ? ", mirage d'ensemble" : string.Empty)}"
        + (items() is { } book && !Mirages.Wearable(book, one.Gear) ? "\nTa race ou ton genre ne peut pas la porter." : string.Empty);

    private string DyeWords(byte one, byte two)
    {
        var names = new[] { one, two }.Where(d => d != 0).Select(d => items()?.Dyes.Find(x => x.Id == d).Name).Where(n => n != null).ToList();
        return names.Count == 0 ? string.Empty : ", teinte : " + string.Join(" et ", names);
    }

    // Comme dans le jeu : un rond par teinture possible, rempli si la pièce est teinte.
    private void DyeDots(ImDrawListPtr draw, Gear gear, byte one, byte two, Vector2 at, float side, float scale)
    {
        for (var i = 0; i < Math.Min(2, gear.Dyes); i++)
        {
            var dye = i == 0 ? one : two;
            var middle = at + new Vector2(side - 7 * scale, (7 + i * 12) * scale);
            var color = dye == 0 ? 0 : items()?.Dyes.Find(d => d.Id == dye).Color ?? 0;
            draw.AddCircleFilled(middle, 4.5f * scale, color != 0 ? color : ImGui.GetColorU32(new Vector4(0, 0, 0, 0.35f)), 16);
            draw.AddCircle(middle, 4.5f * scale, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.9f)), 16, 1.5f * scale);
        }
    }

    private void DrawMiragePick(float scale, float foot)
    {
        var at = ImGui.GetCursorScreenPos();
        var wide = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        draw.AddLine(at, at + new Vector2(wide, 0), ImGui.GetColorU32(Ui.Night(0.2f)));
        if (miragePick != null && !(mirageAdd ? Dresser.Bags : Dresser.All).Contains(miragePick)) miragePick = null;
        var side = foot - 12 * scale;
        var y = at.Y + 9 * scale;
        if (miragePick is not { } one)
        {
            draw.AddText(new Vector2(at.X, y + (side - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(Ui.Muted), mirageAdd ? "Clique sur une pièce pour l'essayer dans l'aperçu." : "Clique sur un mirage pour l'essayer sur la planche.");
            return;
        }

        var worn = one.From == null ? WornAt(one) : -1;
        var button = MathF.Round(130 * scale);
        Picture(draw, one.Gear.Icon, new Vector2(at.X, y), side);
        draw.PushClipRect(at, at + new Vector2(wide - button - 10 * scale, foot), true);
        draw.AddText(new Vector2(at.X + side + 10 * scale, y + 2 * scale), ImGui.GetColorU32(Ui.Cream), one.Gear.Name);
        draw.AddText(new Vector2(at.X + side + 10 * scale, y + 4 * scale + ImGui.GetFontSize()), ImGui.GetColorU32(Ui.Muted), MirageWords(one).Split('\n')[0]);
        draw.PopClipRect();
        ImGui.SetCursorScreenPos(new Vector2(at.X + wide - button, y + (side - 42 * scale) / 2));
        if (one.From is { } bag)
        {
            var why = bag.Damaged ? "Répare d'abord cette pièce." : Dresser.Prisms == 0 ? "Il te faut un prisme mirage." : Dresser.Used >= Mirages.Room ? "La coiffeuse est pleine." : null;
            ImGui.BeginDisabled(why != null || Dresser.Turning);
            if (BigButton("Transformer", button, true)) Dresser.Transform(one);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(why ?? "Utilise 1 prisme. La pièce quitte ton sac ou ton arsenal.\nLe jeu demande confirmation, comme d'habitude.");
            return;
        }

        if (worn < 0) return;
        ImGui.BeginDisabled(!Dresser.Ready);
        if (BigButton("Retirer", button, false)) Dresser.Remove(worn);
        ImGui.EndDisabled();
    }

    // --- Page des réglages.
    private void DrawMiragePage()
    {
        Ui.Columns();
        var on = config.Mirages;
        if (Ui.Card("Coiffeuse mirage", ref on, "Remplace la fenêtre de la coiffeuse du jeu par celle de Jolie-Miroir, avec les planches à côté. En essai : « Fenêtres du jeu » rend à tout moment celles du jeu.")) { config.Mirages = on; touched = true; }
        Ui.Note("Ouvre une coiffeuse dans le jeu : la fenêtre « Mirages » la remplace. Le nom des planches n'est visible que chez toi.");
        Ui.EndCard();
        Ui.Join();
    }
}
