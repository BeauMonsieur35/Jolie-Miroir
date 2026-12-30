using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace JolieMiroir;

// Décor animé de l'aperçu : le ciel, des étoiles qui scintillent, des bulles qui montent, une étoile filante de temps en temps.
// Redessiné dans une seule image, montrée derrière le personnage par le jeu et sur les côtés par la fenêtre.
public sealed class Backdrop : IDisposable
{
    private static readonly Vector2 Size = new(576, 960);
    private const int Bubble = 0, Dot = 1, Spark = 2; // place dans l'image des éclats

    private readonly record struct Speck(Vector2 At, float Side, Vector3 Colour, float Light, float Speed, float Phase);

    private readonly Speck[] stars, sparks, bubbles;
    private IDrawListTextureWrap? canvas;
    private ImDrawListPtr list;
    private bool drawn, broken;
    private float crop = 1;

    public Backdrop()
    {
        var dice = new Random(7);
        float Roll(float from, float to) => from + dice.NextSingle() * (to - from);
        Vector3[] tints = [new(1, 0.67f, 0.84f), new(0.67f, 0.75f, 1), new(0.78f, 0.63f, 1), new(1, 0.84f, 0.71f)];
        var white = new Vector3(0.94f, 0.91f, 1);
        // Rien près des bords : la fenêtre les prolonge de chaque côté.
        stars = Enumerable.Range(0, 110).Select(_ => new Speck(new(Roll(0.05f, 0.95f), MathF.Pow(Roll(0, 1), 1.4f) * 0.7f), Roll(4, 9), white, Roll(0.3f, 0.85f), Roll(0.5f, 2.2f), Roll(0, 6.28f))).ToArray();
        sparks = new Vector3[] { new(0.17f, 0.15f, 62), new(0.83f, 0.23f, 50), new(0.77f, 0.09f, 36), new(0.13f, 0.41f, 36), new(0.87f, 0.48f, 42), new(0.28f, 0.27f, 26), new(0.7f, 0.34f, 24) }
            .Select(s => new Speck(new(s.X, s.Y), s.Z, new(1, 0.92f, 0.98f), 0.9f, Roll(0.5f, 1.1f), Roll(0, 6.28f))).ToArray();
        bubbles = Enumerable.Range(0, 26).Select(i => new Speck(new(Roll(0.16f, 0.84f), 0), Roll(24, 88), tints[i % 4], Roll(0.1f, 0.24f), Roll(0.018f, 0.04f), Roll(0, 1))).ToArray();
    }

    // L'image à montrer ; le ciel seul si l'animation n'est pas possible.
    public IDalamudTextureWrap? Picture => drawn && !broken ? canvas : broken ? Plugin.Sky : null;

    // Une image de l'animation ; à appeler pendant le dessin de la fenêtre.
    // crop : l'image dépasse du cadre d'autant en hauteur ; le décor se resserre pour y tenir en entier.
    public unsafe void Draw(float crop)
    {
        if (broken || Plugin.Sky is not { } sky || Plugin.Sparkles is not { } sprites) return;
        try
        {
            if (canvas == null)
            {
                canvas = Plugin.Textures.CreateDrawListTexture("Jolie-Miroir : décor");
                canvas.Size = Size;
                canvas.ClearColor = new Vector4(0, 0, 0, 1);
                list = ImGui.ImDrawList(ImGui.GetDrawListSharedData());
            }

            var now = (float)(ImGui.GetTime() % 3600);
            list._ResetForNewFrame();
            list.PushClipRect(Vector2.Zero, Size);
            this.crop = crop;
            list.AddImage(sky.Handle, Place(Vector2.Zero), Place(Vector2.One));

            foreach (var b in bubbles)
            {
                // De bas en haut, en apparaissant et en s'effaçant doucement.
                var way = (b.Phase + now * b.Speed) % 1;
                var at = new Vector2(b.At.X + 0.025f * MathF.Sin(now * 0.35f + b.Phase * 20), 0.9f - 0.5f * way);
                Put(sprites, Bubble, Place(at), b.Side, b.Colour, b.Light * MathF.Sin(way * MathF.PI));
            }

            foreach (var s in stars) Put(sprites, Dot, Place(s.At), s.Side, s.Colour, s.Light * (0.6f + 0.4f * MathF.Sin(now * s.Speed + s.Phase)));
            foreach (var s in sparks)
            {
                var beat = 0.5f + 0.5f * MathF.Sin(now * s.Speed + s.Phase);
                Put(sprites, Spark, Place(s.At), s.Side * (0.65f + 0.35f * beat), s.Colour, s.Light * (0.35f + 0.65f * beat));
            }

            Shoot(sprites, now);
            list.PopClipRect();
            canvas.Draw(list, Vector2.Zero, Vector2.One);
            drawn = true;
        }
        catch (Exception e)
        {
            broken = true;
            Plugin.Log.Error(e, "Décor non animé");
        }
    }

    private Vector2 Place(Vector2 at) => new Vector2(at.X, 0.5f + (at.Y - 0.5f) / crop) * Size;

    private void Put(IDalamudTextureWrap sprites, int which, Vector2 at, float side, Vector3 colour, float light)
    {
        var half = new Vector2(side / 2 / crop);
        list.AddImage(sprites.Handle, at - half, at + half, new Vector2(which / 3f, 0), new Vector2((which + 1) / 3f, 1), ImGui.ColorConvertFloat4ToU32(new Vector4(colour, Math.Clamp(light, 0, 1))));
    }

    // Une étoile filante toutes les 11 secondes, jamais tout à fait au même endroit.
    private void Shoot(IDalamudTextureWrap sprites, float now)
    {
        const float every = 11, lasts = 1.1f;
        var turn = MathF.Floor(now / every);
        var way = (now - turn * every) / lasts;
        if (way >= 1) return;
        var from = new Vector2(0.2f + 0.3f * (turn * 0.618f % 1), 0.05f + 0.15f * (turn * 0.414f % 1));
        var along = Vector2.Normalize(new Vector2(1, 0.42f));
        var across = new Vector2(-along.Y, along.X) * 3 / crop;
        var head = Place(from) + along * 230 * way / crop;
        var tail = head - along * 95 / crop * MathF.Sin(way * MathF.PI);
        var colour = ImGui.ColorConvertFloat4ToU32(new Vector4(1, 0.95f, 1, 0.85f * MathF.Sin(way * MathF.PI)));
        // La moitié droite du point doux : vive en tête, effacée au bout.
        list.AddImageQuad(sprites.Handle, head - across, tail - across, tail + across, head + across, new Vector2(0.5f, 0), new Vector2(2 / 3f, 0), new Vector2(2 / 3f, 1), new Vector2(0.5f, 1), colour);
    }

    public void Dispose()
    {
        broken = true;
        if (canvas == null) return;
        list.Destroy();
        canvas.Dispose();
        canvas = null;
    }
}
