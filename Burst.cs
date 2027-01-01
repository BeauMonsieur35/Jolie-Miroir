using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Config;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Explosion colorée : un effet à nous, dessiné par-dessus le jeu à l'endroit du personnage. Il part aussitôt, sans rien charger.
public sealed class Burst : IDisposable
{
    public const string File = "jolie_explosion";
    private const int Bubble = 0, Dot = 1, Spark = 2; // place dans l'image des éclats
    private const float Lasts = 1.6f; // secondes
    public const float Middle = 0.9f; // hauteur du centre, en mètres

    private readonly record struct Piece(Vector2 Way, float Speed, float Side, float Life, float Turn, float Spin, int Kind, Vector3 Colour);

    private static readonly Vector3[] Colours =
        [new(1, 0.42f, 0.68f), new(1, 0.8f, 0.3f), new(0.35f, 0.9f, 0.85f), new(0.72f, 0.5f, 1), new(0.5f, 0.92f, 0.5f), new(1, 0.6f, 0.35f), new(0.42f, 0.7f, 1)];

    private readonly List<Piece> pieces = new();
    private readonly List<Piece> rays = new();
    private DateTime? since;
    private readonly VoicePlayer player = new();
    private short[]? boom; // calculé à la première explosion

    private float big = 1; // taille de celle en cours

    public void Start(float size = 1)
    {
        big = size;
        pieces.Clear();
        rays.Clear();
        for (var i = 0; i < 110 * size; i++) // plus grande : plus de confettis, pour rester aussi fournie
        {
            var angle = Roll(0, MathF.Tau);
            var kind = i % 5 < 2 ? 3 : i % 5 < 4 ? Spark : Dot; // 3 : confetti
            pieces.Add(new Piece(new Vector2(MathF.Cos(angle), MathF.Sin(angle)), Roll(1.5f, 7.5f), kind == Spark ? Roll(0.12f, 0.34f) : Roll(0.05f, 0.11f),
                Roll(0.7f, Lasts), Roll(0, MathF.Tau), Roll(-9, 9), kind, Colours[i % Colours.Length]));
        }

        for (var i = 0; i < 14; i++)
        {
            var angle = (i + Roll(-0.3f, 0.3f)) / 14 * MathF.Tau;
            rays.Add(new Piece(new Vector2(MathF.Cos(angle), MathF.Sin(angle)), 0, Roll(1.1f, 2.1f), 0.38f, 0, 0, Dot, Colours[i % Colours.Length]));
        }

        since = DateTime.UtcNow;
        if (Loudness() is > 0 and var volume) player.Play(() => boom ??= Boom.Make(), Boom.Rate, volume);
    }

    public void Dispose() => player.Dispose();

    // Le volume général et celui des effets du jeu : son coupé en jeu, explosion muette.
    internal static float Loudness()
    {
        var volume = 1f;
        foreach (var (mute, level) in new[] { (SystemConfigOption.IsSndMaster, SystemConfigOption.SoundMaster), (SystemConfigOption.IsSndSe, SystemConfigOption.SoundSe) })
        {
            if (Plugin.GameConfig.TryGet(mute, out bool off) && off) return 0;
            if (Plugin.GameConfig.TryGet(level, out uint at)) volume *= Math.Min(at, 100) / 100f;
        }

        return volume;
    }

    private static float Roll(float from, float to) => from + Random.Shared.NextSingle() * (to - from);

    // À chaque image, avant les fenêtres.
    public unsafe void Draw()
    {
        if (since is not { } start) return;
        var time = (float)(DateTime.UtcNow - start).TotalSeconds;
        if (time >= Lasts || Control.GetLocalPlayer() == null) { since = null; return; }
        if (Plugin.Sparkles is not { } sprites || !Project(Middle, out var at, out var metre)) return;
        metre *= big;

        var draw = ImGui.GetBackgroundDrawList(ImGuiHelpers.MainViewport);

        // Éclair, puis deux ondes.
        Put(draw, sprites, Dot, at, metre * (2.6f + 1.8f * Ease(time / 0.45f)), 0, new Vector3(1, 0.86f, 0.95f), 0.95f * Fade(time, 0.5f));
        Put(draw, sprites, Dot, at, metre * 1.7f, 0, Vector3.One, Fade(time, 0.3f));
        Put(draw, sprites, Bubble, at, metre * 3.6f * Ease(time / 0.6f), 0, Colours[2], 0.75f * Fade(time, 0.6f));
        Put(draw, sprites, Bubble, at, metre * 2.5f * Ease((time - 0.09f) / 0.6f), 0, Colours[0], 0.75f * Fade(time - 0.09f, 0.6f));

        foreach (var ray in rays)
        {
            if (time >= ray.Life) continue;
            var head = Ease(time / ray.Life) * ray.Side * metre;
            var tail = head * MathF.Min(1, time / ray.Life);
            var across = new Vector2(-ray.Way.Y, ray.Way.X) * metre * 0.05f;
            var (from, to) = (at + ray.Way * tail, at + ray.Way * head);
            draw.AddImageQuad(sprites.Handle, from - across, to - across, to + across, from + across, new Vector2(1 / 3f, 0), new Vector2(2 / 3f, 0), new Vector2(2 / 3f, 1), new Vector2(1 / 3f, 1), Tint(ray.Colour, Fade(time, ray.Life)));
        }

        foreach (var piece in pieces)
        {
            if (time >= piece.Life) continue;
            // Lancé fort, freiné par l'air, puis il retombe.
            const float air = 3.4f;
            var spot = at + (piece.Way * piece.Speed * (1 - MathF.Exp(-air * time)) / air + new Vector2(0, 0.55f * time * time)) * metre;
            var light = MathF.Min(1, (piece.Life - time) / 0.4f);
            var turn = piece.Turn + piece.Spin * time;
            if (piece.Kind == 3)
            {
                var along = new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * piece.Side * metre * 0.5f;
                var across = new Vector2(-along.Y, along.X) * 0.6f * MathF.Cos(turn * 1.7f); // il tourne sur lui-même
                draw.AddQuadFilled(spot - along - across, spot + along - across, spot + along + across, spot - along + across, Tint(piece.Colour, light));
                continue;
            }

            var twinkle = piece.Kind == Spark ? 0.75f + 0.25f * MathF.Sin(time * 22 + piece.Turn) : 1;
            Put(draw, sprites, Dot, spot, piece.Side * metre * 1.5f, 0, piece.Colour, light * 0.5f);
            Put(draw, sprites, piece.Kind, spot, piece.Side * metre * twinkle, turn * 0.15f, Vector3.Lerp(piece.Colour, Vector3.One, 0.35f), light);
        }
    }

    // Un point au-dessus des pieds du personnage, et la taille d'un mètre à l'écran à cette distance :
    // la plus grande des trois directions, pour ne pas dépendre de l'angle de vue.
    internal static unsafe bool Project(float height, out Vector2 at, out float metre)
    {
        (at, metre) = (default, 0);
        var self = Control.GetLocalPlayer();
        if (self == null) return false;
        var place = new Vector3(self->Position.X, self->Position.Y + height, self->Position.Z);
        if (!Plugin.GameGui.WorldToScreen(place, out at)) return false;
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            if (Plugin.GameGui.WorldToScreen(place + axis * 0.5f, out var beside)) metre = MathF.Max(metre, Vector2.Distance(at, beside) * 2);
        metre = MathF.Min(metre, ImGuiHelpers.MainViewport.Size.Y);
        return metre >= 2;
    }

    private static float Ease(float way) => 1 - MathF.Pow(1 - Math.Clamp(way, 0, 1), 3);

    private static float Fade(float time, float life) => time < 0 ? 0 : 1 - Math.Clamp(time / life, 0, 1);

    private static uint Tint(Vector3 colour, float light) => ImGui.ColorConvertFloat4ToU32(new Vector4(colour, Math.Clamp(light, 0, 1)));

    internal static void Put(ImDrawListPtr draw, IDalamudTextureWrap sprites, int which, Vector2 at, float side, float turn, Vector3 colour, float light)
    {
        if (light <= 0 || side <= 0) return;
        var x = new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * side / 2;
        var y = new Vector2(-x.Y, x.X);
        draw.AddImageQuad(sprites.Handle, at - x - y, at + x - y, at + x + y, at - x + y, new Vector2(which / 3f, 0), new Vector2((which + 1) / 3f, 0), new Vector2((which + 1) / 3f, 1), new Vector2(which / 3f, 1), Tint(colour, light));
    }
}
