using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace JolieMiroir;

// Ensembles d'équipement du personnage connecté.
internal static unsafe class Gearsets
{
    // Le job fait partie du repère : un numéro réutilisé pour un autre job ne garde pas son skin.
    private static string Key(int number, uint job) => $"{number}-{job}";

    // Choix de skin du personnage connecté. create : à garder dans les réglages s'il n'en avait pas.
    public static Dictionary<string, string> Choices(Config config, bool create = false)
    {
        var id = PlayerState.Instance()->ContentId;
        if (config.SetSkins.TryGetValue(id, out var own)) return own;
        own = new();
        if (create && id != 0) config.SetSkins[id] = own;
        return own;
    }

    // L'ensemble mis en dernier, s'il est bien celui du job en cours ; vide sinon.
    public static string Current(uint job)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null || module->CurrentGearsetIndex is not (>= 0 and < 100) || !module->IsValidGearset(module->CurrentGearsetIndex)) return string.Empty;
        var set = module->GetGearset(module->CurrentGearsetIndex);
        return set != null && set->ClassJob == job ? Key(module->CurrentGearsetIndex, job) : string.Empty;
    }

    public static List<(string Key, int Number, uint Job, string Name)> All()
    {
        var all = new List<(string, int, uint, string)>();
        var module = RaptureGearsetModule.Instance();
        if (module == null) return all;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var set = module->GetGearset(i);
            if (set != null && set->ClassJob != 0) all.Add((Key(i, set->ClassJob), i + 1, set->ClassJob, set->NameString));
        }

        return all;
    }
}
