using System.IO.Compression;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Où et comment obtenir un objet, déjà écrit en français. Fichier fabriqué dans Jolie-Auras (Provenance/Generateur)
// avec les données de FFXIV Teamcraft, licence MIT ; le même dans les deux plugins.
internal static class ItemSources
{
    public readonly record struct Way(string Title, string[] Lines);

    private static volatile Dictionary<uint, string>? table;
    private static bool asked;

    // Lu en arrière-plan, à la première pièce survolée.
    private static void Load()
    {
        asked = true;
        Task.Run(() =>
        {
            try
            {
                var read = new Dictionary<uint, string>(42000);
                using var stream = typeof(ItemSources).Assembly.GetManifestResourceStream("JolieMiroir.Provenance.objets.gz")!;
                using var lines = new StreamReader(new GZipStream(stream, CompressionMode.Decompress), Encoding.UTF8);
                while (lines.ReadLine() is { } line)
                    if (line.IndexOf('\t') is var cut and > 0 && uint.TryParse(line.AsSpan(0, cut), out var id)) read[id] = line[(cut + 1)..];
                table = read;
            }
            catch (Exception error) { Plugin.Log.Error(error, "Provenance des objets"); }
        });
    }

    public static List<Way> Of(uint item)
    {
        if (!asked) Load();
        if (table?.GetValueOrDefault(item) is not { } text) return new();
        return text.Split('\t').Select(block => block.Split('|')).Select(parts => new Way(parts[0], parts[1..])).ToList();
    }
}

public sealed partial class Window
{
    private const int MostWays = 3;

    // Bulle d'une pièce : son nom, ce qu'on en sait, sa provenance, puis ce que fait le clic droit.
    // above : l'emplacement, pour la rangée du haut ; era : l'extension, quand la liste est triée ainsi.
    private static void GearTip(Gear gear, string above = "", string era = "", List<Gear>? same = null, string twin = "", string click = "")
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.BeginTooltip();
        Ui.Strip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24);
        if (above.Length > 0) Words(above, Ui.Muted);
        using (Ui.Heading()) Words(gear.Name, Ui.TitleInk);
        var facts = string.Join("   ·   ", new[] { gear.Level > 1 ? $"Niveau d'objet {gear.Level}" : string.Empty, era }.Where(t => t.Length > 0));
        if (facts.Length > 0) Words(facts, Ui.Muted);
        if (gear.Dyes > 0)
        {
            // Les mêmes croix que sur l'icône.
            var line = ImGui.GetTextLineHeight();
            var arm = MathF.Round(line * 0.22f);
            var count = Math.Min(gear.Dyes, 2);
            for (var i = 0; i < count; i++) DyeCross(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos() + new Vector2(arm * 1.5f + i * arm * 3, MathF.Round(line / 2)), arm, i);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + arm * 3 * count + 4 * scale);
            Words(count == 1 ? "1 teinture possible" : "2 teintures possibles", Ui.Cream);
        }

        if (twin.Length > 0) Words(twin, Ui.Cream);

        // Les lunettes ne sont pas des objets : leurs numéros sont ceux d'une autre liste.
        if (gear.Slot is not (ItemBook.Face or ItemBook.Back))
        {
            var ways = ItemSources.Of(gear.Id);
            // Provenance inconnue : celle d'une pièce qui a le même aspect, en disant laquelle.
            var other = ways.Count == 0 ? same?.Find(o => ItemSources.Of(o.Id).Count > 0) : null;
            if (other != null) ways = ItemSources.Of(other.Id);
            if (ways.Count > 0)
            {
                Rule();
                if (other != null) Words("Pour la même en apparence : " + other.Name, Ui.Muted);
                for (var i = 0; i < Math.Min(ways.Count, MostWays); i++)
                {
                    if (i > 0) ImGui.Dummy(new Vector2(1, 2 * scale));
                    Words(ways[i].Title, Ui.TitleInk);
                    foreach (var text in ways[i].Lines) Words(text, Ui.Cream);
                }

                if (ways.Count > MostWays) Words("Aussi : " + string.Join(", ", ways.Skip(MostWays).Select(w => w.Title)), Ui.Muted);
            }
        }

        if (click.Length > 0)
        {
            Rule();
            Words(click, Ui.Muted);
        }

        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();

        static void Words(string text, Vector4 color)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextUnformatted(text);
            ImGui.PopStyleColor();
        }

        void Rule()
        {
            ImGui.Dummy(new Vector2(1, 2 * scale));
            ImGui.Separator();
            ImGui.Dummy(new Vector2(1, 2 * scale));
        }
    }
}
