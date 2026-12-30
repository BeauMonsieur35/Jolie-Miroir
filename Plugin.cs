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
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Config config;
    private readonly Disguise disguise = new();
    private readonly Preview preview = new();
    private readonly Window window;

    public Plugin()
    {
        if (PluginInterface.GetPluginConfig() is Config saved) config = saved;
        else
        {
            config = new Config();
            MapButton.Place(config);
            PluginInterface.SavePluginConfig(config);
        }

        window = new Window(config, disguise, preview);
        Commands.AddHandler(Command, new CommandInfo((_, _) => window.IsOpen = !window.IsOpen) { HelpMessage = "Ouvre la fenêtre de Jolie-Miroir." });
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
        Framework.RunOnFrameworkThread(preview.Dispose).Wait(2000);
        disguise.Dispose();
        window.Dispose();
    }

    // La fleur sur fond transparent, une fois chargée.
    internal static ImTextureID? Flower(string name) => Textures.GetFromManifestResource(typeof(Plugin).Assembly, $"JolieMiroir.images.{name}.png").GetWrapOrDefault()?.Handle;

    private void Open() => window.IsOpen = true;

    private void Draw()
    {
        if (MapButton.Draw(config)) window.IsOpen = !window.IsOpen;
        window.Draw();
    }
}
