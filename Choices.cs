using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Un choix de l'esthéticien : la valeur enregistrée par le jeu et son image. Face : réservé à ce visage (0 = tous).
public readonly record struct Pick(byte Value, uint Icon, byte Face = 0);

// Choix valables pour un clan et un genre, lus dans les tables du jeu (règles de lecture reprises de Glamourer).
public sealed class Choices
{
    public Pick[] Faces = [], Hair = [], Tails = [], Paints = [], Furs = [];
    public int Eyebrows, Eyes, Noses, Jaws, Mouths;
    public bool Muscle, Bust;
    public byte[] Voices = []; // les 12 de la création de personnage
    public uint[][] Features = []; // par visage, dans l'ordre de Faces : les 7 traits
    public uint[] Skin = [], HairColors = [];
    public Dictionary<int, string> Names = new(); // nom donné par le jeu, par numéro d'octet

    public IEnumerable<Pick> HairFor(byte face) => Hair.Where(h => h.Face == 0 || h.Face == face);
}

public sealed class ChoiceBook(ExcelModule excel, Func<string, byte[]?> read)
{
    // Numéros d'octet de l'apparence dans les données du jeu.
    public const int Height = 3, Face = 5, Hair = 6, Skin = 8, HairColor = 10, Tattoo = 13, Eyebrow = 14, EyeColor = 15, Eye = 16, Nose = 17, Jaw = 18, Mouth = 19, Lip = 20, Muscle = 21, Tail = 22, Bust = 23, Paint = 24;

    // Maquillages présents dans les fichiers du jeu, mais jamais proposés ; de 30 à 50 et 65, les fichiers sont vides.
    public static readonly Pick[] MorePaints = Enumerable.Range(51, 19).Where(v => v != 65).Select(v => new Pick((byte)v, 0)).ToArray();
    public static string PaintFile(byte value) => $"chara/common/texture/decal_face/_decal_{value}.tex";

    private readonly Dictionary<(byte, byte), Choices> known = new();
    private uint[]? palette;

    public Func<byte, bool> IsMix = _ => false; // numéro qui réunit plusieurs maquillages

    // Couleurs communes à toutes les races.
    public uint[] EyeColors => Colors(9 * 256); // yeux et tatouages
    public uint[] Highlights => Colors(10 * 256);
    public uint[] LipColors => Toned(512, 1024);
    public uint[] PaintColors => Toned(640, 1152);

    // Lèvres et maquillage : 96 teintes foncées, puis 96 claires numérotées à partir de 128.
    public static byte TonedValue(int index) => (byte)(index < 96 ? index : index + 32);
    public static int TonedIndex(byte value) => value < 96 ? value : value >= 128 && value < 224 ? value - 32 : -1;

    public Choices Get(byte tribe, byte sex)
    {
        if (known.TryGetValue((tribe, sex), out var done)) return done;
        var id = (uint)((tribe - 1) * 2 + sex);
        var row = excel.GetSheet<CharaMakeType>().GetRow(id);
        var icons = excel.GetSheet<CharaMakeCustomize>();
        var result = new Choices { Voices = row.VoiceStruct.Select(v => (byte)v).ToArray() };

        foreach (var menu in row.CharaMakeStruct)
        {
            var index = (int)menu.Customize;
            if (menu.SubMenuNum == 0) continue;
            result.Names.TryAdd(index, menu.Menu.ValueNullable?.Text.ExtractText() ?? string.Empty);
            int count = menu.SubMenuNum;
            switch (index)
            {
                case Face when result.Faces.Length == 0: result.Faces = List(menu); break;
                case Tail when result.Tails.Length == 0: result.Tails = List(menu); break;
                case Lip when result.Furs.Length == 0 && tribe is 13 or 14: result.Furs = List(menu); break;
                case Eyebrow when result.Eyebrows == 0: result.Eyebrows = count; break;
                case Eye when result.Eyes == 0: result.Eyes = count; break;
                case Nose when result.Noses == 0: result.Noses = count; break;
                case Jaw when result.Jaws == 0: result.Jaws = count; break;
                case Mouth when result.Mouths == 0: result.Mouths = count; break;
                case Muscle: result.Muscle = true; break;
                case Bust: result.Bust = true; break;
            }
        }

        // Hrothgars : visages numérotés à partir de 5 dans l'apparence.
        if (tribe is 13 or 14) result.Faces = result.Faces.Select(f => f with { Value = (byte)(f.Value <= 4 ? f.Value + 4 : f.Value) }).ToArray();
        result.Features = result.Faces.Select((_, i) => row.FacialFeatureOption[i]).Select(o =>
            new[] { (uint)o.Option1, (uint)o.Option2, (uint)o.Option3, (uint)o.Option4, (uint)o.Option5, (uint)o.Option6, (uint)o.Option7 }).ToArray();

        // Coiffures et peintures, celles à débloquer comprises.
        var hair = excel.GetSheet<RawRow>(null, "HairMakeType").GetRow(id);
        result.Hair = FromHair(30, 66).Where(h => h.Icon != 0).ToArray();
        result.Paints = FromHair(37, 73);

        // 18 blocs communs, puis 5 par clan et genre : le quatrième est la peau, le cinquième les cheveux.
        var block = 18 + (int)id * 5 + 3;
        result.Skin = Colors(block * 256);
        result.HairColors = Colors((block + 1) * 256);
        return known[(tribe, sex)] = result;

        Pick[] List(CharaMakeType.CharaMakeStructStruct menu) => Enumerable.Range(0, menu.SubMenuNum).Select(i => menu.SubMenuParam[i])
            .Select((v, i) => menu.SubMenuType != 1 ? new Pick((byte)(i + 1), 0) : icons.GetRowOrDefault(v) is { } r ? new Pick(r.FeatureID, (uint)r.Icon) : new Pick((byte)(i + 1), v)).ToArray();

        Pick[] FromHair(int number, int first)
        {
            var list = new List<Pick>();
            for (var i = 0; i < hair.ReadUInt8Column(number); i++)
                if (hair.ReadUInt32Column(first + i * 9) is var at && at != uint.MaxValue && icons.GetRowOrDefault(at) is { } r)
                    list.Add(new Pick(r.FeatureID, (uint)r.Icon, (byte)r.Unknown0));
            return list.DistinctBy(p => (p.Value, p.Face)).OrderBy(p => p.Value).ToArray();
        }
    }

    // Remplace ce qui n'existe pas pour ce clan et ce genre par le premier choix valable.
    public void Fix(byte[] look)
    {
        var c = Get(look[4], look[1]);
        look[0] = (byte)((look[4] + 1) / 2);
        look[2] = 1;
        look[Height] = Math.Min(look[Height], (byte)100);
        look[Face] = Among(c.Faces, look[Face]);
        look[Hair] = Among(c.HairFor(look[Face]), look[Hair]);
        look[Tail] = Among(c.Tails, look[Tail]);
        foreach (var color in new[] { Skin, 9, HairColor, 11, Tattoo, EyeColor }) if (look[color] >= 192) look[color] = 0;
        look[Eyebrow] = Below(look[Eyebrow], c.Eyebrows);
        look[Nose] = Below(look[Nose], c.Noses);
        look[Jaw] = Below(look[Jaw], c.Jaws);
        // Le bit le plus haut est une case à cocher : petit iris, rouge à lèvres, maquillage inversé.
        look[Eye] = (byte)(look[Eye] & 0x80 | Below((byte)(look[Eye] & 0x7F), c.Eyes));
        look[Mouth] = (byte)(look[Mouth] & 0x80 | Below((byte)(look[Mouth] & 0x7F), c.Mouths));
        if (!IsMix((byte)(look[Paint] & 0x7F))) look[Paint] = (byte)(look[Paint] & 0x80 | Among(c.Paints.Concat(MorePaints), (byte)(look[Paint] & 0x7F)));
        if (c.Furs.Length > 0) look[Lip] = Among(c.Furs, look[Lip]);
        else if (TonedIndex(look[Lip]) < 0) look[Lip] = 0;
        if (TonedIndex(look[25]) < 0) look[25] = 0;
        look[Muscle] = c.Muscle ? Math.Min(look[Muscle], (byte)100) : (byte)0;
        look[Bust] = c.Bust ? Math.Min(look[Bust], (byte)100) : (byte)0;
    }

    private static byte Among(IEnumerable<Pick> picks, byte value) => picks.Any(p => p.Value == value) ? value : picks.FirstOrDefault().Value;
    private static byte Below(byte value, int count) => value < count ? value : (byte)0;

    // Palette du jeu : une couleur par case de 4 octets, rangées par blocs de 256.
    private uint[] Colors(int start, int count = 192)
    {
        palette ??= read("chara/xls/charamake/human.cmp") is { } bytes ? System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes).ToArray() : [];
        return start + count <= palette.Length ? palette.AsSpan(start, count).ToArray().Select(c => c | 0xFF000000).ToArray() : [];
    }

    private uint[] Toned(int dark, int light) => Colors(dark, 96).Concat(Colors(light, 96)).ToArray();
}
