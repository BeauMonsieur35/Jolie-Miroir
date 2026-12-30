using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace JolieMiroir;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/miroir";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider Readback { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static ISigScanner Scanner { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Warmup warmup = new(); // en premier : prépare le code pendant que le reste se charge
    private bool shown;
    private readonly Config config;
    private readonly Disguise disguise;
    private readonly Preview preview;
    private readonly Mixes mixes;
    private readonly Window window;
    private readonly SkinPanel panel;
    private readonly Sparkle sparkle;
    private readonly Auto auto;
    private readonly Keep keep;
    private readonly Task<ItemBook> items = Task.Run(() => new ItemBook(DataManager.Excel)); // un quart de seconde de lecture, hors du jeu

    // Lus d'avance eux aussi : les choix de l'esthéticien et les images de la fenêtre, gardées en mémoire.
    private readonly Task choices = Task.Run(() => new ChoiceBook(DataManager.Excel, _ => null).Get(1, 0));
    private readonly Task<Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap>[] pictures = new[] { "fond.jpg", "eclats.png", "fleur_grand.png", "lunettes.png" }
        .Select(n => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images." + n).RentAsync()).ToArray();

    // null tant que la liste des objets se prépare.
    private ItemBook? Items() => items.IsCompletedSuccessfully ? items.Result : null;

    public Plugin()
    {
        var upgraded = false;
        if (PluginInterface.GetPluginConfig() is Config saved)
        {
            config = saved;
            upgraded = config.Version < 3; // une ombrelle mise par la 0.1.9 ou la 0.1.10 est à ranger
            var old = config.Version;
            if (config.Upgrade())
            {
                // À refaire : les tenues, sur le vrai personnage (avant la version 4).
                // Avant la 7 : toutes les têtes, prises de travers.
                if (old < 7) config.Skins.Where(s => s.Part == Part.Outfit ? old < 4 : true).ToList().ForEach(Window.DropPhoto);
                PluginInterface.SavePluginConfig(config);
            }
        }
        else
        {
            config = new Config();
            MapButton.Place(config);
            PluginInterface.SavePluginConfig(config);
        }

        disguise = new Disguise(Items);
        if (upgraded) Framework.RunOnFrameworkThread(Disguise.PutAway);
        preview = new Preview(Items);
        mixes = new Mixes(config);
        Framework.Update += Mix;
        sparkle = new Sparkle();
        Framework.Update += sparkle.Tick;
        // L'explosion part avec le changement, qu'elle cache ; les effets du jeu attendent que le personnage soit là.
        disguise.Changing = change => { if (config.Sparkle && config.EffectOf(change) == Burst.File) sparkle.Burst.Start(); };
        disguise.Changed = change => { if (config.Sparkle && config.EffectOf(change) != Burst.File) sparkle.Play(config.EffectOf(change)); };
        window = new Window(config, disguise, preview, mixes, sparkle, Items);
        auto = new Auto(config, disguise, window);
        keep = new Keep(config, disguise, window, auto, Items);
        Framework.Update += keep.Tick; // avant auto : il attend que le skin soit remis
        Framework.Update += auto.Tick;
        panel = new SkinPanel(config, disguise, window);
        Commands.AddHandler(Command, new CommandInfo((_, words) =>
        {
            if (words.Trim().Equals("skins", StringComparison.OrdinalIgnoreCase)) panel.Toggle();
            else window.IsOpen = !window.IsOpen;
        }) { HelpMessage = "Ouvre la fenêtre de Jolie-Miroir. « /miroir skins » ouvre le panneau des skins." });
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += Open;
        PluginInterface.UiBuilder.OpenConfigUi += Open;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= Open;
        PluginInterface.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler(Command);
        Framework.Update -= Mix;
        Framework.Update -= auto.Tick;
        Framework.Update -= keep.Tick;
        Framework.Update -= sparkle.Tick;
        Framework.RunOnFrameworkThread(sparkle.Settle).Wait(2000);
        Framework.RunOnFrameworkThread(preview.Dispose).Wait(2000);
        disguise.Dispose();
        Framework.RunOnFrameworkThread(mixes.Dispose).Wait(2000);
        window.Dispose();
        panel.Dispose();
        warmup.Dispose();
        foreach (var picture in pictures) picture.ContinueWith(p => { if (p.IsCompletedSuccessfully) p.Result.Dispose(); else _ = p.Exception; });
    }

    // La fleur sur fond transparent, une fois chargée.
    // Ciel et éclats du décor de l'aperçu ; null tant qu'ils ne sont pas chargés.
    internal static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? Sky => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images.fond.jpg").GetWrapOrDefault();
    internal static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? Sparkles => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images.eclats.png").GetWrapOrDefault();

    internal static ImTextureID? Flower(string name) => Textures.GetFromManifestResource(typeof(Plugin).Assembly, $"JolieMiroir.images.{name}.png").GetWrapOrDefault()?.Handle;

    private void Mix(IFramework framework) => mixes.Tick();

    private string? refused; // pourquoi la dernière surprise n'a pas pu se mettre

    private void Open() => window.IsOpen = true;

    private void Draw()
    {
        sparkle.Burst.Draw();
        if (!warmup.Ready) return;
        var clock = shown ? null : System.Diagnostics.Stopwatch.StartNew();
        var nothing = config.SurpriseMix == Blend.None;
        var tip = (refused ?? (nothing ? "Rien à mélanger pour l'instant." : "Jolie-Miroir : clic pour un look au hasard, mis tout de suite")) + "\nClic droit : choisir ce qui est mélangé";
        var (opened, skins, surprise, mix, over) = MapButton.Draw(config, tip);
        if (!over) refused = null;
        if (surprise && !nothing) refused = window.SurpriseNow();
        if (mix) window.OpenSurprise();
        if (opened) window.IsOpen = !window.IsOpen;
        if (skins) panel.Toggle();
        window.Draw();
        panel.Draw();
        Escape.Draw();
        if (clock == null) return;
        shown = true;
        Log.Information($"Préparé en {warmup.Took} ms, première image en {clock.ElapsedMilliseconds} ms");
    }
}
