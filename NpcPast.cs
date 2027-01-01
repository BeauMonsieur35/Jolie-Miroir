using Dalamud.Game;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Une version d'un PNJ : son apparence, ses pièces et ses armes au format du jeu.
public sealed record NpcForm(string Era, byte[] Look, ulong[] Gear, ulong Main, ulong Off, bool VisorUp, float Size);

// Toutes les tenues qu'un PNJ a portées, lues dans les fiches du jeu.
public static class NpcPast
{
    private const int Often = 3; // une tenue vue moins de trois fois est un déguisement ou une scène unique
    private const int Most = 12;
    private const int MostFaces = 4; // au-delà, le nom est celui de plusieurs personnes

    internal static readonly string[] Eras = { "ARR", "HW", "SB", "ShB", "EW", "DT" };
    // Les fiches sont numérotées dans l'ordre des mises à jour : première fiche de chaque extension, d'après leurs quêtes.
    private static readonly uint[] Starts = { 1011700, 1018000, 1026500, 1036000, 1046200 };

    // look : apparence de celui qu'on a copié ; seuls ceux de même race, clan et genre sont lui.
    public static List<NpcForm> Of(IDataManager data, string name, byte[] look)
    {
        var sheets = data.GetExcelSheet<ENpcBase>();
        var found = new Dictionary<string, List<(uint Id, NpcForm Form)>>();
        foreach (var person in data.GetExcelSheet<ENpcResident>())
        {
            var called = person.Singular.ExtractText();
            // Une minuscule : un métier (« marchand »), pas une personne.
            if (called.Length == 0 || !char.IsUpper(called[0]) || !called.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (sheets.GetRowOrDefault(person.RowId) is not { } npc || Read(npc, person.RowId) is not { } form) continue;
            if (form.Look[0] != look[0] || form.Look[1] != look[1] || form.Look[4] != look[4]) continue;
            var key = Key(form.Look, form.Gear);
            if (!found.TryGetValue(key, out var same)) found[key] = same = new();
            same.Add((person.RowId, form));
        }

        var kept = found.Values.Where(f => f.Count >= Often).OrderByDescending(f => f.Count).Take(Most).OrderBy(f => f[0].Id).ToList();
        if (kept.Select(f => f[0].Form.Look[5]).Distinct().Count() > MostFaces) return new();
        // La même tenue avec son arme, si une fiche la donne ; l'extension reste celle de sa première apparition.
        return kept.Select(f => (f.Find(x => x.Form.Main != 0) is { Form: not null } armed ? armed.Form : f[0].Form) with { Era = f[0].Form.Era }).ToList();
    }

    public static int EraRank(string era) => Array.IndexOf(Eras, era);

    // Ces personnes, trouvées par leur nom français, avec leurs tenues habituelles. Leur nom est rendu dans la langue du jeu.
    public static List<(string Name, List<NpcForm> Forms)> Stars(IDataManager data, string[] names)
    {
        var wanted = names.ToDictionary(n => n, _ => new List<(uint Id, NpcForm Form)>(), StringComparer.OrdinalIgnoreCase);
        var sheets = data.GetExcelSheet<ENpcBase>();
        foreach (var person in data.GetExcelSheet<ENpcResident>(ClientLanguage.French))
            if (wanted.TryGetValue(person.Singular.ExtractText(), out var mine) && sheets.GetRowOrDefault(person.RowId) is { } npc && Read(npc, person.RowId) is { } form && Look.Check(form.Look))
                mine.Add((person.RowId, form));

        var here = data.GetExcelSheet<ENpcResident>();
        var made = new List<(string, List<NpcForm>)>();
        foreach (var (name, all) in wanted)
        {
            if (all.Count == 0) continue;
            // Sa race, son clan et son genre les plus fréquents : le reste est un déguisement, ou quelqu'un du même nom.
            var self = all.GroupBy(x => (x.Form.Look[0], x.Form.Look[4], x.Form.Look[1])).MaxBy(g => g.Count())!;
            var looks = self.GroupBy(x => Key(x.Form.Look, x.Form.Gear)).OrderByDescending(g => g.Count()).Select(g => g.ToList()).ToList();
            // Rarement vu : seulement son apparence la plus fréquente.
            var often = looks.Where(f => f.Count >= Often).Take(Most).ToList();
            var forms = (often.Count > 0 ? often : looks.Take(1).ToList())
                .Select(f => (f.Find(x => x.Form.Main != 0) is { Form: not null } armed ? armed.Form : f[0].Form) with { Era = f[0].Form.Era }).ToList();
            var called = here.GetRowOrDefault(self.First().Id)?.Singular.ExtractText();
            made.Add((string.IsNullOrEmpty(called) ? name : called, forms));
        }

        return made;
    }

    // Ce qui se voit : le visage, la coiffure et les cinq grandes pièces.
    public static string Key(byte[] look, IReadOnlyList<ulong> gear) => $"{look[5]} {look[6]} {string.Join(' ', gear.Take(5).Select(g => g & 0xFFFFFF))}";

    // Taille de chaque PNJ, d'après la fiche qui lui ressemble : même tenue, sinon même apparence. Sans fiche : normale.
    public static float[] Sizes(IDataManager data, IReadOnlyList<(byte[] Look, string Key)> wanted)
    {
        var (dressed, alike) = (wanted.Select(_ => new List<float>()).ToArray(), wanted.Select(_ => new List<float>()).ToArray());
        var faces = wanted.Select(w => (w.Look[4], w.Look[1], w.Look[5])).ToHashSet();
        foreach (var npc in data.GetExcelSheet<ENpcBase>())
        {
            if (!faces.Contains(((byte)npc.Tribe.RowId, npc.Gender, npc.Face)) || Read(npc, npc.RowId) is not { } form) continue;
            var key = Key(form.Look, form.Gear);
            for (var i = 0; i < wanted.Count; i++)
            {
                var look = wanted[i].Look;
                if (look[4] != form.Look[4] || look[1] != form.Look[1]) continue;
                if (wanted[i].Key == key) dressed[i].Add(form.Size);
                if (look.AsSpan().SequenceEqual(form.Look)) alike[i].Add(form.Size);
            }
        }

        return dressed.Select((sizes, i) => Most(sizes) ?? Most(alike[i]) ?? 1).ToArray();

        static float? Most(List<float> sizes) => sizes.Count == 0 ? null : sizes.GroupBy(s => s).MaxBy(g => g.Count())!.Key;
    }

    private static NpcForm? Read(ENpcBase npc, uint id)
    {
        if (npc.ModelChara.RowId != 0 || npc.Race.RowId is 0 or > 8 || npc.Tribe.RowId is 0 or > 16) return null;
        var look = new[]
        {
            (byte)npc.Race.RowId, npc.Gender, npc.BodyType, npc.Height, (byte)npc.Tribe.RowId, npc.Face, npc.HairStyle, npc.HairHighlight, npc.SkinColor,
            npc.EyeHeterochromia, npc.HairColor, npc.HairHighlightColor, npc.FacialFeature, npc.FacialFeatureColor, npc.Eyebrows, npc.EyeColor, npc.EyeShape,
            npc.Nose, npc.Jaw, npc.Mouth, npc.LipColor, npc.BustOrTone1, npc.ExtraFeature1, npc.ExtraFeature2OrBust, npc.FacePaint, npc.FacePaintColor,
        };
        var set = npc.NpcEquip.RowId != 0 ? npc.NpcEquip.ValueNullable : null;
        var gear = GearOf(npc);
        if (gear[1] == 0) return null; // fiche sans tenue
        return new NpcForm(EraOf(id), look, gear, Arm(npc.ModelMainHand, set?.ModelMainHand, npc.DyeMainHand.RowId, npc.Dye2MainHand.RowId),
            Arm(npc.ModelOffHand, set?.ModelOffHand, npc.DyeOffHand.RowId, npc.Dye2OffHand.RowId), npc.Visor, Size.Sane(npc.Scale));

        static ulong Arm(ulong own, ulong? other, uint dye1, uint dye2)
        {
            var model = own is 0 or uint.MaxValue or ulong.MaxValue ? other ?? 0 : own;
            return model is 0 or uint.MaxValue or ulong.MaxValue ? 0 : model & 0xFFFFFFFFFFFF | (ulong)(byte)dye1 << 48 | (ulong)(byte)dye2 << 56;
        }
    }

    public static string EraOf(uint id) => Eras[Starts.Count(s => id >= s)];

    // Les dix pièces d'une fiche. Sans pièce à elle, la fiche renvoie à une tenue rangée ailleurs.
    public static ulong[] GearOf(ENpcBase npc)
    {
        var set = npc.NpcEquip.RowId != 0 ? npc.NpcEquip.ValueNullable : null;
        return new[]
        {
            Piece(npc.ModelHead, set?.ModelHead, npc.DyeHead.RowId, npc.Dye2Head.RowId),
            Piece(npc.ModelBody, set?.ModelBody, npc.DyeBody.RowId, npc.Dye2Body.RowId),
            Piece(npc.ModelHands, set?.ModelHands, npc.DyeHands.RowId, npc.Dye2Hands.RowId),
            Piece(npc.ModelLegs, set?.ModelLegs, npc.DyeLegs.RowId, npc.Dye2Legs.RowId),
            Piece(npc.ModelFeet, set?.ModelFeet, npc.DyeFeet.RowId, npc.Dye2Feet.RowId),
            Piece(npc.ModelEars, set?.ModelEars, npc.DyeEars.RowId, npc.Dye2Ears.RowId),
            Piece(npc.ModelNeck, set?.ModelNeck, npc.DyeNeck.RowId, npc.Dye2Neck.RowId),
            Piece(npc.ModelWrists, set?.ModelWrists, npc.DyeWrists.RowId, npc.Dye2Wrists.RowId),
            Piece(npc.ModelRightRing, set?.ModelRightRing, npc.DyeRightRing.RowId, npc.Dye2RightRing.RowId),
            Piece(npc.ModelLeftRing, set?.ModelLeftRing, npc.DyeLeftRing.RowId, npc.Dye2LeftRing.RowId),
        };

        static ulong Piece(uint own, uint? other, uint dye1, uint dye2)
        {
            var model = own is 0 or uint.MaxValue ? other ?? 0 : own;
            return model is 0 or uint.MaxValue ? 0 : model & 0xFFFFFF | (ulong)(byte)dye1 << 24 | (ulong)(byte)dye2 << 32;
        }
    }
}
