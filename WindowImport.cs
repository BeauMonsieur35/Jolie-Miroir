using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Lumina.Data;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Tenue importée d'Eorzea Collection (expérimental) : ses pièces sont retrouvées par leur nom exact dans les données du jeu.
public sealed partial class Window
{
    private readonly Browser browser = new();
    private Task<(Dictionary<string, uint> Items, Dictionary<string, byte> Dyes)>? names; // dans les quatre langues du jeu
    private PageOutfit? waiting;
    private SavedSkin? imported; // la dernière, pour proposer son nom à l'enregistrement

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

    // Une arme de la page ne sert qu'aux jobs qui la tiennent ; les autres gardent celle qu'ils ont (now).
    // Les accessoires absents de la page sont retirés. Un vêtement absent reste celui du personnage, pour ne pas le déshabiller.
    private static (Outfit Outfit, List<string> Missing, bool Any) Match(ItemBook all, PageOutfit page, Dictionary<string, uint> items, Dictionary<string, byte> dyes, Dictionary<uint, Piece> now)
    {
        var outfit = new Outfit { Weapons = now, Arms = new() };
        for (var slot = 5; slot <= ItemBook.Face; slot++) outfit.Gear[slot] = new Piece { Item = 0 };
        var missing = new List<string>();
        var ring = false;
        foreach (var one in page.Pieces)
        {
            if (!items.TryGetValue(Plain(one.Name), out var id) || !all.ById.TryGetValue(id, out var gear))
            {
                missing.Add(one.Name);
                continue;
            }

            var piece = new Piece { Item = id };
            // D'autres étiquettes se glissent parmi les teintures (« Seasonal Item », « Optional ») : elles ne comptent pas.
            var tags = one.Dyes.Where(d => d.Contains("Undyed", StringComparison.OrdinalIgnoreCase) || dyes.ContainsKey(Plain(d))).Take(2).ToList();
            for (var i = 0; i < tags.Count; i++)
            {
                if (!dyes.TryGetValue(Plain(tags[i]), out var dye)) continue; // sans teinture
                if (i == 0) piece.Dye1 = dye;
                else piece.Dye2 = dye;
            }

            if (gear.Slot < 0) outfit.SetArm(gear.Category, piece);
            else
            {
                var slot = gear.Slot == 8 && (ring || one.Slot.Contains("left", StringComparison.OrdinalIgnoreCase)) ? 9 : gear.Slot;
                ring |= slot == 8;
                outfit.Gear[slot] = piece;
                if (slot == 0) outfit.HatHidden = false;
            }
        }

        return (outfit, missing, missing.Count < page.Pieces.Length);
    }

    // Dès l'import, la tenue va dans l'aperçu ; la flèche « Annuler » remet celle d'avant. En jeu, rien ne change avant « Appliquer ».
    // Suivi à part : la grande fenêtre peut être fermée.
    public void TakeImport()
    {
        while (browser.Next() is { } page) waiting = page;
        if (waiting == null || items() is not { } all) return;
        draft ??= Restore() ?? Mine();
        if (draft == null) return;
        names ??= Task.Run(ReadNames);
        if (names.IsFaulted)
        {
            Plugin.Log.Error(names.Exception!, "Noms des objets non lus");
            (waiting, names) = (null, null);
            return;
        }

        if (!names.IsCompletedSuccessfully) return;
        var (outfit, missing, any) = Match(all, waiting, names.Result.Items, names.Result.Dyes, ArmsNow());
        var title = waiting.Title.Length > 30 ? waiting.Title[..30].Trim() : waiting.Title;
        waiting = null;
        if (missing.Count > 0) Plugin.Chat.Print("Introuvable dans le jeu : " + string.Join(", ", missing), "Jolie-Miroir");
        if (!any) return;
        imported = new SavedSkin { Name = title, Part = Part.Outfit, Look = draft.ToArray(), Outfit = outfit };
        Load(imported, Part.Outfit);
        Open();
        page = GearPage;
    }
}
