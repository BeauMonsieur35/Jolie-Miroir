using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// La Pièce aux mille facettes, lancée en l'air : elle monte en tournant, retombe sur le personnage, et tout explose.
public sealed class Toss : IDisposable
{
    public const float Lasts = 1.15f; // secondes, du lancer à l'explosion
    private const float Low = Burst.Middle, Top = 3.1f, Side = 0.3f; // hauteurs et rayon, en mètres
    private const float Turns = 5;

    private readonly VoicePlayer player = new();
    private short[]? ting;
    private DateTime? since;
    private Action? landed;
    public bool Running => since != null;

    public void Start(Action then)
    {
        (since, landed) = (DateTime.UtcNow, then);
        if (Burst.Loudness() is > 0 and var volume) player.Play(() => ting ??= Boom.Ting(), Boom.Rate, volume);
    }

    public void Dispose() => player.Dispose();

    public void Draw()
    {
        if (since is not { } start) return;
        var time = (float)(DateTime.UtcNow - start).TotalSeconds;
        if (time >= Lasts)
        {
            var then = landed;
            (since, landed) = (null, null);
            then?.Invoke();
            return;
        }

        if (!Burst.Project(Low, out var ground, out var metre)) return;
        var draw = ImGui.GetBackgroundDrawList(ImGuiHelpers.MainViewport);
        // Une traînée d'étincelles derrière elle.
        if (Plugin.Sparkles is { } sprites)
            for (var i = 9; i >= 1; i--)
            {
                var ago = time - i * 0.028f;
                if (ago < 0) continue;
                var sway = new Vector2(MathF.Sin(i * 2.4f) * 0.1f, 0) * metre;
                Burst.Put(draw, sprites, i % 3 == 0 ? 2 : 1, ground - new Vector2(0, Height(ago) * metre) + sway, metre * 0.2f * (1 - i / 11f), 0, new Vector3(1, 0.82f, 0.4f), 0.6f * (1 - i / 10f));
            }

        Coin(draw, ground - new Vector2(0, Height(time) * metre), Side * metre, time / Lasts * Turns * MathF.Tau);
    }

    // Au-dessus du point d'impact : une vraie chute, lente en haut.
    private static float Height(float time)
    {
        var way = time / Lasts * 2 - 1;
        return (Top - Low) * (1 - way * way);
    }

    private static void Coin(ImDrawListPtr draw, Vector2 at, float radius, float turn)
    {
        var (face, edge) = (MathF.Cos(turn), MathF.Sin(turn));
        var flat = MathF.Max(0.04f, MathF.Abs(face));
        var thick = new Vector2(0, radius * 0.16f * edge * MathF.Sign(face == 0 ? 1 : face));
        var (dark, rim, gold) = (Ink(0.5f, 0.3f, 0.06f), Ink(0.8f, 0.55f, 0.14f), Shade(new Vector3(1, 0.8f, 0.3f), 0.78f + 0.3f * flat));
        // La tranche : le même ovale, glissé d'un côté à l'autre.
        for (var i = 0; i <= 6; i++) Oval(at + thick * (i / 3f - 1), 1.04f, dark);
        for (var i = 1; i <= 5; i++) Oval(at + thick * (i / 3f - 1), 1, rim);
        var front = at - thick;
        Oval(front, 1, rim);
        Oval(front, 0.86f, gold);
        for (var i = 0; i < 24; i++) Dot(Spot(i / 24f * MathF.Tau, 0.74f), 0.035f, rim);
        if (face >= 0)
        {
            // Face : un visage inconnu.
            Blob(new Vector2(0, -0.2f), new Vector2(0.21f, 0.23f), dark, 0, MathF.Tau);
            Blob(new Vector2(0, 0.46f), new Vector2(0.4f, 0.38f), dark, MathF.PI, MathF.Tau);
        }
        else
        {
            // Pile : une étoile.
            for (var i = 0; i < 4; i++)
            {
                var way = i * MathF.PI / 2;
                draw.AddQuadFilled(front, Spot(way + 0.785f, 0.2f), Spot(way, 0.58f), Spot(way - 0.785f, 0.2f), dark);
            }
        }

        // L'éclat qui passe quand elle est de face.
        if (flat > 0.8f) draw.AddLine(Spot(-2.5f, 0.66f), Spot(-1.9f, 0.66f), ImGui.GetColorU32(new Vector4(1, 1, 1, (flat - 0.8f) * 4)), radius * 0.09f);

        Vector2 Spot(float angle, float far) => front + new Vector2(MathF.Cos(angle), MathF.Sin(angle) * flat) * radius * far;
        void Dot(Vector2 where, float size, uint colour) => draw.AddCircleFilled(where, MathF.Max(0.6f, radius * size), colour, 6);

        void Oval(Vector2 middle, float size, uint colour)
        {
            for (var i = 0; i < 40; i++)
            {
                var angle = i / 40f * MathF.Tau;
                draw.PathLineTo(middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle) * flat) * radius * size);
            }

            draw.PathFillConvex(colour);
        }

        void Blob(Vector2 middle, Vector2 size, uint colour, float from, float to)
        {
            for (var i = 0; i <= 20; i++)
            {
                var angle = from + (to - from) * i / 20;
                draw.PathLineTo(front + new Vector2(middle.X + MathF.Cos(angle) * size.X, (middle.Y + MathF.Sin(angle) * size.Y) * flat) * radius);
            }

            draw.PathFillConvex(colour);
        }
    }

    private static uint Ink(float r, float g, float b) => ImGui.ColorConvertFloat4ToU32(new Vector4(r, g, b, 1));
    private static uint Shade(Vector3 colour, float light) => ImGui.ColorConvertFloat4ToU32(new Vector4(Vector3.Min(colour * light, Vector3.One), 1));
}
