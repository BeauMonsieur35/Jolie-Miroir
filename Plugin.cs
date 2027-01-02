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
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Warmup warmup = new(); // en premier : prépare le code pendant que le reste se charge
    private bool shown;
    private readonly Config config;
    private readonly Disguise disguise;
    private readonly Preview preview;
    private readonly Mixes mixes;
    private readonly Window window;
    private readonly SkinPanel panel;
    private readonly SheetLabel label;
    private readonly TimerIcon timer;
    private readonly Sparkle sparkle;
    private readonly Auto auto;
    private readonly Keep keep;
    private readonly Mirages mirages;
    private readonly Task<ItemBook> items = Task.Run(() => new ItemBook(DataManager.Excel)); // un quart de seconde de lecture, hors du jeu

    // Lues d'avance elles aussi : les images de la fenêtre, gardées en mémoire.
    private readonly Task<Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap>[] pictures = new[] { "fond.jpg", "eclats.png", "fleur_grand.png", "lunettes.png" }
        .Select(n => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images." + n).RentAsync()).ToArray();

    // null tant que la liste des objets se prépare.
    private ItemBook? Items() => items.IsCompletedSuccessfully ? items.Result : null;

    public Plugin()
    {
        Theme.Start(); // avant les polices
        Task.Run(() => new ChoiceBook(DataManager.Excel, _ => null).Get(1, 0)); // les choix de l'esthéticien, lus d'avance eux aussi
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
                // Avant la 8 : les PNJ, photographiés avec un visage de joueur.
                if (old < 8) config.Skins.Where(s => s.Part == Part.Npc || s.Part != Part.Outfit && s.Look is { Length: Look.Size } look && (look[5] > 200 || look[6] > 200)).ToList().ForEach(Window.DropPhoto);
                PluginInterface.SavePluginConfig(config);
            }
        }
        else
        {
            config = new Config { Version = Config.Latest }; // rien d'ancien à convertir au prochain démarrage
            MapButton.Place(config);
            PluginInterface.SavePluginConfig(config);
        }

        disguise = new Disguise(Items, config) { FrameScenes = config.FrameScenes };
        if (upgraded) Framework.RunOnFrameworkThread(Disguise.PutAway);
        preview = new Preview(Items);
        disguise.Mannequin = preview;
        mixes = new Mixes(config);
        Framework.Update += Mix;
        sparkle = new Sparkle();
        Framework.Update += sparkle.Tick;
        // L'effet part d'abord ; le changement se fait au moment où il cache le personnage. Notre explosion cache tout dès sa première image.
        disguise.Changing = (change, hidden) =>
        {
            if (window!.BigBurst) sparkle.Burst.Start(2);
            else if (config.Sparkle) return sparkle.Play(config.EffectOf(change), hidden);
            return false;
        }; // celle de la pièce et du dé est deux fois plus grande
        disguise.Changed = _ =>
        {
            if (window!.BigBurst) window.BigBurst = false; // déjà explosé
            else sparkle.Resume();
        };
        window = new Window(config, disguise, preview, mixes, sparkle, Items);
        window.Dresser = mirages = new Mirages(config, Items);
        disguise.Returned = window.FollowAuto;
        auto = new Auto(config, disguise, window);
        keep = new Keep(config, disguise, window, auto, Items);
        Framework.Update += keep.Tick; // avant auto : il attend que le skin soit remis
        Framework.Update += auto.Tick;
        panel = new SkinPanel(config, disguise, window);
        label = new SheetLabel(config, disguise);
        timer = new TimerIcon(config, disguise);
        Commands.AddHandler(Command, new CommandInfo((_, words) =>
        {
            switch (words.Trim().ToLowerInvariant())
            {
                case "skins": panel.Toggle(); break;
                case "surprise": Surprise(); break;
                case "piece" or "pièce": Tell(window.TossCoin()); break;
                case "garderobe" or "garde-robe": Tell(panel.Wardrobe()); break;
                case "melange" or "mélange": Mix(); break;
                case "facettes": CoinPage(); break;
                case "retirer": TakeOff(); break;
                default: window.Toggle(); break;
            }
        }) { HelpMessage = "Ouvre la fenêtre de Jolie-Miroir. « /miroir skins » : le panneau des skins. « /miroir surprise » : un look au hasard, tout de suite. « /miroir piece » : l'apparence d'un PNJ au hasard. « /miroir garderobe » : une de tes tenues enregistrées, au hasard. « /miroir melange » : choisir ce qui est mélangé. « /miroir facettes » : les réglages de la pièce. « /miroir retirer » : retire le skin porté." });
        // Pour les barres d'infos de Jolie-Auras : secondes de recharge restantes de « surprise », « piece » ou « garderobe ».
        recharge.RegisterFunc(what => what switch { "surprise" => window.SurpriseLeft, "piece" => window.CoinLeft, "garderobe" => panel.WardrobeLeft, _ => 0 });
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += Open;
        PluginInterface.UiBuilder.OpenConfigUi += Open;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= Draw;
        Theme.Stop();
        recharge.UnregisterFunc();
        Recharge.Dispose();
        PluginInterface.UiBuilder.OpenMainUi -= Open;
        PluginInterface.UiBuilder.OpenConfigUi -= Open;
        Commands.RemoveHandler(Command);
        Framework.Update -= Mix;
        Framework.Update -= auto.Tick;
        Framework.Update -= keep.Tick;
        Framework.Update -= sparkle.Tick;
        Framework.RunOnFrameworkThread(sparkle.Settle).Wait(2000);
        Framework.RunOnFrameworkThread(mirages.Dispose).Wait(2000);
        sparkle.Burst.Dispose();
        Framework.RunOnFrameworkThread(preview.Dispose).Wait(2000);
        disguise.Dispose();
        Framework.RunOnFrameworkThread(mixes.Dispose).Wait(2000);
        window.Dispose();
        panel.Dispose();
        label.Dispose();
        timer.Dispose();
        warmup.Dispose();
        foreach (var picture in pictures) picture.ContinueWith(p => { if (p.IsCompletedSuccessfully) p.Result.Dispose(); else _ = p.Exception; });
    }

    // La fleur sur fond transparent, une fois chargée.
    // Ciel et éclats du décor de l'aperçu ; null tant qu'ils ne sont pas chargés.
    internal static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? Sky => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images.fond.jpg").GetWrapOrDefault();
    internal static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? Sparkles => Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.images.eclats.png").GetWrapOrDefault();

    private readonly Dalamud.Plugin.Ipc.ICallGateProvider<string, float> recharge = PluginInterface.GetIpcProvider<string, float>("JolieMiroir.Recharge");

    private void Surprise() => Tell(config.SurpriseMix == Blend.None ? "Rien à mélanger pour l'instant." : window.SurpriseNow(true));

    private void Mix()
    {
        window.Open();
        window.OpenSurprise();
    }

    private void CoinPage()
    {
        window.Open();
        window.OpenCoin();
    }

    private static readonly Dictionary<string, Dalamud.Interface.Textures.ISharedImmediateTexture> flowers = new(); // demandées à chaque image
    internal static ImTextureID? Flower(string name)
    {
        if (!flowers.TryGetValue(name, out var picture)) flowers[name] = picture = Textures.GetFromManifestResource(typeof(Plugin).Assembly, $"JolieMiroir.images.{name}.png");
        return picture.GetWrapOrDefault()?.Handle;
    }

    private void Mix(IFramework framework) => mixes.Tick();

    private void Open() => window.Open();

    // Comme le clic droit sur l'icône du skin en cours : ce qui était porté avant revient, s'il y avait une durée.
    private void TakeOff()
    {
        var why = disguise.Wanted == null ? "Aucun skin en place." : (disguise.Loan == null ? disguise.Stuck : null) ?? disguise.Blocked(disguise.Loan?.Back?.Look);
        if (why == null) Framework.RunOnFrameworkThread(() => disguise.Remove());
        Tell(why);
    }

    // Une commande n'a pas de bulle où dire pourquoi elle n'a rien fait.
    private static void Tell(string? why)
    {
        if (why != null) Chat.Print(why, "Jolie-Miroir");
    }

    private void Draw()
    {
        (Ui.StripColor, Ui.BackColor) = (Ui.StripDefault, Ui.BackDefault);
        Theme.Apply(); // celui de Jolie-UI, s'il est là
        sparkle.Burst.Draw();
        window.DrawToss();
        if (!warmup.Ready) return;
        var clock = shown ? null : System.Diagnostics.Stopwatch.StartNew();
        var (opened, skins, surprise, mix, coin, coinSet) = MapButton.Draw(config, window.SurpriseLeft, window.CoinLeft);
        if (opened) window.Toggle();
        if (skins) panel.Toggle();
        if (surprise && window.SurpriseLeft <= 0) Surprise(); // en recharge : l'info-bulle le dit déjà
        if (coin && window.CoinLeft <= 0) Tell(window.TossCoin());
        if (mix) Mix();
        if (coinSet) CoinPage();

        label.Draw();
        timer.Draw();
        Theme.Own(Ui.StripDefault);
        window.Draw();
        window.DrawMirages();
        window.TakeImport();
        Theme.Apply();
        panel.Draw();
        Escape.Draw();
        if (clock == null) return;
        shown = true;
        Log.Information($"Préparé en {warmup.Took} ms, première image en {clock.ElapsedMilliseconds} ms");
    }
}
