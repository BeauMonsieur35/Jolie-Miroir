using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Polices de Jolie-Auras : Barlow pour les textes, Urbanist pour les titres (licence OFL).
internal static class Fonts
{
    private static readonly ushort[] Letters = { 0x20, 0x17F, 0x2010, 0x2044, 0x20AC, 0x20AC, 0 };

    public static IFontHandle Make(float size, bool title = false) =>
        Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
        {
            var pixels = size * ImGuiHelpers.GlobalScale;
            var file = title ? "Urbanist-ExtraBold.ttf" : "Barlow-Medium.ttf";
            var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("JolieMiroir.Polices." + file)!;
            var font = tk.AddFontFromStream(stream, new SafeFontConfig { SizePx = pixels, GlyphRanges = Letters }, false, file);
            tk.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium, new SafeFontConfig { SizePx = pixels, MergeFont = font });
            tk.Font = font;
        }));

    // Prête, ou impossible à charger : dans les deux cas, inutile d'attendre plus.
    public static bool Ready(IFontHandle handle) => handle.Available || handle.LoadException != null;

    // Police seule (fenêtres) : pareil, le texte a sa bonne taille dès la première image.
    public static IDisposable Push(IFontHandle handle, float size) => handle.Available ? handle.Push() : new Stand(null, size);

    // Police de remplacement, étirée à la taille voulue le temps que la vraie se charge.
    private sealed class Stand : IDisposable
    {
        private readonly IDisposable? held;
        private readonly ImFontPtr font;
        private readonly float before;
        private bool done;

        public Stand(IFontHandle? close, float size)
        {
            held = close?.Push();
            font = close != null ? ImGui.GetFont() : ImGui.GetIO().FontDefault;
            if (font.IsNull) font = ImGui.GetFont();
            before = font.Scale;
            if (font.FontSize > 0) font.Scale = size / font.FontSize;
            ImGui.PushFont(font);
        }

        public void Dispose()
        {
            if (done) return;
            done = true;
            // L'échelle d'abord : la police d'avant, si c'est la même, reprend ainsi sa taille.
            font.Scale = before;
            ImGui.PopFont();
            held?.Dispose();
        }
    }
}
