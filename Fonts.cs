using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Polices de Jolie-Auras : Barlow pour les textes, Urbanist pour les titres (licence OFL).
internal static class Fonts
{
    private static readonly ushort[] Letters = { 0x20, 0x17F, 0x2010, 0x2044, 0x20AC, 0x20AC, 0 };
    // Caractères pris dans la police de Dalamud. Sans limite, elle prépare aussi des dizaines de milliers de caractères
    // chinois, japonais et coréens : 0,7 s par police, pendant lesquelles tout s'écrit dans une autre.
    // Nul (tous) seulement si le jeu est dans une de ces langues.
    private static ushort[]? Others => Plugin.DataManager.Language is Dalamud.Game.ClientLanguage.English or Dalamud.Game.ClientLanguage.French or Dalamud.Game.ClientLanguage.German ? Signs : null;
    private static readonly ushort[] Signs = { 0x20, 0x24F, 0x370, 0x52F, 0x2000, 0x22FF, 0x2460, 0x27BF, 0x3000, 0x303F, 0 };

    public static IFontHandle Make(float size, bool title = false, bool themed = true) =>
        Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
        {
            var pixels = size * ImGuiHelpers.GlobalScale;
            var file = title ? "Urbanist-ExtraBold.ttf" : "Barlow-Medium.ttf";
            var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("JolieMiroir.Polices." + file)!;
            var font = themed && Theme.Face > 0 ? Faces.Make(tk, Theme.Face, title, pixels, Letters) : themed && Theme.Font(title) is { } other
                ? tk.AddFontFromFile(other, new SafeFontConfig { SizePx = pixels, GlyphRanges = Letters })
                : tk.AddFontFromStream(stream, new SafeFontConfig { SizePx = pixels, GlyphRanges = Letters }, false, file);
            tk.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium, new SafeFontConfig { SizePx = pixels, MergeFont = font, GlyphRanges = Others });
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
