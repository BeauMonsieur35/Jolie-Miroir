namespace JolieMiroir;

// Plusieurs maquillages à la fois. Le jeu n'en accepte qu'un : ils sont réunis en une seule image,
// que Penumbra met à la place d'un des maquillages vides du jeu. Rien n'est modifié dans les fichiers du jeu.
public sealed class Mixes
{
    public const byte First = 30, Last = 50; // numéros dont l'image est vide dans le jeu
    private const string Tag = "Jolie-Miroir maquillage";

    private readonly Config config;
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<object?> started = Plugin.PluginInterface.GetIpcSubscriber<object?>("Penumbra.Initialized");
    private DateTime lookedAt;
    private byte next = First;

    public Mixes(Config config)
    {
        this.config = config;
        started.Subscribe(Again);
    }

    // Penumbra vient de (re)démarrer : il a oublié nos images.
    private void Again() => (Ready, lookedAt) = (false, default);

    // Penumbra est là et connaît nos images.
    public bool Ready { get; private set; }

    public bool Known(byte value) => config.Mixes.ContainsKey(value);

    // Maquillages réunis sous ce numéro.
    public byte[] Parts(byte value) => value == 0 ? [] : config.Mixes.GetValueOrDefault(value) ?? [value];

    // À appeler à chaque image, sur le fil du jeu : Penumbra peut arriver après nous, ou être relancé.
    public void Tick()
    {
        if (DateTime.UtcNow < lookedAt) return;
        lookedAt = DateTime.UtcNow.AddSeconds(1);
        var there = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "Penumbra" && p.IsLoaded);
        if (!there) Ready = false;
        else if (!Ready && !(Ready = Tell())) lookedAt = DateTime.UtcNow.AddSeconds(30);
    }

    public void Dispose()
    {
        started.Unsubscribe(Again);
        if (!Ready) return;
        Ready = false;
        try { Plugin.PluginInterface.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5").InvokeFunc(Tag, 0); }
        catch (Exception e) { Plugin.Log.Information($"Penumbra n'a pas repris les maquillages : {e.GetType().Name}"); }
    }

    // Numéro à donner au jeu pour ces maquillages. used : numéros à ne pas reprendre. null : impossible.
    public byte? Value(IEnumerable<byte> parts, IEnumerable<byte> used)
    {
        var wanted = parts.Where(p => p != 0).Distinct().Order().ToArray();
        if (wanted.Length == 0) return 0;
        if (wanted.Length == 1) return wanted[0];
        if (!Ready) return null;
        foreach (var (value, list) in config.Mixes) if (list.AsSpan().SequenceEqual(wanted)) return value;

        // À tour de rôle : le jeu ne recharge l'image que si le numéro change.
        var taken = used.ToHashSet();
        for (var i = First; i <= Last; i++)
        {
            var value = next;
            next = next >= Last ? First : (byte)(next + 1);
            if (taken.Contains(value)) continue;
            config.Mixes.TryGetValue(value, out var before);
            config.Mixes[value] = wanted;
            if (Tell()) return value;
            if (before == null) config.Mixes.Remove(value);
            else config.Mixes[value] = before;
            return null;
        }

        return null;
    }

    // Prépare les images manquantes et donne la liste à Penumbra ; elle remplace la précédente.
    private bool Tell()
    {
        try
        {
            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "maquillages");
            Directory.CreateDirectory(folder);
            var paths = new Dictionary<string, string>();
            foreach (var (value, parts) in config.Mixes)
            {
                var path = Path.Combine(folder, string.Join("-", parts) + ".tex");
                if (!File.Exists(path))
                {
                    var made = PaintImage.Blend(parts.Select(Game), Game(16));
                    File.WriteAllBytes(path + ".tmp", made);
                    File.Move(path + ".tmp", path, true);
                }

                paths[ChoiceBook.PaintFile(value)] = path;
            }

            var answer = Plugin.PluginInterface.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5").InvokeFunc(Tag, paths, string.Empty, 0);
            if (answer is 0 or 1) return true; // fait, ou rien à changer
            Plugin.Log.Warning($"Penumbra refuse les maquillages : {answer}");
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Maquillages non réunis"); }
        return false;
    }

    private static byte[] Game(byte value) => Plugin.DataManager.GetFile(ChoiceBook.PaintFile(value))?.Data ?? throw new FileNotFoundException($"Maquillage {value} absent du jeu");
}
