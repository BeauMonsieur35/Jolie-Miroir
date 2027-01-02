using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Une pièce changée. Item : null = la vraie pièce, 0 = rien. Teintures : null = celles de la vraie pièce.
[Serializable]
public sealed class Piece
{
    public uint? Item { get; set; }
    public byte? Dye1 { get; set; }
    public byte? Dye2 { get; set; }
    public int Copied { get; set; } // teintures reprises du mirage (1 : la première, 2 : la seconde) ; elles ne suivent pas sur un autre objet

    // Copié d'un PNJ : son modèle exact, qui passe avant Item. Beaucoup n'existent pas chez les joueurs : Item reste alors à null.
    // Off : la main gauche d'une arme à deux mains.
    public ulong? Model { get; set; }
    public ulong? Off { get; set; }

    public bool IsEmpty() => Item == null && Model == null && Dye1 == null && Dye2 == null;
    public bool Same(Piece? other) => other != null && (Item, Dye1, Dye2, Model, Off) == (other.Item, other.Dye1, other.Dye2, other.Model, other.Off);
    public Piece Copy() => new() { Item = Item, Dye1 = Dye1, Dye2 = Dye2, Copied = Copied, Model = Model, Off = Off };
}

// Tenue choisie. Gear : par emplacement du jeu (0 tête … 9 anneau gauche). Weapons : par type d'arme,
// pour qu'une arme ne s'affiche qu'avec le job qui sait la tenir.
[Serializable]
public sealed class Outfit
{
    public Dictionary<int, Piece> Gear { get; set; } = new();
    public Dictionary<uint, Piece> Weapons { get; set; } = new();
    // Tenue importée : les types d'arme qui lui appartiennent. Pour les autres, mettre la tenue laisse l'arme du moment. null : tous.
    public List<uint>? Arms { get; set; }

    // Arme choisie à la main pour cette tenue : elle lui appartient.
    public void SetArm(uint kind, Piece? piece)
    {
        if (piece == null || piece.IsEmpty()) Weapons.Remove(kind);
        else Weapons[kind] = piece;
        if (Arms?.Contains(kind) == false) Arms.Add(kind);
    }

    // Copie à mettre par-dessus ce qui est porté : sans arme prévue pour un job, il garde celle du moment (now).
    // null : rien de connu, les armes retenues restent.
    public Outfit Over(IReadOnlyDictionary<uint, Piece>? now)
    {
        var made = Copy();
        if (now == null) return made;
        if (Arms != null) foreach (var kind in made.Weapons.Keys.Where(k => !Arms.Contains(k)).ToList()) made.Weapons.Remove(kind);
        foreach (var (kind, piece) in now) made.Weapons.TryAdd(kind, piece.Copy());
        return made;
    }

    // Armes à laisser en place. Celles d'un PNJ copié (Model) partent avec lui, pas celles choisies par le joueur.
    public static IReadOnlyDictionary<uint, Piece> ArmsOf(Outfit? worn) =>
        worn == null ? new Dictionary<uint, Piece>() : worn.Npc ? worn.Weapons.Where(p => p.Value.Model == null).ToDictionary(p => p.Key, p => p.Value) : worn.Weapons;

    // Chapeau masqué, visière baissée, arme cachée tant qu'elle est rangée. null : comme le vrai personnage.
    public bool? HatHidden { get; set; }
    public bool? VisorUp { get; set; }
    public bool? ArmHidden { get; set; }

    public bool Npc { get; set; } // tenue d'un PNJ : il se garde tel quel, rien ne s'y modifie
    public float Size { get; set; } = 1; // taille particulière d'un PNJ ; 1 : normale

    // Rien de changé : la vraie tenue.
    public bool IsEmpty() => Size == 1 && HatHidden == null && VisorUp == null && ArmHidden == null && Gear.Count == 0 && Weapons.Count == 0;
    // weapons faux : les armes ne comptent pas, elles se changent à part dans le panneau.
    // quick faux : ni ce qui est masqué, qui se change là aussi.
    public bool Same(Outfit other, bool weapons = true, bool quick = true) => Size == other.Size && (!quick || HatHidden == other.HatHidden && VisorUp == other.VisorUp && ArmHidden == other.ArmHidden) && Gear.Count == other.Gear.Count && (!weapons || Weapons.Count == other.Weapons.Count)
        && Gear.All(p => p.Value.Same(other.Gear.GetValueOrDefault(p.Key))) && (!weapons || Weapons.All(p => p.Value.Same(other.Weapons.GetValueOrDefault(p.Key))));
    public Outfit Copy() => new() { Npc = Npc, Size = Size, HatHidden = HatHidden, VisorUp = VisorUp, ArmHidden = ArmHidden, Gear = Gear.ToDictionary(p => p.Key, p => p.Value.Copy()), Weapons = Weapons.ToDictionary(p => p.Key, p => p.Value.Copy()), Arms = Arms?.ToList() };
}

// Blocks : emplacements que la pièce occupe en plus du sien (robe longue, combinaison…).
public sealed record Gear(uint Id, string Name, uint Icon, int Slot, uint Category, bool TwoHands, ulong Main, ulong Sub, uint Restriction, int Dyes, int Blocks, int Level, int Era, int Need, uint Jobs)
{
    // Nom sans majuscule ni accent, préparé d'avance pour la recherche.
    public string Plain { get; } = Flat(Name);

    public static string Flat(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToLowerInvariant().Replace("œ", "oe").Replace("æ", "ae");

    // Armes de moine portées comme des gants : Sub est la paire de gants, la main gauche a le numéro de la droite plus 50.
    public bool IsGloves => Slot < 0 && (Main & 0xFFFF) is >= 1600 and < 1650;
    // Deux objets de même modèle se voient pareil (les « +1 » et « +2 », surtout). Une autre couleur a un autre numéro.
    public (int, uint, ulong, ulong, int) Shape => (Slot, Category, Main, Sub, Blocks);
    public ulong OffHand => IsGloves ? Main + 50 : Sub;
}

// Tenue complète : l'objet de chaque emplacement. Name : vide si le jeu ne la nomme pas.
public sealed record Ensemble(string Name, IReadOnlyDictionary<int, uint> Pieces);

// Objets du jeu qui se portent, et règles pour les afficher.
public sealed class ItemBook
{
    public static readonly string[] SlotNames = { "Tête", "Torse", "Mains", "Jambes", "Pieds", "Oreilles", "Cou", "Poignets", "Anneau droit", "Anneau gauche", "Accessoire de visage", "Dos (expérimental)" };

    // Accessoires de visage (lunettes, monocles, cache-œil) : rangés comme une pièce de plus, avec un numéro qui ne peut pas être celui d'un objet.
    public const int Face = 10;
    public const uint FaceIds = 0x50000000;
    public static uint FaceId(ushort number) => number == 0 ? 0 : FaceIds + number;

    // Numéro voulu par une tenue. null : celui du vrai personnage, 0 : aucun.
    public static ushort? FaceOf(Outfit? outfit) => outfit?.Gear.GetValueOrDefault(Face)?.Item is { } id ? id > FaceIds ? (ushort)(id - FaceIds) : (ushort)0 : null;

    // Sacs et ailes : numéros d'accessoires de mode, rangés de la même façon.
    public const int Back = 11;
    private const uint BackIds = 0x60000000;
    // Numéro voulu par une tenue. null : rien de demandé, 0 : aucun.
    public static ushort? BackOf(Outfit? outfit) => outfit?.Gear.GetValueOrDefault(Back)?.Item is { } id ? id > BackIds ? (ushort)(id - BackIds) : (ushort)0 : null;
    private const ulong EquipMask = 0xFFFFFF, WeaponMask = 0xFFFFFFFFFFFF;

    public readonly Dictionary<uint, Gear> ById = new();
    public readonly Dictionary<int, List<Gear>> BySlot = new();
    public readonly Dictionary<uint, List<Gear>> ByCategory = new();
    public readonly Dictionary<uint, string> CategoryNames = new();
    public readonly List<(byte Id, string Name, uint Color)> Dyes = new();

    private readonly Dictionary<(int, ulong), List<Gear>> worn = new();
    private readonly Dictionary<ulong, Gear> armed = new();
    private readonly Dictionary<uint, EquipRaceCategory> rules = new();
    private readonly Dictionary<uint, int> starter = new(); // tenue de départ : objet → sorte de pièce
    private readonly Dictionary<(int Race, int Sex, int Kind), uint> starters = new();

    private readonly Dictionary<uint, List<Ensemble>> ensembles = new();

    // Jobs qui ont une armure d'artefact, dans l'ordre du jeu. Categories : « ce job seulement », dans les données des objets.
    public readonly List<(uint Id, string Name, uint Icon, HashSet<uint> Categories)> Jobs = new();
    // Types d'arme de chaque job. Off : bouclier ou outil secondaire ; 0 : aucun.
    public readonly Dictionary<uint, (uint[] Main, uint Off)> JobArms = new();
    public static bool IsOffHand(Gear gear) => gear.Slot < 0 && OffHands.Contains(gear.Category);
    private static readonly HashSet<uint> OffHands = [11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31, 99];
    // Emplacement vide : l'icône des « habits neufs de l'Empereur », dans l'ordre des emplacements. Les lunettes n'en ont pas : images/lunettes.png.
    public static readonly uint[] EmptyIcons = { 41227, 42422, 44305, 45539, 46446, 55316, 54909, 55714, 54561, 54561 };
    public static readonly string[] Eras = { "Mog Station", "A Realm Reborn", "Heavensward", "Stormblood", "Shadowbringers", "Endwalker", "Dawntrail" };

    // Premier numéro d'objet de chaque extension, relevé dans les données du jeu.
    private static readonly uint[] EraStarts = { 10150, 17700, 25180, 33900, 41900 };

    // Extension d'un objet : par son niveau requis ; jusqu'au niveau 50 (tenues d'apparence comprises), par son numéro, donné dans l'ordre de sortie.
    private static int EraOf(int level, uint id) => 1 + (level > 50 ? Math.Min((level - 41) / 10, Eras.Length - 2) : EraStarts.Count(s => id >= s));

    // Ce que la salle d'essayage du jeu montre de la boutique en ligne : objets seuls et ensembles.
    private static HashSet<uint> Shop(ExcelModule excel)
    {
        var ids = new HashSet<uint>();
        foreach (var category in excel.GetSubrowSheet<FittingShopCategoryItem>())
            foreach (var line in category) ids.Add(line.Item.RowId);
        foreach (var set in excel.GetSheet<FittingShopItemSet>())
            foreach (var item in set.Item) ids.Add(item.RowId);
        ids.Remove(0);
        return ids;
    }

    public ItemBook(ExcelModule excel)
    {
        foreach (var rule in excel.GetSheet<EquipRaceCategory>()) rules[rule.RowId] = rule;
        var shop = Shop(excel);
        foreach (var race in excel.GetSheet<Race>().Where(r => r.RowId is >= 1 and <= 8))
        {
            var ids = new[] { race.RSEMBody.RowId, race.RSEFBody.RowId, race.RSEMHands.RowId, race.RSEFHands.RowId, race.RSEMLegs.RowId, race.RSEFLegs.RowId, race.RSEMFeet.RowId, race.RSEFFeet.RowId };
            for (var i = 0; i < ids.Length; i++)
            {
                starters[((int)race.RowId, i % 2, i / 2)] = ids[i];
                starter[ids[i]] = i / 2;
            }
        }

        foreach (var item in excel.GetSheet<Item>())
        {
            if (item.EquipSlotCategory.RowId == 0 || item.ModelMain == 0 || item.EquipSlotCategory.ValueNullable is not { } where) continue;
            var name = item.Name.ExtractText();
            if (name.Length == 0) continue;
            var places = new int[] { where.Head, where.Body, where.Gloves, where.Legs, where.Feet, where.Ears, where.Neck, where.Wrists, where.FingerR, where.FingerL };
            var weapon = where.MainHand == 1 || where.OffHand == 1;
            var slot = weapon ? -1 : Array.IndexOf(places, 1);
            if (!weapon && slot < 0) continue;
            if (slot == 9) slot = 8; // les anneaux vont aux deux mains
            var blocks = 0;
            for (var i = 0; i < places.Length; i++) if (places[i] == -1) blocks |= 1 << i;
            var gear = new Gear(item.RowId, name, item.Icon, slot, item.ItemUICategory.RowId, weapon && where.OffHand == -1, item.ModelMain, item.ModelSub, item.EquipRestriction.RowId, item.DyeCount, blocks, (int)item.LevelItem.RowId, shop.Contains(item.RowId) ? 0 : EraOf(item.LevelEquip, item.RowId), item.LevelEquip, item.ClassJobCategory.RowId);
            ById[gear.Id] = gear;
            if (weapon)
            {
                armed.TryAdd(gear.Main & WeaponMask, gear);
                CategoryNames.TryAdd(gear.Category, item.ItemUICategory.ValueNullable?.Name.ExtractText() ?? string.Empty);
                Add(ByCategory, gear.Category, gear);
            }
            else
            {
                Add(BySlot, slot, gear);
                Add(worn, (slot, gear.Main & EquipMask), gear);
            }
        }

        // « ● » : essais des développeurs, sans nom français.
        foreach (var face in excel.GetSheet<Glasses>())
        {
            var name = face.Name.ExtractText();
            if (face.Model == 0 || face.Icon == 0 || name.Length == 0 || name.StartsWith('●')) continue;
            var gear = new Gear(FaceIds + face.RowId, name, (uint)face.Icon, Face, 0, false, (ulong)face.Model, 0, 1, 0, 0, 0, 0, 0, 0); // règle 1 : pour tout le monde
            ById[gear.Id] = gear;
            Add(BySlot, Face, gear);
        }

        // Le jeu classe ses accessoires de mode : 100 et plus, les ailes ; 300 et plus, les sacs. Le reste se tient en main ou a changé d'emploi.
        foreach (var back in excel.GetSheet<Ornament>().Where(o => o.Model != 0 && o.Transient is (>= 100 and < 200) or (>= 300 and < 400)).OrderByDescending(o => o.Transient >= 300).ThenBy(o => o.Order))
        {
            var gear = new Gear(BackIds + back.RowId, back.Singular.ExtractText(), back.Icon, Back, 0, false, 0, 0, 1, 0, 0, 0, 0, 0, 0);
            ById[gear.Id] = gear;
            Add(BySlot, Back, gear);
        }

        // Armure d'artefact, versions améliorées et répliques comprises : la seule que le jeu réserve à un seul job.
        // Abréviations en anglais : en français, celles du botaniste ne sont pas les mêmes dans les deux tables.
        const Lumina.Data.Language english = Lumina.Data.Language.English;
        var alone = excel.GetSheet<ClassJobCategory>(english).Where(c => c.Name.ByteLength > 0).ToLookup(c => c.Name.ExtractText(), c => c.RowId);
        var used = BySlot.Where(p => p.Key <= 4).SelectMany(p => p.Value).Select(g => g.Jobs).ToHashSet();
        foreach (var job in excel.GetSheet<ClassJob>().Where(j => j.RowId > 0 && (j.JobIndex > 0 || j.RowId is >= 8 and <= 18)).OrderBy(j => j.UIPriority))
        {
            var categories = alone[excel.GetSheet<ClassJob>(english).GetRow(job.RowId).Abbreviation.ExtractText()].Where(used.Contains).ToHashSet();
            var name = job.Name.ExtractText();
            if (categories.Count > 0 && name.Length > 0) Jobs.Add((job.RowId, char.ToUpper(name[0]) + name[1..], 62000 + job.RowId, categories));
        }

        var who = excel.GetSheet<ClassJobCategory>(english).ToDictionary(c => c.RowId, c => c.Name.ExtractText().Split(' '));
        foreach (var job in Jobs)
        {
            var short_ = excel.GetSheet<ClassJob>(english).GetRow(job.Id).Abbreviation.ExtractText();
            var kinds = ByCategory.Where(p => p.Value.Exists(g => who.TryGetValue(g.Jobs, out var names) && names.Contains(short_))).Select(p => p.Key).ToList();
            var main = kinds.Where(k => !OffHands.Contains(k)).ToArray();
            // Les mages n'ont de bouclier qu'avec leurs vieilles armes à une main : pas de case pour eux.
            JobArms[job.Id] = (main, main.Length == 1 ? kinds.Find(OffHands.Contains) : 0);
        }

        // Tenues complètes connues du jeu.
        foreach (var row in excel.GetSheet<MirageStoreSetItem>())
        {
            var ids = new[] { row.Head.RowId, row.Body.RowId, row.Hands.RowId, row.Legs.RowId, row.Feet.RowId, row.Earrings.RowId, row.Necklace.RowId, row.Bracelets.RowId, row.Ring.RowId };
            var pieces = new Dictionary<int, uint>();
            for (var i = 0; i < ids.Length; i++) if (ById.TryGetValue(ids[i], out var piece) && piece.Slot == i) pieces[i] = ids[i];
            if (pieces.Count < 2) continue;
            var set = new Ensemble(excel.GetSheet<Item>().GetRowOrDefault(row.RowId)?.Name.ExtractText() ?? "Tenue", pieces);
            foreach (var id in pieces.Values) Add(ensembles, id, set);
        }

        // Le plus haut niveau d'objet d'abord ; à égalité, par nom.
        foreach (var list in BySlot.Values.Concat(ByCategory.Values))
            list.Sort((a, b) => a.Level != b.Level ? b.Level.CompareTo(a.Level) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Dyes.AddRange(excel.GetSheet<Stain>().Where(s => s.RowId is > 0 and < 256 && s.Name.ByteLength > 0).OrderBy(s => s.Shade).ThenBy(s => s.SubOrder)
            // Couleur du jeu en rouge-vert-bleu, remise dans l'ordre d'ImGui.
            .Select(s => ((byte)s.RowId, s.Name.ExtractText(), 0xFF000000 | (s.Color & 0xFF) << 16 | s.Color & 0xFF00 | s.Color >> 16 & 0xFF)));

        static void Add<T, V>(Dictionary<T, List<V>> to, T key, V what) where T : notnull
        {
            if (!to.TryGetValue(key, out var list)) to[key] = list = new();
            list.Add(what);
        }
    }

    private static int Shelf(int slot) => slot == 9 ? 8 : slot;
    // Les tenues complètes d'une pièce : celles du jeu ; sinon celle que forment les pièces voisines, si elles vont vraiment ensemble.
    public IReadOnlyList<Ensemble> Ensembles(Gear gear)
    {
        if (gear.Slot is < 0 or Face or Back) return [];
        if (!ensembles.TryGetValue(gear.Id, out var list)) ensembles[gear.Id] = list = Best(gear) is { } guess ? [guess] : [];
        return list;
    }

    private Ensemble? Best(Gear gear)
    {
        var (near, relic) = (Around(gear), Artefact(gear));
        return relic != null && relic.Pieces.Count > (near?.Pieces.Count ?? 0) ? relic : near;
    }

    // Armure d'artefact : les pièces du même job, juste à côté ; sinon, pour les plus anciennes, celles du même modèle (le torse a 5 niveaux de plus).
    private Ensemble? Artefact(Gear gear)
    {
        if (gear.Slot > 4 || !Jobs.Exists(j => j.Categories.Contains(gear.Jobs))) return null;
        var same = Enumerable.Range(0, 5).SelectMany(ForSlot).Where(g => g.Slot != gear.Slot && g.Jobs == gear.Jobs).OrderBy(g => Math.Abs((long)g.Id - gear.Id)).ToList();
        return Made(same.Where(g => g.Level == gear.Level && g.Need == gear.Need && Math.Abs((long)g.Id - gear.Id) <= 4))
            ?? Made(same.Where(g => (g.Main & 0xFFFF) == (gear.Main & 0xFFFF) && Math.Abs(g.Need - gear.Need) <= 5));

        Ensemble? Made(IEnumerable<Gear> others)
        {
            var pieces = new Dictionary<int, uint> { [gear.Slot] = gear.Id };
            foreach (var other in others) pieces.TryAdd(other.Slot, other.Id);
            return pieces.Count == 5 ? new Ensemble(string.Empty, pieces) : null;
        }
    }

    // Une pièce au nom ou au modèle un peu à part ne trouve pas toujours sa tenue : celle d'une voisine qui la contient compte aussi.
    private Ensemble? Around(Gear gear)
    {
        var best = Guess(gear);
        if (gear.Slot > 4) return best;
        for (var id = gear.Id > 8 ? gear.Id - 8 : 1; id <= gear.Id + 8; id++)
            if (id != gear.Id && ById.TryGetValue(id, out var other) && other.Slot is >= 0 and <= 4 && Guess(other) is { } set && set.Pieces.Values.Contains(gear.Id) && set.Pieces.Count > (best?.Pieces.Count ?? 0)) best = set;
        return best;
    }

    // Les pièces d'une tenue se suivent dans les données du jeu, avec le même niveau, les mêmes jobs, le même modèle et la même fin de nom.
    private Ensemble? Guess(Gear gear)
    {
        const int far = 8, near = 4;
        if (gear.Slot > 4) return null;
        var end = End(gear);
        if (end.Length == 0) return null;
        var around = new List<Gear>();
        for (var id = gear.Id > far ? gear.Id - far : 1; id <= gear.Id + far; id++)
            if (ById.TryGetValue(id, out var other) && other.Slot is >= 0 and <= 4 && other.Slot != gear.Slot && other.Level == gear.Level && other.Need == gear.Need && other.Jobs == gear.Jobs && other.Restriction == gear.Restriction) around.Add(other);
        around.Sort((a, b) => Away(a).CompareTo(Away(b)));

        var pieces = new Dictionary<int, uint> { [gear.Slot] = gear.Id };
        foreach (var other in around) if (Model(other) && Named(other)) pieces.TryAdd(other.Slot, other.Id);
        if (pieces.Count < 3) return null;
        // Tenue reconnue : ce qui manque peut n'avoir que le modèle ou que le nom en commun, tout à côté.
        foreach (var other in around) if (Away(other) <= near && (Model(other) || Named(other))) pieces.TryAdd(other.Slot, other.Id);
        return new Ensemble(string.Empty, pieces);

        long Away(Gear other) => Math.Abs((long)other.Id - gear.Id);
        bool Model(Gear other) => (other.Main & 0xFFFF) == (gear.Main & 0xFFFF);
        bool Named(Gear other) => End(other) == end;
        static string End(Gear g) => g.Plain.Split([' ', '\'', '’'], StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } words ? words[^1].TrimEnd('s', 'e', 'x') : string.Empty;
    }

    public IReadOnlyList<Gear> ForSlot(int slot) => BySlot.GetValueOrDefault(Shelf(slot)) ?? [];
    public Gear? Worn(int slot, ulong model) => worn.GetValueOrDefault((Shelf(slot), model & EquipMask))?[0];

    // Montrée dans les réglages à la place d'une pièce qui n'existe pas chez les joueurs.
    public static readonly Gear Foreign = new(uint.MaxValue, "Pièce de PNJ", 0, -1, 0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    // Type d'une arme inconnue : ses voisines, numérotées dans la même centaine. null : arme de PNJ sans équivalent.
    public uint? KindOf(ulong model)
    {
        var hundred = (model & 0xFFFF) / 100;
        return hundred == 0 ? null : armed.Values.Where(g => (g.Main & 0xFFFF) / 100 == hundred).GroupBy(g => g.Category).MaxBy(g => g.Count())?.Key;
    }

    public Gear? Weapon(ulong model) => armed.GetValueOrDefault(model & WeaponMask);

    // race : 1 à 8, dans l'ordre du jeu.
    public bool Allows(Gear gear, int race, int sex)
    {
        if (!rules.TryGetValue(gear.Restriction, out var r)) return true;
        var kind = race switch { 1 => r.Hyur, 2 => r.Elezen, 3 => r.Lalafell, 4 => r.Miqote, 5 => r.Roegadyn, 6 => r.AuRa, 7 => r.Hrothgar, 8 => r.Viera, _ => true };
        return kind && (sex == 0 ? r.Male : r.Female);
    }

    // Pièce affichée à un emplacement. real : la vraie, au format du jeu. Refaire le calcul sur son résultat ne change rien.
    // main : la vraie arme principale, dont dépendent parfois les gants.
    public ulong Dress(int slot, ulong real, ulong main, Outfit outfit, int race, int sex) => Dress(slot, real, main, outfit, race, sex, out _, out _);

    // refused : la pièce que cette race ou ce genre ne peut pas porter ; instead : son équivalent, s'il existe.
    public ulong Dress(int slot, ulong real, ulong main, Outfit outfit, int race, int sex, out Gear? refused, out Gear? instead)
    {
        refused = instead = null;
        // Arme de moine portée comme des gants : ses gants passent avant tout le reste.
        if (slot == Hands && Chosen(main, outfit) is { Gear: { IsGloves: true } fists, Piece: var with })
        {
            var one = fists.Dyes < 1 ? (byte)0 : with.Dye1 ?? 0;
            var two = fists.Dyes < 2 ? (byte)0 : with.Dye2 ?? 0;
            return fists.Sub & EquipMask | (ulong)one << 24 | (ulong)two << 32;
        }

        foreach (var (at, other) in outfit.Gear)
            if (at != slot && other.Model == null && other.Item is { } id && ById.TryGetValue(id, out var wide) && (wide.Blocks & 1 << slot) != 0 && Wearable(at, wide, race, sex)) return 0;

        var piece = outfit.Gear.GetValueOrDefault(slot);
        // Pièce d'un PNJ : telle qu'il la porte, sans règle de race ni de genre.
        if (piece?.Model is { } exact) return (exact & EquipMask) == 0 ? 0 : exact & EquipMask | (ulong)(piece.Dye1 ?? 0) << 24 | (ulong)(piece.Dye2 ?? 0) << 32;
        if (piece?.Item == 0) return 0;
        Gear? shown = null;
        var model = real & EquipMask;
        if (piece?.Item is { } wanted && ById.TryGetValue(wanted, out shown)) model = shown.Main & EquipMask;
        var plain = shown != null; // objet choisi : sans teinture, sauf celles choisies avec lui ; la vraie pièce garde les siennes
        if (model == 0) return 0;

        // Un même modèle existe parfois en version homme et en version femme : une seule autorisée suffit.
        if (worn.TryGetValue((Shelf(slot), model), out var same) && !same.Any(g => Allows(g, race, sex)))
        {
            refused = shown ?? same[0];
            instead = same.Select(g => Equivalent(g, race, sex)).FirstOrDefault(g => g != null);
            if (instead == null) return 0;
            shown = instead;
            model = instead.Main & EquipMask;
        }

        var dye1 = piece?.Dye1 ?? (plain ? (byte)0 : (byte)(real >> 24));
        var dye2 = piece?.Dye2 ?? (plain ? (byte)0 : (byte)(real >> 32));
        if (shown is { Dyes: < 1 }) dye1 = 0;
        if (shown is { Dyes: < 2 }) dye2 = 0;
        return model | (ulong)dye1 << 24 | (ulong)dye2 << 32;
    }

    public const int Hands = 2;

    // Arme choisie pour le type d'arme en main.
    public (Gear Gear, Piece Piece)? Chosen(ulong main, Outfit outfit) =>
        Weapon(main) is { } real && outfit.Weapons.TryGetValue(real.Category, out var piece) && piece.Item is { } id && ById.TryGetValue(id, out var gear) && gear.Category == real.Category ? (gear, piece) : null;

    // Vraie arme-gant cachée par une arme normale : ses gants doivent disparaître aussi.
    public bool HidesGloves(ulong main, Outfit outfit) => Weapon(main) is { IsGloves: true } real && (outfit.Weapons.GetValueOrDefault(real.Category)?.Model != null || Chosen(main, outfit) is { Gear.IsGloves: false });

    private bool Wearable(int slot, Gear gear, int race, int sex) => worn.GetValueOrDefault((Shelf(slot), gear.Main & EquipMask))?.Any(g => Allows(g, race, sex)) ?? true;

    // Seules les tenues de départ ont un équivalent connu du jeu pour chaque race et chaque genre.
    private Gear? Equivalent(Gear gear, int race, int sex) =>
        starter.TryGetValue(gear.Id, out var kind) && starters.TryGetValue((race, sex, kind), out var id) ? ById.GetValueOrDefault(id) : null;

    // Arme affichée. hand : 0 main droite, 1 main gauche. main : la vraie arme principale, qui dit le type d'arme en cours.
    public ulong Arm(int hand, ulong real, ulong main, Outfit outfit)
    {
        if ((real & WeaponMask) == 0) return real;
        var own = Weapon(real); // arme principale, bouclier ou outil secondaire
        if (hand == 1 && own is { TwoHands: true }) own = null;
        var kind = own ?? (hand == 1 && Weapon(main) is { TwoHands: true } both ? both : null);
        if (kind == null || !outfit.Weapons.TryGetValue(kind.Category, out var piece)) return real;

        if (piece.Model is { } exact)
        {
            var held = (own != null ? exact : piece.Off ?? 0) & WeaponMask;
            return held == 0 ? 0 : held | (ulong)(piece.Dye1 ?? 0) << 48 | (ulong)(piece.Dye2 ?? 0) << 56;
        }

        var model = real & WeaponMask;
        Gear? shown;
        if (piece.Item is { } id && ById.TryGetValue(id, out shown) && shown.Category == kind.Category) model = (own != null ? shown.Main : shown.OffHand) & WeaponMask;
        else shown = null;
        if (model == 0) return 0;
        var dye1 = piece.Dye1 ?? (shown != null ? (byte)0 : (byte)(real >> 48));
        var dye2 = piece.Dye2 ?? (shown != null ? (byte)0 : (byte)(real >> 56));
        if (shown is { Dyes: < 1 }) dye1 = 0;
        if (shown is { Dyes: < 2 }) dye2 = 0;
        return model | (ulong)dye1 << 48 | (ulong)dye2 << 56;
    }
}
