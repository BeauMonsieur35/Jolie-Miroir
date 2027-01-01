using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// La Pièce aux mille facettes, ou le dé de la Surprise, lancés en l'air : ils montent en tournant, retombent sur le personnage, et tout explose.
// Dessinés par-dessus le jeu, mais à leur vraie place : perspective, lumière de l'heure, ombre au sol.
public sealed class Toss : IDisposable
{
    public const float Lasts = 1.15f; // secondes, du lancer à l'explosion
    private const float Low = Burst.Middle, Top = 3.1f; // hauteurs, en mètres
    private const float Turns = 5;

    private readonly VoicePlayer player = new();
    private short[]? ting, rattle;
    private bool die; // un dé ; sinon la pièce
    private Vector3 tilt; // chaque lancer du dé roule autrement
    private Solid? coin, cube; // construits au premier lancer
    private Daylight light;
    private DateTime? since;
    private Action? landed;
    public bool Running => since != null;

    public void Start(bool dice, Action then)
    {
        (since, landed, die) = (DateTime.UtcNow, then, dice);
        tilt = new Vector3(Random.Shared.NextSingle(), Random.Shared.NextSingle(), Random.Shared.NextSingle()) * MathF.Tau;
        light = Daylight.Now();
        if (Burst.Loudness() is > 0 and var volume) player.Play(() => dice ? rattle ??= Boom.Rattle() : ting ??= Boom.Ting(), Boom.Rate, volume);
    }

    public void Dispose() => player.Dispose();

    public unsafe void Draw()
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

        var self = Control.GetLocalPlayer();
        if (self == null || !Solid.Eye(out var eye)) return;
        // Un peu devant le personnage, du côté de la caméra : l'ombre ne tombe pas sur ses pieds.
        Vector3 feet = self->Position;
        var side = eye - feet;
        var yaw = MathF.Atan2(side.X, side.Z);
        feet += new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)) * 0.3f;
        var high = Low + Height(time);
        var draw = ImGui.GetBackgroundDrawList(ImGuiHelpers.MainViewport);

        // L'ombre : plus nette et plus foncée en retombant, un peu décalée à l'opposé de la lumière.
        var cast = new Vector3(-light.From.X, 0, -light.From.Z) * 0.12f * high;
        if (Solid.View.From(feet + cast + new Vector3(0, 0.02f, 0), eye, out var ground)) Solid.Shadow(draw, ground, 0.2f + 0.04f * high, light.Dark * (1.1f - 0.25f * high));

        // Le flou du mouvement : des voiles à peine visibles, là où il vient de passer.
        if (Plugin.Sparkles is { } sprites)
            for (var i = 8; i >= 1; i--)
            {
                var ago = time - i * 0.012f;
                if (ago < 0 || !Solid.View.From(feet + new Vector3(0, Low + Height(ago), 0), eye, out var was)) continue;
                Burst.Put(draw, sprites, 1, was.At, was.Metre * 0.6f * (1 - i * 0.04f), 0, Vector3.Min(light.Shade + light.Sun * 0.5f, Vector3.One), 0.09f * (1 - i / 9f));
            }

        if (!Solid.View.From(feet + new Vector3(0, high, 0), eye, out var view)) return;
        var way = time / Lasts * MathF.Tau;
        if (die) (cube ??= Solid.Die()).Draw(draw, view, Quaternion.CreateFromYawPitchRoll(tilt.X + 2.6f * way, tilt.Y + 1.7f * way, tilt.Z + 0.9f * way), light);
        else (coin ??= Solid.Coin()).Draw(draw, view, Quaternion.CreateFromYawPitchRoll(yaw + 0.35f, -Turns * way, 0.15f), light); // lancée du pouce : elle tourne face à la caméra
    }

    // Au-dessus du point d'impact : une vraie chute, lente en haut.
    private static float Height(float time)
    {
        var way = time / Lasts * 2 - 1;
        return (Top - Low) * (1 - way * way);
    }
}
