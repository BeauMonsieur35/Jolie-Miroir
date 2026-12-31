using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace JolieMiroir;

// Skin en cours : une icône et son temps restant (copie, surprise) ou le signe infini, à déplacer à la souris. Clic droit : le skin d'avant.
internal sealed unsafe class TimerIcon(Config config, Disguise disguise) : IDisposable
{
    // Case d'un effet, dans l'unité du jeu : l'icône fait 24 × 32, son temps est dessous.
    private const float Wide = 24, High = 41, Step = 25;
    private const float Letters = 14;
    private readonly List<(Vector2 At, bool Shown)> slots = new();
    private Vector2? drag; // place pendant qu'on la glisse
    private bool forward = true; // sens de remplissage de la rangée
    private IFontHandle? font;
    private float made;

    public static Vector2 SizeOf(Config config) => new Vector2(Wide, High) * (Math.Clamp(config.TimerSize > 0 ? config.TimerSize : 34, 16, 150) / Wide);

    public void Dispose() => font?.Dispose();

    private IFontHandle Font(float size)
    {
        if (font != null && made == size) return font;
        font?.Dispose();
        made = size;
        return font = Plugin.PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, size));
    }

    // Les mêmes règles que Jolie-Auras. Cinématiques, photos et interface cachée : Dalamud s'en charge.
    private bool Hushed()
    {
        var c = Plugin.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.OccupiedInQuestEvent] || c[ConditionFlag.OccupiedInEvent]
            || c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene78]) return true;
        // Intermission en défi ou raid : le jeu cache son interface de combat sans lancer de cinématique.
        if (c[ConditionFlag.BoundByDuty] && Gone("_ActionBar") && Gone("_ParameterWidget")) return true;
        return config.TimerWhen switch { 1 => !c[ConditionFlag.InCombat], 2 => c[ConditionFlag.InCombat], _ => false };
    }

    private static bool Gone(string name)
    {
        var addon = MapButton.Find(name);
        return addon != null && !addon->IsVisible;
    }

    public void Draw()
    {
        if (!config.ShowTimer || disguise.Wanted == null || Hushed()) return;
        var loan = disguise.Loan;
        var from = disguise.From;
        if (config.TimerSpot == null || config.TimerSize <= 0) Settle();
        var scale = Math.Clamp(config.TimerSize, 16, 150) / Wide;
        var size = new Vector2(Wide, High) * scale;
        // Toujours entière dans l'écran, même s'il a changé de taille.
        var place = Vector2.Clamp(drag ?? config.TimerSpot!.Value, Vector2.Zero, Vector2.Max(Vector2.Zero, ImGui.GetMainViewport().Size - size));
        if (drag == null && SheetLabel.Covered(null, place, place + size)) return;
        var high = MathF.Max(1, MathF.Round(Letters * scale));
        var letters = Font(high);
        if (!Fonts.Ready(letters)) return;

        var at = ImGui.GetMainViewport().Pos + place;
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        var room = new Vector2(MathF.Ceiling(6 * scale)); // le temps dépasse un peu de la case
        var left = loan is { } ends ? ends.Until - DateTime.UtcNow : TimeSpan.Zero;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(at - room);
        ImGui.SetNextWindowSize(size + room * 2);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        var (over, clicked) = (false, false);
        if (ImGui.Begin("##joliemiroirchrono", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            ImGui.SetCursorScreenPos(at);
            ImGui.InvisibleButton("##chrono", size);
            over = ImGui.IsItemHovered();
            clicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            if (!config.TimerLocked && ImGui.IsItemActive() && (drag != null || ImGui.IsMouseDragging(ImGuiMouseButton.Left)))
                drag = drag == null ? place + ImGui.GetMouseDragDelta(ImGuiMouseButton.Left) : drag + ImGui.GetIO().MouseDelta;
            else if (drag != null)
            {
                (config.TimerSpot, drag) = (place, null);
                Plugin.PluginInterface.SavePluginConfig(config);
            }

            var draw = ImGui.GetWindowDrawList();
            Badge(draw, at, scale, over, from == Origin.Skin);
            if (Plugin.Flower(from switch { Origin.Surprise => "de", Origin.Copy => "baguette", _ => "masque" }) is { } picture)
            {
                var (middle, half) = (at + new Vector2(12, 16) * scale, new Vector2(10) * scale);
                draw.AddImage(picture, middle - half, middle + half);
            }

            if (loan == null) Endless(draw, at + new Vector2(12, 36.5f) * scale, scale);
            else
            {
                using var pushed = Fonts.Push(letters, high);
                var time = left.TotalSeconds >= 60 ? $"{MathF.Ceiling((float)left.TotalMinutes):0}m" : $"{MathF.Ceiling((float)left.TotalSeconds):0}s";
                var wide = ImGui.CalcTextSize(time) * (high / ImGui.GetFontSize());
                var text = new Vector2(MathF.Round(at.X + (size.X - wide.X) / 2), MathF.Round(at.Y + 37 * scale - wide.Y / 2));
                for (var x = -1; x <= 1; x++)
                    for (var y = -1; y <= 1; y++)
                        if (x != 0 || y != 0) draw.AddText(ImGui.GetFont(), high, text + new Vector2(x, y), ImGui.GetColorU32(new Vector4(0, 0, 0, x == 0 || y == 0 ? 0.9f : 0.55f)), time);
                draw.AddText(ImGui.GetFont(), high, text, 0xFFFFFFFF, time);
            }
        }

        ImGui.End();
        ImGui.PopStyleVar(3);

        if (over && drag == null)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Ui.Gold, from switch { Origin.Surprise => "Surprise", Origin.Copy => "Copie", _ => "Skin" });
            ImGui.TextUnformatted(loan == null ? "Sans durée" : left > TimeSpan.Zero ? $"Retour à ton skin dans {(int)left.TotalMinutes}:{left.Seconds:00}" : "Retour à ton skin dès que possible");
            ImGui.TextColored(Ui.Muted, disguise.Blocked(loan?.Back?.Look) ?? "Clic droit : retirer maintenant");
            if (!config.TimerLocked) ImGui.TextColored(Ui.Muted, "Glisse-la pour la déplacer");
            ImGui.EndTooltip();
        }

        if (clicked) Plugin.Framework.RunOnFrameworkThread(() => disguise.Remove());
    }

    // Signe infini, dessiné : toutes les polices ne l'ont pas.
    internal static void Endless(ImDrawListPtr draw, Vector2 middle, float scale, uint color = 0xFFFFFFFF, bool edge = true)
    {
        var line = new Vector2[40];
        for (var i = 0; i < line.Length; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / line.Length);
            line[i] = middle + new Vector2(cos, sin * cos * 1.15f) * (8 * scale / (1 + sin * sin));
        }

        if (edge) draw.AddPolyline(ref line[0], line.Length, 0xE6000000, ImDrawFlags.Closed, 1.7f * scale + 2);
        draw.AddPolyline(ref line[0], line.Length, color, ImDrawFlags.Closed, 1.7f * scale);
    }

    // Première fois : à la suite des effets divers, à leur taille. Ensuite, l'icône ne dépend plus d'eux.
    private void Settle()
    {
        var row = Row();
        var there = row != null && row->RootNode != null && row->Scale > 0;
        if (config.TimerSize <= 0) config.TimerSize = (int)MathF.Round(Wide * (there ? row->Scale : 1.4f * ImGuiHelpers.GlobalScale));
        config.TimerSpot ??= there ? new Vector2(row->X, row->Y) + Next(row) * row->Scale : ImGui.GetMainViewport().Size * new Vector2(0.5f, 0.25f);
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    // Les effets divers, s'ils ont leur propre rangée ; sinon celle de tous les effets.
    private AtkUnitBase* Row()
    {
        var others = MapButton.Find("_StatusCustom2");
        var all = MapButton.Find("_Status");
        if (others != null && others->IsVisible && Read(others)) return others;
        if (all != null && all->IsVisible && Read(all)) return all;
        var row = others != null ? others : all;
        if (row != null) Read(row);
        return row;
    }

    // Relit les cases de la rangée, dans l'ordre du jeu. Vrai si l'une montre un effet.
    private bool Read(AtkUnitBase* row)
    {
        slots.Clear();
        if (row->RootNode == null) return false;
        var found = new List<(uint Id, Vector2 At, bool Shown)>();
        ref var list = ref row->UldManager;
        for (var i = 0; i < list.NodeListCount; i++)
        {
            var node = list.NodeList[i];
            if (node == null || (uint)node->Type < 1000 || node->ParentNode != row->RootNode || node->Height is < 30 or > 60) continue;
            found.Add((node->NodeId, new Vector2(node->X, node->Y), node->IsVisible()));
        }

        foreach (var (_, at, shown) in found.OrderBy(f => f.Id)) slots.Add((at, shown));
        return slots.Exists(s => s.Shown);
    }

    // Première case libre après le dernier effet.
    private Vector2 Next(AtkUnitBase* row)
    {
        var (first, last) = (slots.FindIndex(s => s.Shown), slots.FindLastIndex(s => s.Shown));
        if (first < 0) return slots.Count == 0 ? Vector2.Zero : Inside(slots[forward ? 0 : ^1].At) ? slots[forward ? 0 : ^1].At : Vector2.Zero;
        forward = first <= slots.Count - 1 - last;
        var (end, free) = forward ? (slots[last].At, last + 1) : (slots[first].At, first - 1);
        if (free >= 0 && free < slots.Count && Inside(slots[free].At) && !Taken(slots[free].At)) return slots[free].At;
        // Case pas encore placée par le jeu : dans le prolongement des autres.
        var before = forward ? last - 1 : first + 1;
        var way = last > first && before >= 0 && before < slots.Count && slots[before].At is var other && other.Y == end.Y && other.X != end.X ? MathF.Sign(end.X - other.X) : 1;
        return end + new Vector2(Step * way, 0);

        bool Taken(Vector2 at) => slots.Exists(s => s.Shown && MathF.Abs(s.At.X - at.X) < Wide / 2 && MathF.Abs(s.At.Y - at.Y) < High / 2);
        bool Inside(Vector2 at) => at.X >= 0 && at.Y >= 0 && at.X < row->RootNode->Width && at.Y < row->RootNode->Height;
    }

    // Le blason des effets du jeu : bleu pour un skin, bleu ardoise pour une surprise ou une copie.
    private static void Badge(ImDrawListPtr draw, Vector2 at, float scale, bool bright, bool blue)
    {
        Vector2[] shape = [P(12, 2.4f), P(21.6f, 6.3f), P(22.8f, 8), P(22.8f, 25.4f), P(20.9f, 27.3f), P(3.1f, 27.3f), P(1.2f, 25.4f), P(1.2f, 8), P(2.4f, 6.3f)];
        uint top = blue ? Tone(0.14f, 0.33f, 0.54f) : Tone(0.25f, 0.31f, 0.45f), low = blue ? Tone(0.05f, 0.11f, 0.2f) : Tone(0.08f, 0.1f, 0.16f);
        draw.AddConvexPolyFilled(ref shape[0], shape.Length, top);
        draw.AddRectFilledMultiColor(P(1.8f, 9), P(22.2f, 26), top, top, low, low);
        draw.AddRectFilled(P(3.1f, 26), P(20.9f, 27), low);
        draw.AddPolyline(ref shape[0], shape.Length, 0xFF0E120B, ImDrawFlags.Closed, MathF.Max(2, 1.9f * scale));
        draw.AddPolyline(ref shape[0], shape.Length, blue ? Tone(0.49f, 0.77f, 0.96f) : Tone(0.66f, 0.76f, 0.94f), ImDrawFlags.Closed, MathF.Max(1, 0.8f * scale));

        Vector2 P(float x, float y) => at + new Vector2(x, y) * scale;
        uint Tone(float r, float g, float b) => ImGui.GetColorU32(new Vector4(r, g, b, 1) * (bright ? new Vector4(1.2f, 1.2f, 1.2f, 1) : Vector4.One));
    }
}
