using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

public enum Moment { None, Duty, Night, Town }

// Met tout seul le skin choisi pour un lieu, la nuit ou un job. Un skin mis à la main reste jusqu'au prochain changement.
public sealed unsafe class Auto(Config config, Disguise disguise, Window window)
{
    public const string Mine = "moi"; // au lieu du numéro d'un skin : le vrai personnage

    private (uint Job, Moment Moment, string Choice)? last;
    private (Skin? Skin, DateTime From)? pending;
    private Skin? before; // porté juste avant le skin d'un lieu ou de la nuit, à remettre en partant
    private Skin? put; // dernier skin mis d'ici
    private (uint Territory, Moment Moment) place;
    private Dictionary<uint, uint>? jobs; // classe de base → son job

    public bool Hold { get; set; } // le skin de la dernière connexion n'est pas encore remis

    // Skin prévu pour le lieu, la nuit ou le job du moment ; faux : rien de choisi.
    public bool Current(out Skin? skin)
    {
        skin = null;
        var player = Control.GetLocalPlayer();
        if (!config.AutoSkins || player == null || player->ClassJob == 0) return false;
        var moment = Now();
        var choice = moment != Moment.None ? config.MomentSkins[moment] : SetChoice(player->ClassJob);
        if (choice.Length == 0) return false;
        skin = Made(choice);
        return true;
    }

    // À la connexion : reprend comme si on n'était pas parti. worn : ce qui était mis à la main, à retrouver en quittant le lieu.
    public void Resume(Skin? worn)
    {
        (last, pending) = (null, null);
        var player = Control.GetLocalPlayer();
        if (!Current(out var skin) || player == null) return;
        var moment = Now();
        last = (player->ClassJob, moment, moment != Moment.None ? config.MomentSkins[moment] : SetChoice(player->ClassJob));
        (before, put) = (worn, skin);
    }

    public void Tick(IFramework framework)
    {
        if (Hold) return;
        // La roulette passe avant : dans une instance, le reste attend la sortie.
        if (Roulette()) { (last, pending) = (null, null); return; }
        if (!config.AutoSkins || !Plugin.ClientState.IsLoggedIn) { (last, pending) = (null, null); return; }
        var c = Plugin.Condition;
        var player = Control.GetLocalPlayer();
        if (player == null || player->ClassJob == 0 || c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return;

        var moment = Now();
        var job = (uint)player->ClassJob;
        var choice = moment != Moment.None ? config.MomentSkins[moment] : SetChoice(job);
        var now = (job, moment, choice);
        if (now != last)
        {
            var old = last?.Moment ?? Moment.None;
            last = now;
            pending = null;
            if (old == Moment.None && moment != Moment.None) before = disguise.Loan is { } loan ? loan.Back : disguise.Wanted; // une copie passagère ne revient pas
            // Le changement de job arrive un peu avant ses vêtements et son arme.
            var when = DateTime.UtcNow.AddMilliseconds(500);
            if (choice.Length > 0) pending = (Made(choice), when);
            // On quitte un lieu et rien n'est choisi pour le job : ce qui était porté avant, sauf si on a changé de skin à la main.
            else if (old != Moment.None && moment == Moment.None && Same(disguise.Wanted, put, false)) pending = (before, when);
        }

        if (pending is not { } next || DateTime.UtcNow < next.From) return;
        if (Same(disguise.Wanted, next.Skin)) { put = disguise.Wanted; pending = null; return; }
        if (c[ConditionFlag.InCombat] || disguise.Blocked(next.Skin?.Look) != null) return; // dès que possible
        pending = null;
        var worn = disguise.Wanted;
        disguise.Set(next.Skin, auto: true);
        put = disguise.Wanted;
        window.FollowAuto(worn, next.Skin);
    }

    private uint? duty; // instance en cours ; 0 : dehors ; null : pas encore regardé
    private DateTime? spin; // entrée en instance : prochain essai

    // Un look au hasard à chaque entrée dans une instance. Rend vrai tant qu'on y est.
    private bool Roulette()
    {
        if (!Plugin.ClientState.IsLoggedIn) { (duty, spin) = (null, null); return false; }
        var territory = (uint)Plugin.ClientState.TerritoryType;
        if (territory == 0) return false;
        if (territory != place.Territory) place = (territory, Where(territory));
        var here = place.Moment == Moment.Duty ? Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRow(territory).ContentFinderCondition.RowId : 0;
        if (here != duty)
        {
            // Au premier regard (connexion, plugin tout juste chargé), on y était déjà.
            spin = duty != null && here != 0 ? DateTime.UtcNow : null;
            duty = here;
        }

        if (!config.SurpriseRoulette || config.SurpriseMix == Blend.None) { spin = null; return false; }
        if (here == 0) return false;
        if (spin is not { } from) return true;
        var c = Plugin.Condition;
        // Une seconde après le chargement, puis un essai par seconde jusqu'à ce que ce soit possible.
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.InCombat] || disguise.Blocked(disguise.Wanted?.Look) != null) spin = DateTime.UtcNow.AddSeconds(1);
        else if (DateTime.UtcNow >= from) spin = window.SurpriseNow() == null ? null : DateTime.UtcNow.AddSeconds(1);
        return true;
    }

    // Le premier choisi l'emporte : donjon, nuit, ville. None : c'est le job qui décide.
    private Moment Now()
    {
        var territory = (uint)Plugin.ClientState.TerritoryType;
        if (territory != place.Territory) place = (territory, Where(territory));
        if (place.Moment == Moment.Duty && Chosen(Moment.Duty)) return Moment.Duty;
        if (IsNight(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) && Chosen(Moment.Night)) return Moment.Night;
        return place.Moment == Moment.Town && Chosen(Moment.Town) ? Moment.Town : Moment.None;

        bool Chosen(Moment moment) => Known(config.MomentSkins.GetValueOrDefault(moment)).Length > 0;
    }

    // Une heure d'Éorzéa dure 175 secondes. La nuit va de 18 h à 6 h.
    public static bool IsNight(long seconds) => seconds / 175 % 24 is < 6 or >= 18;

    private static Moment Where(uint territory)
    {
        if (Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory) is not { } row) return Moment.None;
        if (row.ContentFinderCondition.RowId != 0) return Moment.Duty;
        return row.TerritoryIntendedUse.RowId is 0 or 2 or 13 or 14 ? Moment.Town : Moment.None; // villes, auberges, quartiers et maisons
    }

    // Le skin de l'ensemble d'équipement mis ; sinon celui du job.
    private string SetChoice(uint job) => Known(Gearsets.Choices(config).GetValueOrDefault(Gearsets.Current(job))) is { Length: > 0 } own ? own : JobChoice(job);

    private string JobChoice(uint job)
    {
        jobs ??= Plugin.DataManager.GetExcelSheet<ClassJob>().Where(j => j.JobIndex > 0 && j.ClassJobParent.RowId != j.RowId)
            .GroupBy(j => j.ClassJobParent.RowId).ToDictionary(g => g.Key, g => g.Min(j => j.RowId));
        return Known(config.JobSkins.GetValueOrDefault(jobs.GetValueOrDefault(job, job)));
    }

    // Un skin supprimé ne compte plus.
    private string Known(string? choice) => choice is { Length: > 0 } && (choice == Mine || config.SkinOf(choice) != null) ? choice : string.Empty;

    private Skin? Made(string choice) => config.SkinOf(choice) is { } saved ? new Skin(new Look(saved.Look), saved.Outfit.Copy(), saved.Voice) : null;

    private static bool Same(Skin? a, Skin? b, bool weapons = true) => a == null || b == null ? a == b : a.Voice == b.Voice && a.Look.Equals(b.Look) && a.Outfit.Same(b.Outfit, weapons);
}
