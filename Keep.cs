using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Retient ce que montre chaque personnage, et le remet à la reconnexion, sans effet ni bruit.
public sealed unsafe class Keep
{
    private readonly Config config;
    private readonly Disguise disguise;
    private readonly Window window;
    private readonly Auto auto;
    private readonly Func<ItemBook?> items;
    private ulong current; // personnage connecté ; 0 : aucun
    private bool waiting; // son skin reste à remettre

    public Keep(Config config, Disguise disguise, Window window, Auto auto, Func<ItemBook?> items)
    {
        (this.config, this.disguise, this.window, this.auto, this.items) = (config, disguise, window, auto, items);
        disguise.Chosen = Remember;
    }

    public void Tick(IFramework framework)
    {
        var player = Control.GetLocalPlayer();
        if (player == null || player->ContentId == 0)
        {
            // Entre deux zones aussi, le personnage disparaît : on n'oublie qu'une fois déconnecté.
            if (current == 0 || Plugin.ClientState.IsLoggedIn) return;
            Leave();
            return;
        }

        if (player->ContentId != current)
        {
            if (current != 0) Leave(); // un autre personnage : il ne prend pas le skin du précédent
            current = player->ContentId;
            // Dès maintenant : si le jeu ne l'a pas encore dessiné, il apparaît tout de suite avec son skin.
            var early = Wanted();
            if (early != null && player->DrawObject == null) disguise.Recall(early, From());
            auto.Hold = waiting = early != null || config.Worn.ContainsKey(current);
        }

        if (!waiting || !Plugin.ClientState.IsLoggedIn || items() == null) return;
        var skin = Wanted();
        if (disguise.Blocked(skin?.Look) != null) return; // dès que possible
        auto.Resume(Worn());
        auto.Hold = waiting = false;
        disguise.Set(skin, quiet: true, from: From());
        window.FollowAuto(null, skin);
        Plugin.Log.Information("Skin remis à la connexion");
    }

    private void Leave()
    {
        current = 0;
        auto.Hold = waiting = false;
        disguise.Forget();
    }

    private Skin? Worn() => config.Worn.GetValueOrDefault(current) is { } saved && Look.Check(saved.Look) ? new Skin(new Look(saved.Look), saved.Outfit.Copy(), saved.Voice) : null;

    // Le skin d'un lieu, de la nuit ou du job passe avant, comme en jeu.
    private Skin? Wanted()
    {
        var skin = auto.Current(Worn(), out var chosen) ? chosen : Worn();
        return disguise.Held(skin, null, From()); // ce qui est verrouillé reste
    }

    private Origin From() => auto.Current(Worn(), out _) ? Origin.Skin : config.WornFrom.GetValueOrDefault(current);

    // Un skin mis à la main ; null : retour au vrai personnage.
    private void Remember(Skin? skin, Origin from)
    {
        if (current == 0) return;
        auto.Hold = waiting = false;
        if (skin == null) { if (!config.Worn.Remove(current)) return; }
        else config.Worn[current] = new SavedSkin { Look = skin.Look.Bytes, Outfit = skin.Outfit.Copy(), Voice = skin.Voice };
        if (skin == null || from == Origin.Skin) config.WornFrom.Remove(current);
        else config.WornFrom[current] = from;
        Plugin.PluginInterface.SavePluginConfig(config);
    }
}
