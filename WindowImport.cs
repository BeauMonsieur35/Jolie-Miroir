using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Lumina.Data;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Tenue importée d'Eorzea Collection (expérimental) : ses pièces sont retrouvées par leur nom exact dans les données du jeu.
public sealed partial class Window
{
    private sealed record Imported(string Title, Outfit Outfit, List<(Gear? Gear, string Name, string Note)> Lines);

    private readonly Browser browser = new();
    private Task<(Dictionary<string, uint> Items, Dictionary<string, byte> Dyes)>? names; // dans les quatre langues du jeu
    private PageOutfit? waiting;
    private Imported? imported;
    private bool importUp, stored;

    private static float SiteHigh => MathF.Round(62 * ImGuiHelpers.GlobalScale);

    // Gros bouton de la colonne de gauche, visible depuis toutes les pages.
    private void SiteButton(float width)
    {
        const string name = "Eorzea Collection", what = "Trouver une tenue";
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, SiteHigh);
        var pressed = ImGui.InvisibleButton("##eorzea", size);
        var hot = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Ui.StripColor with { W = ImGui.IsItemActive() ? 0.7f : hot ? 1 : 0.85f }), ImGui.GetStyle().FrameRounding);
        var ink = ImGui.GetColorU32(new Vector4(0.03f, 0.05f, 0.05f, 1));
        var small = ImGui.CalcTextSize(what);
        using (Ui.Heading())
        {
            var big = ImGui.CalcTextSize(name);
            var top = (size.Y - big.Y - small.Y) / 2;
            draw.AddText(new Vector2(MathF.Round(at.X + (width - big.X) / 2), MathF.Round(at.Y + top)), ink, name);
            at.Y += top + big.Y;
        }

        draw.AddText(new Vector2(MathF.Round(at.X + (width - small.X) / 2), MathF.Round(at.Y)), ink, what);
        if (hot) ImGui.SetTooltip("Expérimental. Ouvre le site dans une fenêtre, pour importer la tenue d'un glamour.\nLe jeu doit être en fenêtré ou en fenêtré sans bordure.");
        if (!pressed) return;
        names ??= Task.Run(ReadNames);
        if (browser.Open() is { } why) Plugin.Chat.Print(why, "Jolie-Miroir");
    }

    private static string Plain(string name) => Gear.Flat(name.Trim()).Replace('’', '\'');

    private static (Dictionary<string, uint>, Dictionary<string, byte>) ReadNames()
    {
        var (things, dyes) = (new Dictionary<string, uint>(), new Dictionary<string, byte>());
        var excel = Plugin.DataManager.Excel;
        foreach (var language in new[] { Language.English, Language.French, Language.German, Language.Japanese })
        {
            foreach (var item in excel.GetSheet<Item>(language))
                if (item.EquipSlotCategory.RowId != 0 && item.ModelMain != 0 && item.Name.ByteLength > 0) things.TryAdd(Plain(item.Name.ExtractText()), item.RowId);
            foreach (var face in excel.GetSheet<Glasses>(language))
                if (face.Model != 0 && face.Name.ByteLength > 0) things.TryAdd(Plain(face.Name.ExtractText()), ItemBook.FaceIds + face.RowId);
            foreach (var dye in excel.GetSheet<Stain>(language))
                if (dye.RowId is > 0 and < 256 && dye.Name.ByteLength > 0) dyes.TryAdd(Plain(dye.Name.ExtractText()), (byte)dye.RowId);
        }

        return (things, dyes);
    }

    // Les accessoires absents de la page sont retirés. Un vêtement absent reste celui du personnage, pour ne pas le déshabiller.
    private static Imported Match(ItemBook all, PageOutfit page, Dictionary<string, uint> items, Dictionary<string, byte> dyes, Outfit before, Look look)
    {
        var outfit = new Outfit { Weapons = before.Npc ? new() : before.Copy().Weapons };
        for (var slot = 5; slot <= ItemBook.Face; slot++) outfit.Gear[slot] = new Piece { Item = 0 };
        var lines = new List<(Gear?, string, string)>();
        var ring = false;
        foreach (var one in page.Pieces)
        {
            if (!items.TryGetValue(Plain(one.Name), out var id) || !all.ById.TryGetValue(id, out var gear))
            {
                lines.Add((null, one.Name, "Introuvable dans le jeu"));
                continue;
            }

            var piece = new Piece { Item = id };
            var notes = new List<string>();
            for (var i = 0; i < Math.Min(one.Dyes.Length, 2); i++)
            {
                if (!dyes.TryGetValue(Plain(one.Dyes[i]), out var dye)) continue; // « sans teinture », surtout
                if (i == 0) piece.Dye1 = dye;
                else piece.Dye2 = dye;
                notes.Add(all.Dyes.Find(d => d.Id == dye).Name ?? one.Dyes[i]);
            }

            if (gear.Slot < 0)
            {
                outfit.Weapons[gear.Category] = piece;
                notes.Add("seulement avec ce type d'arme");
            }
            else
            {
                var slot = gear.Slot == 8 && (ring || one.Slot.Contains("left", StringComparison.OrdinalIgnoreCase)) ? 9 : gear.Slot;
                ring |= slot == 8;
                outfit.Gear[slot] = piece;
                if (slot == 0) outfit.HatHidden = false;
                if (!all.Allows(gear, look.Race, look.Sex)) notes.Add("impossible pour cette race ou ce genre");
            }

            lines.Add((gear, gear.Name, string.Join(", ", notes)));
        }

        return new Imported(page.Title, outfit, lines);
    }

    // Dessinée à part : la grande fenêtre peut être fermée.
    public void DrawImport()
    {
        while (browser.Next() is { } page) waiting = page;
        draft ??= Restore() ?? Mine();
        if (waiting != null && draft != null && items() is { } all)
        {
            names ??= Task.Run(ReadNames);
            if (names.IsCompletedSuccessfully)
            {
                imported = Match(all, waiting, names.Result.Items, names.Result.Dyes, config.DraftOutfit, Draft().Look);
                (waiting, importUp, stored) = (null, true, false);
            }
            else if (names.IsFaulted)
            {
                Plugin.Log.Error(names.Exception!, "Noms des objets non lus");
                (waiting, names) = (null, null);
            }
        }

        if (imported is not { } now || draft == null || !Fonts.Ready(textFont)) return;
        var scale = ImGuiHelpers.GlobalScale;
        using var font = Fonts.Push(textFont, TextSize * scale);
        Ui.PushStyle();
        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.FirstUseEver, new Vector2(0.5f));
        if (importUp) { ImGui.SetNextWindowFocus(); importUp = false; }
        Escape.Watch("###joliemiroirimport", () => imported = null);
        var open = true;
        if (ImGui.Begin("###joliemiroirimport", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar))
        {
            Ui.Strip();
            Ui.PanelTitle("Tenue importée", Plugin.Flower("fleur_grand"));
            ImGui.Dummy(new Vector2(MathF.Round(430 * scale), 0));
            if (now.Title.Length > 0) ImGui.TextColored(Ui.Gold, now.Title.Length > 48 ? now.Title[..47] + "…" : now.Title);
            var side = MathF.Round(42 * scale);
            foreach (var (gear, name, note) in now.Lines)
            {
                var at = ImGui.GetCursorScreenPos();
                var draw = ImGui.GetWindowDrawList();
                draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Night(0.12f)), 5 * scale);
                if (gear != null) Picture(draw, gear.Icon, at, side);
                var line = ImGui.GetTextLineHeight();
                var down = note.Length > 0 ? (side - line * 2) / 2 : (side - line) / 2;
                draw.AddText(at + new Vector2(side + 9 * scale, down), ImGui.GetColorU32(Ui.Cream), name);
                if (note.Length > 0) draw.AddText(at + new Vector2(side + 9 * scale, down + line), ImGui.GetColorU32(gear == null || note.Contains("impossible") ? Warm : Ui.Muted), note);
                ImGui.Dummy(new Vector2(side + 9 * scale + MathF.Max(ImGui.CalcTextSize(name).X, ImGui.CalcTextSize(note).X), side + 2 * scale));
            }

            var any = now.Lines.Exists(l => l.Gear != null);
            ImGui.BeginDisabled(!any);
            if (Ui.GoldButton("Voir dans l'aperçu"))
            {
                Load(Worn(now), Part.Outfit);
                Open();
                page = GearPage;
                imported = null;
            }

            if (ImGui.IsItemHovered()) ImGui.SetTooltip("La met dans la fenêtre. En jeu, rien ne change avant « Appliquer ».");
            ImGui.SameLine();
            ImGui.BeginDisabled(stored);
            if (ImGui.Button(stored ? "Enregistrée" : "Enregistrer"))
            {
                Store(Worn(now), Part.Outfit);
                stored = true;
            }

            ImGui.EndDisabled();
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Annuler")) imported = null;
        }

        ImGui.End();
        Ui.PopStyle();
        if (!open) imported = null;
    }

    // Tenue seule ; l'apparence ne sert que de mannequin pour sa photo.
    private SavedSkin Worn(Imported from) => new()
    {
        Name = from.Title.Length > 0 ? from.Title : "Tenue importée", Part = Part.Outfit, Look = draft!.ToArray(), Outfit = from.Outfit.Copy(),
    };
}
