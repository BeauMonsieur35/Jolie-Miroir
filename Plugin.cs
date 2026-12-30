using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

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
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Disguise disguise = new();
    private bool open;
    private int tribe = 1, sex;

    public Plugin()
    {
        Commands.AddHandler(Command, new CommandInfo((_, _) => open = !open) { HelpMessage = "Ouvre la fenêtre de Jolie-Miroir." });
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
        disguise.Dispose();
    }

    private void Open() => open = true;

    private void Draw()
    {
        if (!open) return;
        if (ImGui.Begin("Jolie-Miroir##miroir", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            // La fleur, puis le nom à côté, centré en hauteur.
            if (Textures.GetFromManifestResource(typeof(Plugin).Assembly, "JolieMiroir.fleur.png").GetWrapOrDefault() is { } flower)
            {
                var side = ImGui.GetFontSize() * 3;
                ImGui.Image(flower.Handle, new System.Numerics.Vector2(side * flower.Width / flower.Height, side));
                ImGui.SameLine();
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (side - ImGui.GetTextLineHeight()) / 2);
                ImGui.TextUnformatted("Jolie-Miroir");
                ImGui.Separator();
            }

            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 18);
            if (ImGui.BeginCombo("Race", Name(tribe)))
            {
                for (var i = 1; i <= 16; i++)
                    if (ImGui.Selectable($"{Name(i)}##{i}", i == tribe)) tribe = i;
                ImGui.EndCombo();
            }

            ImGui.RadioButton("Homme", ref sex, 0);
            ImGui.SameLine();
            ImGui.RadioButton("Femme", ref sex, 1);
            ImGui.Separator();

            var blocked = disguise.Blocked();
            ImGui.BeginDisabled(blocked != null);
            var look = new Look((byte)tribe, (byte)sex);
            if (ImGui.Button("Changer")) Framework.RunOnFrameworkThread(() => disguise.Set(look));
            ImGui.SameLine();
            if (ImGui.Button("Revenir à mon vrai personnage")) Framework.RunOnFrameworkThread(() => disguise.Set(null));
            ImGui.EndDisabled();
            ImGui.TextDisabled(blocked ?? disguise.Status);
            if (PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Glamourer" && p.IsLoaded))
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.7f, 0.2f, 1), "Glamourer est activé : désactive-le pour ce test, il change aussi l'apparence.");
            ImGui.TextDisabled("Visible par toi seule. Version de test.");
        }

        ImGui.End();
    }

    private string Name(int id)
    {
        var race = DataManager.GetExcelSheet<Race>().GetRowOrDefault((uint)((id + 1) / 2));
        var clan = DataManager.GetExcelSheet<Tribe>().GetRowOrDefault((uint)id);
        return $"{(sex == 0 ? race?.Masculine : race?.Feminine)?.ExtractText()} ({(sex == 0 ? clan?.Masculine : clan?.Feminine)?.ExtractText()})";
    }
}
