using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Temps de recharge écrit sur le dé et la pièce : « 5m », puis « 45 » dans la dernière minute.
internal static class Recharge
{
    // Une police par taille vraiment utilisée : jamais de texte étiré. Deux au plus, la carte et le panneau.
    private static readonly List<(int Size, IFontHandle Font)> fonts = new();

    private static IFontHandle Font(int pixels)
    {
        var at = fonts.FindIndex(f => f.Size == pixels);
        if (at >= 0) return fonts[at].Font;
        if (fonts.Count >= 3)
        {
            fonts[0].Font.Dispose();
            fonts.RemoveAt(0);
        }

        fonts.Add((pixels, Fonts.Make(pixels / ImGuiHelpers.GlobalScale, themed: false)));
        return fonts[^1].Font;
    }

    public static string Words(float left) => left > 60 ? $"{MathF.Ceiling(left / 60):0}m" : $"{MathF.Ceiling(left):0}";

    // Au milieu de l'icône, blanc bordé de noir.
    public static void Write(ImDrawListPtr draw, Vector2 min, float side, float left)
    {
        if (left <= 0) return;
        var high = (int)MathF.Max(11, MathF.Round(side * 0.5f));
        var font = Font(high);
        if (!Fonts.Ready(font)) return;
        using var pushed = Fonts.Push(font, high);
        var words = Words(left);
        var wide = ImGui.CalcTextSize(words) * (high / ImGui.GetFontSize());
        var at = new Vector2(MathF.Round(min.X + (side - wide.X) / 2), MathF.Round(min.Y + (side - wide.Y) / 2));
        for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                if (x != 0 || y != 0) draw.AddText(ImGui.GetFont(), high, at + new Vector2(x, y), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.9f)), words);
        draw.AddText(ImGui.GetFont(), high, at, 0xFFFFFFFF, words);
    }

    public static void Dispose()
    {
        foreach (var (_, font) in fonts) font.Dispose();
        fonts.Clear();
    }
}
