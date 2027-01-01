using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Annuler et rétablir les réglages en cours. En jeu, rien ne change avant « Appliquer ».
public sealed partial class Window
{
    private const int MostSteps = 50;
    private readonly List<Skin> past = new(), future = new();
    private Skin? settled; // derniers réglages retenus

    // Une étape par geste : un curseur ou une couleur qu'on fait glisser ne compte qu'une fois la souris relâchée.
    private void Remember()
    {
        var now = Draft();
        if (ReferenceEquals(now, settled) || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        if (settled != null && (now.Voice != settled.Voice || !now.Look.Equals(settled.Look) || !now.Outfit.Same(settled.Outfit)))
        {
            past.Add(settled);
            if (past.Count > MostSteps) past.RemoveAt(0);
            future.Clear();
        }

        settled = now;
    }

    private void Step(List<Skin> from, List<Skin> to)
    {
        if (from.Count == 0) return;
        to.Add(Draft());
        var next = from[^1];
        from.RemoveAt(from.Count - 1);
        Follow(next);
        settled = Draft();
    }

    // Petite flèche dans un cadre rouge, dans un coin de l'aperçu, seulement s'il y a quelque chose à annuler ou à rétablir.
    // Placée avant la zone de l'aperçu : un clic dessus ne fait pas tourner le personnage. Rend si elle est là, et survolée.
    private (bool Shown, bool Hot) UndoButton(Vector2 at, float side)
    {
        if (past.Count == 0 && future.Count == 0) return default;
        ImGui.SetCursorScreenPos(at);
        if (ImGui.InvisibleButton("##annuler", new Vector2(side))) Step(past, future);
        var hot = ImGui.IsItemHovered();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) Step(future, past);
        if (hot) ImGui.SetTooltip((past.Count > 0 ? "Annuler le dernier changement" : "Plus rien à annuler") + (future.Count > 0 ? "\nClic droit : rétablir" : string.Empty));
        return (true, hot);
    }

    private static void DrawUndo(ImDrawListPtr draw, Vector2 at, float side, bool hot, bool any)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var red = ImGui.GetColorU32(new Vector4(0.92f, 0.3f, 0.33f, !any ? 0.25f : hot ? 1 : 0.6f));
        var round = ImGui.GetStyle().FrameRounding;
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(hot ? Ui.Night(0.2f, 0.95f) : Ui.Night(0.09f, 0.82f)), round);
        draw.AddRect(at, at + new Vector2(side), red, round);
        var middle = at + new Vector2(side / 2);
        var radius = side * 0.27f;
        const float start = MathF.PI * 1.12f;
        draw.PathClear();
        draw.PathArcTo(middle, radius, start, MathF.PI * 2.45f, 20);
        draw.PathStroke(red, ImDrawFlags.None, 2 * scale);
        // Pointe au début de l'arc, dans le sens inverse des aiguilles d'une montre.
        var from = middle + new Vector2(MathF.Cos(start), MathF.Sin(start)) * radius;
        var ahead = new Vector2(MathF.Sin(start), -MathF.Cos(start));
        var across = new Vector2(-ahead.Y, ahead.X);
        draw.AddTriangleFilled(from + ahead * 5 * scale, from + across * 4.5f * scale, from - across * 4.5f * scale, red);
    }
}
