using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace JolieMiroir;

// La lumière du moment : d'où elle vient, sa couleur, celle de l'ombre, et ce que reflète le métal.
public readonly record struct Daylight(Vector3 From, Vector3 Sun, Vector3 Shade, Vector3 Sky, Vector3 Ground, float Dark)
{
    private static readonly Daylight Day = new(default, new(1, 0.97f, 0.88f), new(0.5f, 0.55f, 0.62f), new(0.55f, 0.72f, 0.88f), new(0.36f, 0.48f, 0.26f), 0.42f);
    private static readonly Daylight Dusk = new(default, new(1, 0.66f, 0.36f), new(0.4f, 0.36f, 0.45f), new(0.6f, 0.42f, 0.5f), new(0.33f, 0.28f, 0.21f), 0.34f);
    private static readonly Daylight Night = new(default, new(0.55f, 0.64f, 0.88f), new(0.27f, 0.3f, 0.43f), new(0.17f, 0.23f, 0.37f), new(0.12f, 0.16f, 0.17f), 0.3f);
    private static readonly Daylight Inside = new(Vector3.Normalize(new(-0.3f, 0.9f, 0.3f)), new(0.95f, 0.88f, 0.76f), new(0.48f, 0.47f, 0.47f), new(0.55f, 0.52f, 0.48f), new(0.3f, 0.27f, 0.24f), 0.36f);

    // Dehors : l'heure d'Éorzéa. Dans une maison, une auberge ou une instance : un éclairage neutre.
    public static Daylight Now()
    {
        var place = Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault((uint)Plugin.ClientState.TerritoryType);
        if (place is not { } row || row.ContentFinderCondition.RowId != 0 || row.TerritoryIntendedUse.RowId is not (0 or 1 or 13)) return Inside;
        return At((float)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 175000.0 % 24));
    }

    private static Daylight At(float hour)
    {
        // Le soleil de 6 h à 18 h, la lune le reste du temps : de l'est à l'ouest, jamais tout à fait au ras du sol.
        var day = hour is >= 6 and < 18;
        var way = (day ? hour - 6 : (hour + 6) % 24) / 12 * MathF.PI;
        var from = Vector3.Normalize(new Vector3(MathF.Cos(way), 0.35f + 0.75f * MathF.Sin(way), 0.4f));
        var off = MathF.Min(MathF.Abs(hour - 6), MathF.Abs(hour - 18)); // heures depuis le lever ou le coucher
        return Mix(Dusk, day ? Day : Night, Math.Clamp((off - 0.5f) / 1.5f, 0, 1)) with { From = from };
    }

    private static Daylight Mix(Daylight a, Daylight b, float by) => new(default, Vector3.Lerp(a.Sun, b.Sun, by), Vector3.Lerp(a.Shade, b.Shade, by),
        Vector3.Lerp(a.Sky, b.Sky, by), Vector3.Lerp(a.Ground, b.Ground, by), a.Dark + (b.Dark - a.Dark) * by);
}

// Un petit objet en volume, fait de facettes éclairées une à une, à sa vraie place dans le décor.
public sealed class Solid
{
    // Over : posé sur une face (les points du dé), donc dessiné après elle ; Face décide s'il se voit.
    private readonly record struct Facet(Vector3[] Spots, Vector3 Normal, Vector3 Face, Vector3 Colour, bool Metal, float Gloss, bool Over);

    private readonly List<Facet> facets = new();

    // Ce qu'on voit d'un point du décor : sa place à l'écran, et comment un petit écart s'y traduit.
    public readonly record struct View(Vector2 At, Vector2 X, Vector2 Y, Vector2 Z, Vector3 Eye)
    {
        public Vector2 Of(Vector3 away) => At + X * away.X + Y * away.Y + Z * away.Z;
        public float Metre => MathF.Max(X.Length(), MathF.Max(Y.Length(), Z.Length()));

        // Eye : l'œil, compté depuis ce point.
        public static bool From(Vector3 place, Vector3 eye, out View view)
        {
            view = default;
            const float step = 0.1f;
            if (Vector3.Distance(place, eye) < 0.8f) return false; // l'œil est presque dessus
            if (!Plugin.GameGui.WorldToScreen(place, out var at) || !Plugin.GameGui.WorldToScreen(place + Vector3.UnitX * step, out var x)
                || !Plugin.GameGui.WorldToScreen(place + Vector3.UnitY * step, out var y) || !Plugin.GameGui.WorldToScreen(place + Vector3.UnitZ * step, out var z)) return false;
            view = new View(at, (x - at) / step, (y - at) / step, (z - at) / step, eye - place);
            return true;
        }
    }

    public static unsafe bool Eye(out Vector3 eye)
    {
        eye = default;
        var cameras = CameraManager.Instance();
        if (cameras == null || cameras->GetActiveCamera() == null) return false;
        eye = cameras->GetActiveCamera()->SceneCamera.Position;
        return true;
    }

    public void Draw(ImDrawListPtr draw, View view, Quaternion turn, Daylight light)
    {
        // Dessous, son contour plein et lissé : les facettes, elles, ont des bords nets.
        var outline = new List<Vector2>();
        var shown = new List<(Facet Facet, Vector2[] At, uint Ink)>(facets.Count / 2);
        var mean = Vector3.Zero;
        var toEye = Vector3.Normalize(view.Eye);
        foreach (var facet in facets)
        {
            if (Vector3.Dot(Vector3.Transform(facet.Face, turn), view.Eye - Vector3.Transform(facet.Spots[0], turn)) <= 0) continue;
            var at = Array.ConvertAll(facet.Spots, s => view.Of(Vector3.Transform(s, turn)));
            var colour = Lit(facet, Vector3.Transform(facet.Normal, turn), toEye, light);
            if (!facet.Over) outline.AddRange(at);
            mean += colour;
            shown.Add((facet, at, Ink(colour)));
        }

        if (shown.Count == 0) return;
        foreach (var spot in Hull(outline)) draw.PathLineTo(spot);
        draw.PathFillConvex(Ink(mean / shown.Count));
        var flags = draw.Flags;
        draw.Flags &= ~ImDrawListFlags.AntiAliasedFill; // lissées une à une, on verrait les jointures
        foreach (var (facet, at, ink) in shown)
            if (!facet.Over) draw.AddQuadFilled(at[0], at[1], at[2], at[3], ink);
        draw.Flags = flags;
        foreach (var (facet, at, ink) in shown)
            if (facet.Over)
            {
                foreach (var spot in at) draw.PathLineTo(spot);
                draw.PathFillConvex(ink);
            }
    }

    private static Vector3 Lit(Facet facet, Vector3 normal, Vector3 eye, Daylight light)
    {
        var sun = MathF.Max(0, Vector3.Dot(normal, light.From));
        var mirror = normal * 2 * Vector3.Dot(normal, eye) - eye;
        var shine = MathF.Pow(MathF.Max(0, Vector3.Dot(mirror, light.From)), facet.Gloss);
        if (!facet.Metal) return Soft(facet.Colour * (light.Shade * (0.75f + 0.25f * normal.Y) + light.Sun * sun * 0.72f) + light.Sun * shine * 0.35f);
        // Le métal reflète surtout ce qui l'entoure : le ciel s'il regarde en haut, le sol sinon.
        var around = (mirror.Y > 0 ? light.Sky * 0.55f + light.Sun * 0.45f : light.Ground * 0.9f + new Vector3(0.12f)) * (0.63f + 0.42f * MathF.Abs(mirror.Y));
        return Soft(facet.Colour * (around + light.Sun * sun * 0.45f) + light.Sun * new Vector3(0.6f, 0.5f, 0.3f) * shine);
    }

    // Les lumières fortes s'adoucissent au lieu de devenir toutes blanches.
    private static Vector3 Soft(Vector3 c) => new(Soft(c.X), Soft(c.Y), Soft(c.Z));
    private static float Soft(float v) => v < 0.7f ? MathF.Max(0, v) : 0.7f + 0.3f * (1 - MathF.Exp((0.7f - v) / 0.3f));
    private static uint Ink(Vector3 colour) => ImGui.ColorConvertFloat4ToU32(new Vector4(colour, 1));

    // Le contour qui entoure tous les points.
    private static List<Vector2> Hull(List<Vector2> spots)
    {
        spots.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var hull = new List<Vector2>();
        for (var pass = 0; pass < 2; pass++)
        {
            var start = hull.Count;
            foreach (var spot in spots)
            {
                while (hull.Count >= start + 2 && Cross(hull[^1] - hull[^2], spot - hull[^2]) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(spot);
            }

            hull.RemoveAt(hull.Count - 1);
            spots.Reverse();
        }

        return hull;

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    }

    // L'ombre au sol : des ovales de plus en plus petits, pour un bord flou.
    public static void Shadow(ImDrawListPtr draw, View ground, float radius, float dark)
    {
        for (var ring = 0; ring < 9; ring++)
        {
            var size = radius * (1.35f - ring * 0.1f);
            for (var i = 0; i < 32; i++)
            {
                var angle = i / 32f * MathF.Tau;
                draw.PathLineTo(ground.Of(new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * size));
            }

            draw.PathFillConvex(ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, dark / 7)));
        }
    }

    private static Vector3 Round(float radius, float angle, float z) => new(radius * MathF.Cos(angle), radius * MathF.Sin(angle), z);

    // La pièce : de l'or en relief. Pile, une étoile ; face, un visage inconnu ; une tranche striée.
    public static Solid Coin()
    {
        const float radius = 0.25f, half = 0.02f;
        const int rings = 16, parts = 56, ridges = 72;
        var coin = new Solid();
        foreach (var side in new[] { 1, -1 })
            for (var i = 0; i < rings; i++)
                for (var j = 0; j < parts; j++)
                {
                    var (r0, r1) = ((float)i / rings, (i + 1f) / rings);
                    var (a0, a1) = (j * MathF.Tau / parts, (j + 1) * MathF.Tau / parts);
                    var (r, a) = ((r0 + r1) / 2, (a0 + a1) / 2);
                    // La pente du relief penche la lumière.
                    const float e = 0.03f;
                    var along = (High(r + e, a, side) - High(MathF.Max(0, r - e), a, side)) / (2 * e * radius);
                    var across = (High(r, a + e, side) - High(r, a - e, side)) / (2 * e * radius * MathF.Max(0.12f, r));
                    var (c, s) = (MathF.Cos(a), MathF.Sin(a));
                    var normal = Vector3.Normalize(new Vector3(-(along * c - across * s) * 0.55f, -(along * s + across * c) * 0.55f, side));
                    coin.facets.Add(new([Spot(r0, a0), Spot(r1, a0), Spot(r1, a1), Spot(r0, a1)], normal, new Vector3(0, 0, side), new(0.93f, 0.62f, 0.2f), true, 30, false));

                    Vector3 Spot(float far, float angle) => Round(far * radius, angle, side * half);
                }

        for (var j = 0; j < ridges; j++)
        {
            var (a0, a1) = (j * MathF.Tau / ridges, (j + 1) * MathF.Tau / ridges);
            var normal = Round(1, (a0 + a1) / 2, 0);
            coin.facets.Add(new([Round(radius, a0, -half), Round(radius, a1, -half), Round(radius, a1, half), Round(radius, a0, half)], normal, normal,
                new Vector3(0.95f, 0.68f, 0.25f) * (j % 2 == 0 ? 1 : 0.55f), true, 14, false));
        }

        return coin;

        // Hauteur du relief.
        static float High(float r, float a, int side)
        {
            var high = r is > 0.84f and < 0.97f ? 0.01f : r >= 0.97f ? 0.004f : 0;
            if (side > 0)
            {
                var quarter = a / (MathF.PI / 2);
                var tip = MathF.Abs(quarter - MathF.Floor(quarter) - 0.5f) * 2;
                var star = 0.16f + 0.5f * tip * tip * tip;
                return high + (r < star ? 0.012f * (1 - 0.5f * r / star) : 0);
            }

            var (x, y) = (r * MathF.Cos(a), r * MathF.Sin(a));
            var head = x * x + (y - 0.24f) * (y - 0.24f) < 0.05f;
            var body = y is < -0.06f and > -0.5f && x * x / 0.17f + (y + 0.5f) * (y + 0.5f) / 0.19f < 1;
            return high + (head || body ? 0.011f : 0);
        }
    }

    // Les six faces du dé : leur direction, puis deux axes à plat. Les faces opposées font sept.
    private static readonly (Vector3 Out, Vector3 X, Vector3 Y, int Points)[] Faces =
    [
        (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, 1), (-Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, 6),
        (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 2), (-Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 5),
        (Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX, 3), (-Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX, 4),
    ];

    private static readonly Vector2[][] Points =
    [
        [new(0, 0)], [new(-1, -1), new(1, 1)], [new(-1, -1), new(0, 0), new(1, 1)], [new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)],
        [new(-1, -1), new(1, -1), new(0, 0), new(-1, 1), new(1, 1)], [new(-1, -1), new(1, -1), new(-1, 0), new(1, 0), new(-1, 1), new(1, 1)],
    ];

    // Le dé : ivoire, coins arrondis, points creusés ; le 1 est rouge.
    public static Solid Die()
    {
        const float half = 0.16f, round = 0.3f;
        const int cuts = 14;
        var die = new Solid();
        foreach (var (o, x, y, points) in Faces)
        {
            for (var i = 0; i < cuts; i++)
                for (var j = 0; j < cuts; j++)
                {
                    var (a, b, c, d) = (Spot(i, j), Spot(i + 1, j), Spot(i + 1, j + 1), Spot(i, j + 1));
                    var normal = Vector3.Normalize(a.Way + b.Way + c.Way + d.Way);
                    die.facets.Add(new([a.At, b.At, c.At, d.At], normal, normal, new(0.97f, 0.94f, 0.86f), false, 26, false));
                }

            foreach (var point in Points[points - 1])
            {
                var (edge, hole) = points == 1 ? (new Vector3(0.5f, 0.08f, 0.09f), new Vector3(0.72f, 0.13f, 0.13f)) : (new Vector3(0.1f, 0.11f, 0.17f), new Vector3(0.17f, 0.19f, 0.28f));
                var size = points == 1 ? 0.2f : 0.135f;
                die.facets.Add(new(Disc(point, size), o, o, edge, false, 40, true));
                die.facets.Add(new(Disc(point, size * 0.78f), o, o, hole, false, 40, true));
            }

            Vector3[] Disc(Vector2 middle, float size) => Enumerable.Range(0, 18).Select(i => i / 18f * MathF.Tau)
                .Select(angle => (o * 1.003f + x * (middle.X * 0.47f + MathF.Cos(angle) * size) + y * (middle.Y * 0.47f + MathF.Sin(angle) * size)) * half).ToArray();

            // Un point du cube, ramené sur ses arêtes et ses coins ronds ; plus serrés vers les bords.
            (Vector3 At, Vector3 Way) Spot(int i, int j)
            {
                var flat = o + x * Near(i) + y * Near(j);
                var inner = Vector3.Clamp(flat, new Vector3(round - 1), new Vector3(1 - round));
                var way = Vector3.Normalize(flat - inner);
                return ((inner + way * round) * half, way);
            }
        }

        return die;

        static float Near(int i)
        {
            var at = i * 2f / cuts - 1;
            return MathF.Sign(at) * (1 - MathF.Pow(1 - MathF.Abs(at), 1.35f));
        }
    }
}
