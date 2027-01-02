using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using ItemSource = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMiragePrismMiragePlateData.ItemSource;
using PlateItem = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMiragePrismMiragePlateData.MiragePlateItem;

namespace JolieMiroir;

// Un mirage rangé dans la coiffeuse ou dans le bahut. Id : sa place dans la coiffeuse, ou son numéro dans le bahut. Set : il fait partie d'un mirage d'ensemble.
internal sealed record Mirage(Gear Gear, ItemSource Source, uint Id, uint Item, byte Dye1, byte Dye2, bool Set);

// Ce qui est posé à un emplacement de la planche.
internal readonly record struct PlatePiece(uint Item, byte Dye1, byte Dye2);

// La coiffeuse mirage du jeu et ses planches. Ses fenêtres restent ouvertes, mais cachées : c'est toujours le jeu qui range, enregistre et demande confirmation.
internal sealed unsafe class Mirages : IDisposable
{
    public const int Plates = 20, Slots = 12, Room = 800;
    private const string Box = "MiragePrismPrismBox", Plate = "MiragePrismMiragePlate", Crystallize = "MiragePrismPrismBoxCrystallize";
    private const uint EditButton = 86, FirstPlate = 6; // numéros des éléments dans les fenêtres du jeu
    private const uint SaveWord = 11941; // « Sauvegarder », dans les textes du jeu
    private const uint Quality = 500_000; // le jeu garde le reste de cette division : le numéro de l'objet, sans sa qualité

    private readonly Config config;
    private readonly Func<ItemBook?> items;
    private readonly HashSet<string> hidden = new();
    private bool seen, plateSeen, closing, boxClosed, asked;
    private int asks;
    private DateTime askedAt, readAt, closedAt;
    private DateTime? savedAt;
    private int stamp;
    private (Mirage What, int Slot, int Tries)? putting;
    private (int Plate, bool Undo, int Tries)? filling; // planche en train d'être recopiée sur celle qui est ouverte

    public bool Open { get; private set; } // la coiffeuse du jeu est ouverte
    public bool Game { get; private set; } // ses fenêtres à elle sont montrées
    public bool Ready { get; private set; } // une planche est ouverte, prête à être modifiée
    public bool Dialog { get; private set; } // le jeu pose une question : nos fenêtres passeraient devant
    public bool Changed { get; private set; }
    public int Current { get; private set; }
    public int Used { get; private set; }
    public string? Trouble { get; private set; }
    public bool Saving => savedAt != null;
    public PlatePiece[] Pieces { get; } = new PlatePiece[Slots];
    public List<Mirage> All { get; private set; } = new();
    public System.Numerics.Vector2 BoxAt { get; private set; }

    public Mirages(Config config, Func<ItemBook?> items)
    {
        (this.config, this.items) = (config, items);
        Plugin.Framework.Update += Tick;
    }

    // À appeler sur le fil du jeu.
    public void Dispose()
    {
        Plugin.Framework.Update -= Tick;
        ShowGame();
    }

    private static AgentMiragePrismMiragePlate* Agent => AgentMiragePrismMiragePlate.Instance();
    private static AgentMiragePrismMiragePlateData* Data => Agent == null ? null : Agent->Data;

    private void Tick(IFramework framework)
    {
        try { Follow(); }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Coiffeuse mirage : retour aux fenêtres du jeu");
            (Open, Ready, Game) = (false, false, true);
            try { ShowGame(); } catch { /* déjà signalé */ }
        }
    }

    private void Follow()
    {
        var box = MapButton.Find(Box);
        if (!config.Mirages || box == null)
        {
            if (!seen) return;
            ShowGame();
            (seen, plateSeen, closing, Open, Ready, Game, Dialog, Changed, Trouble, asks, stamp, putting, filling, savedAt) = (false, false, false, false, false, false, false, false, null, 0, 0, null, null, null);
            All = new();
            return;
        }

        var now = DateTime.UtcNow;
        if (!box->IsReady) return;
        if (!seen) (seen, askedAt) = (true, now);
        Open = true;
        BoxAt = new(box->X, box->Y);
        var plate = MapButton.Find(Plate);
        var data = Data;
        Ready = plate != null && plate->IsReady && data != null;
        Dialog = Asked();

        if (closing)
        {
            Hide();
            // Le jeu ne s'est pas fermé : mieux vaut rendre ses fenêtres que de les laisser ouvertes et invisibles.
            if ((now - closedAt).TotalSeconds > 3) { closing = false; ToGame(); }
            else if (plate == null && !boxClosed) { boxClosed = true; box->Close(true); }
            return;
        }

        if (Game) { ShowGame(); plateSeen = false; return; }
        Hide();
        if (Ready) (plateSeen, asks) = (true, 0);
        // Échap ferme les planches du jeu, cachées : la coiffeuse se ferme avec.
        else if (plate == null && plateSeen) { Close(); return; }
        else if (plate == null && (now - askedAt).TotalSeconds > (asks == 0 ? 0.3 : 1.5) && Loaded)
        {
            askedAt = now;
            if (asks++ < 4) Press(box, EditButton);
            else Fail("Le jeu n'a pas ouvert les planches.");
        }

        if ((now - readAt).TotalSeconds > 0.4) { readAt = now; Read(); }
        if (!Ready) return;
        Changed = data->HasChanges;
        Current = (int)Math.Min(data->SelectedMiragePlateIndex, Plates - 1);
        if (putting is { } wait) Retry(wait);
        if (filling is { } fill) Fill(fill);
        for (var i = 0; i < Slots; i++) Pieces[i] = Of(ref data->CurrentItems[i]);
        if (savedAt is not { } since) return;
        if (!Changed) savedAt = null;
        else if (Dialog) (savedAt, asked) = (now, true); // on attend la réponse
        else if ((now - since).TotalSeconds > 2.5)
        {
            savedAt = null; // « Non » à la question du jeu
            if (!asked) Fail("Le jeu n'a pas répondu : enregistre depuis sa fenêtre.");
        }
    }

    private static bool Loaded => MirageManager.Instance() is var all && all != null && all->PrismBoxLoaded;

    private static PlatePiece Of(ref PlateItem item) => new(item.ItemId % Quality, item.PendingStainIds[0] != 0 ? item.PendingStainIds[0] : item.StainIds[0], item.PendingStainIds[1] != 0 ? item.PendingStainIds[1] : item.StainIds[1]);

    private static bool Asked()
    {
        if (MapButton.Find("SelectYesno") is var ask && ask != null && ask->IsVisible) return true;
        if (Agent == null || Agent->DialogAddonId == 0) return false;
        var own = RaptureAtkUnitManager.Instance()->GetAddonById(Agent->DialogAddonId);
        return own != null && own->IsVisible;
    }

    private void Fail(string why)
    {
        Plugin.Log.Warning("Coiffeuse mirage : " + why);
        ToGame();
        Trouble = why;
    }

    // --- Fenêtres du jeu : cachées par leur premier élément, elles continuent de fonctionner.
    private void Hide()
    {
        foreach (var name in new[] { Box, Plate, Crystallize })
        {
            var unit = MapButton.Find(name);
            if (unit == null || unit->RootNode == null) { hidden.Remove(name); continue; }
            if (unit->RootNode->IsVisible()) unit->RootNode->ToggleVisibility(false);
            hidden.Add(name);
        }
    }

    private void ShowGame()
    {
        foreach (var name in hidden)
            if (MapButton.Find(name) is var unit && unit != null && unit->RootNode != null) unit->RootNode->ToggleVisibility(true);
        hidden.Clear();
    }

    // Appuie sur un bouton d'une fenêtre du jeu, comme la souris.
    private static bool Press(AtkUnitBase* unit, uint id)
    {
        var node = unit->GetNodeById(id);
        if (node == null) return false;
        for (var e = node->AtkEventManager.Event; e != null; e = e->NextEvent)
        {
            if (e->State.EventType != AtkEventType.ButtonClick || e->Listener == null) continue;
            var data = default(AtkEventData);
            e->Listener->ReceiveEvent(AtkEventType.ButtonClick, (int)e->Param, e, &data);
            return true;
        }

        Plugin.Log.Warning($"Coiffeuse mirage : bouton {id} introuvable");
        return false;
    }

    private static uint ButtonNamed(AtkUnitBase* unit, string text)
    {
        for (var i = 0; i < unit->UldManager.NodeListCount; i++)
        {
            var node = unit->UldManager.NodeList[i];
            if (node == null || (ushort)node->Type < 1000 || !node->IsVisible()) continue;
            var part = ((AtkComponentNode*)node)->Component;
            if (part == null || part->GetComponentType() != ComponentType.Button) continue;
            var label = ((AtkComponentButton*)part)->ButtonTextNode;
            if (label != null && label->NodeText.ToString() == text) return node->NodeId;
        }

        return 0;
    }

    // --- Contenu de la coiffeuse et du bahut, relu quand il change.
    private Dictionary<uint, uint[]>? sets;

    private void Read()
    {
        var store = MirageManager.Instance();
        if (store == null || !store->PrismBoxLoaded || items() is not { } book) return;
        var cabinet = &UIState.Instance()->Cabinet;
        var hash = new HashCode();
        hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(store->PrismBoxItemIds));
        hash.AddBytes(store->PrismBoxStain0Ids);
        hash.AddBytes(store->PrismBoxStain1Ids);
        hash.Add(cabinet->IsCabinetLoaded());
        var print = hash.ToHashCode() | 1;
        if (print == stamp) return;
        stamp = print;
        sets ??= Plugin.DataManager.GetExcelSheet<MirageStoreSetItem>().ToDictionary(s => s.RowId, s => new[]
        {
            s.MainHand.RowId, s.OffHand.RowId, s.Head.RowId, s.Body.RowId, s.Hands.RowId, s.Legs.RowId, s.Feet.RowId, s.Earrings.RowId, s.Necklace.RowId, s.Bracelets.RowId, s.Ring.RowId,
        });
        var all = new List<Mirage>();
        var used = 0;
        for (var i = 0; i < store->PrismBoxItemIds.Length; i++)
        {
            var raw = store->PrismBoxItemIds[i];
            if (raw == 0) continue;
            used++;
            var (one, two) = (store->PrismBoxStain0Ids[i], store->PrismBoxStain1Ids[i]);
            if (sets.TryGetValue(raw % Quality, out var pieces))
            {
                for (var p = 0; p < pieces.Length; p++)
                    if (pieces[p] != 0 && book.ById.TryGetValue(pieces[p], out var piece) && store->IsSetSlotUnlocked((uint)i, p)) all.Add(new(piece, ItemSource.PrismBox, (uint)i, pieces[p], one, two, true));
            }
            else if (book.ById.TryGetValue(raw % Quality, out var gear)) all.Add(new(gear, ItemSource.PrismBox, (uint)i, raw, one, two, false));
        }

        if (cabinet->IsCabinetLoaded())
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Cabinet>())
                if (row.Item.RowId != 0 && book.ById.TryGetValue(row.Item.RowId, out var gear) && cabinet->IsItemInCabinet(row.RowId)) all.Add(new(gear, ItemSource.Cabinet, row.RowId, row.Item.RowId, 0, 0, false));

        Used = used;
        // Emplacement par emplacement, le plus haut niveau d'objet d'abord.
        All = all.OrderBy(m => m.Gear.Slot).ThenByDescending(m => m.Gear.Level).ThenBy(m => m.Gear.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Plugin.Log.Information($"Coiffeuse mirage : {used} places prises, {all.Count} pièces");
    }

    // --- Actions, toutes sur le fil du jeu.
    // Emplacements d'une planche : arme, main gauche, tête, torse, mains, jambes, pieds, oreilles, cou, poignets, anneau droit, anneau gauche.
    public static bool Fits(Gear gear, int slot) => gear.Slot switch { < 0 => slot == (ItemBook.IsOffHand(gear) ? 1 : 0), 8 => slot is 10 or 11, _ => slot == gear.Slot + 2 };

    // Où va une pièce. Un anneau va à l'emplacement choisi, sinon au premier qui est libre.
    public int SlotOf(Gear gear, int chosen) => gear.Slot < 0 ? ItemBook.IsOffHand(gear) ? 1 : 0 : gear.Slot != 8 ? gear.Slot + 2 : chosen is 10 or 11 ? chosen : Pieces[10].Item == 0 || Pieces[11].Item != 0 ? 10 : 11;

    public bool Wears(Gear gear)
    {
        for (var i = 0; i < Slots; i++) if (Pieces[i].Item == gear.Id) return Ready;
        return false;
    }

    public void Put(Mirage what, int slot) => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        if (!Ready || slot is < 0 or >= Slots) return;
        // Le jeu refuse, avec un message à chaque essai : inutile de lui demander.
        if (items() is { } book && !Wearable(book, what.Gear)) { Trouble = "Ta race ou ton genre ne peut pas porter cette pièce."; return; }
        Trouble = null;
        Place(slot, what.Source, what.Id, what.Item, what.Dye1, what.Dye2);
        (putting, filling) = ((what, slot, 0), null);
    });

    private static void Place(int slot, ItemSource source, uint id, uint item, byte one, byte two)
    {
        var data = Data;
        if (data == null) return;
        // Le jeu pose la pièce à l'emplacement choisi dans sa fenêtre ; son choix est rendu aussitôt.
        var before = data->SelectedItemIndex;
        data->SelectedItemIndex = (uint)slot;
        Agent->SetSelectedItemData(source, id, item, one, two);
        data->SelectedItemIndex = before;
        data->HasChanges = true;
    }

    // Le jeu charge parfois les données d'un objet un peu tard, et ne pose alors rien.
    private void Retry((Mirage What, int Slot, int Tries) wait)
    {
        if (Data->CurrentItems[wait.Slot].ItemId % Quality == wait.What.Item % Quality) { putting = null; return; }
        if (wait.Tries >= 10) { (putting, Trouble) = (null, $"Le jeu n'a pas accepté « {wait.What.Gear.Name} »."); return; }
        Place(wait.Slot, wait.What.Source, wait.What.Id, wait.What.Item, wait.What.Dye1, wait.What.Dye2);
        putting = wait with { Tries = wait.Tries + 1 };
    }

    public void Remove(int slot) => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        if (!Ready || Data->CurrentItems[slot].ItemId == 0) return;
        (putting, filling) = (null, null);
        Agent->ClearItemData((uint)slot);
        Data->HasChanges = true;
    });

    public void Save() => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        var plate = MapButton.Find(Plate);
        if (!Ready || plate == null) return;
        Trouble = null;
        var button = ButtonNamed(plate, Plugin.DataManager.GetExcelSheet<Addon>().GetRowOrDefault(SaveWord)?.Text.ExtractText() ?? "Sauvegarder");
        if (button != 0 && Press(plate, button)) (savedAt, asked) = (DateTime.UtcNow, false);
        else Fail("« Sauvegarder » est introuvable : enregistre depuis la fenêtre du jeu.");
    });

    // Remet la planche comme elle est enregistrée.
    public void Undo() => Start(Current, true);

    // Copie une autre planche sur celle qui est ouverte.
    public void CopyFrom(int plate) => Start(plate, false);

    private void Start(int plate, bool undo) => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        if (Ready) (putting, filling, Trouble) = (null, (plate, undo, 0), null);
    });

    // Redemandé jusqu'à ce que tout soit posé : le jeu charge parfois un objet un peu tard.
    private void Fill((int Plate, bool Undo, int Tries) fill)
    {
        var same = true;
        for (var i = 0; i < Slots; i++) same &= Of(ref Data->CurrentItems[i]) == Of(ref Data->GlamourPlates[fill.Plate].Items[i]);
        if (same || fill.Tries >= 10)
        {
            filling = null;
            if (!same) Trouble = "Une pièce n'a pas pu être remise.";
            else if (fill.Undo) Data->HasChanges = Changed = false;
            return;
        }

        Take(fill.Plate);
        filling = fill with { Tries = fill.Tries + 1 };
    }

    private void Take(int plate)
    {
        for (var i = 0; i < Slots; i++)
        {
            ref var from = ref Data->GlamourPlates[plate].Items[i];
            ref var to = ref Data->CurrentItems[i];
            if (Of(ref from) == Of(ref to)) continue;
            if (from.ItemId == 0) { Agent->ClearItemData((uint)i); Data->HasChanges = true; continue; }
            var (id, one, two) = (from.ItemId % Quality, from.StainIds[0], from.StainIds[1]);
            if (items() is { } book && book.ById.TryGetValue(id, out var gear) && !Wearable(book, gear)) continue;
            var same = All.Where(m => m.Item % Quality == id).OrderByDescending(m => m.Dye1 == one && m.Dye2 == two).FirstOrDefault();
            if (from.Source != ItemSource.None) Place(i, from.Source, from.SourceId, from.ItemId, one, two);
            else if (same != null) Place(i, same.Source, same.Id, same.Item, one, two);
        }
    }

    // Change de planche ; ce qui n'est pas enregistré est abandonné.
    public void Go(int plate) => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        var unit = MapButton.Find(Plate);
        if (!Ready || unit == null || plate == Current) return;
        Trouble = null;
        (putting, filling) = (null, null);
        Data->HasChanges = false; // déjà confirmé chez nous
        Press(unit, FirstPlate + (uint)plate);
    });

    // Remet l'ensemble d'équipement en cours avec cette planche.
    public void Wear() => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        var sets = RaptureGearsetModule.Instance();
        if (sets == null || sets->CurrentGearsetIndex < 0 || !sets->IsValidGearset(sets->CurrentGearsetIndex)) { Trouble = "Aucun ensemble d'équipement en place."; return; }
        Trouble = sets->EquipGearset(sets->CurrentGearsetIndex, (byte)(Current + 1)) == 0 ? null : "Le jeu n'a pas pu appliquer la planche ici.";
    });

    public void Close() => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        if (!Open || closing) return;
        (closing, boxClosed, closedAt) = (true, false, DateTime.UtcNow);
        if (Data != null) Data->HasChanges = false; // déjà confirmé chez nous
        if (MapButton.Find(Plate) != null) Agent->Hide();
    });

    // Montre les fenêtres du jeu. alone : sans les planches, pour transformer une pièce.
    public void ToGame(bool alone = false) => Plugin.Framework.RunOnFrameworkThread(() =>
    {
        (Game, Ready, plateSeen, putting, filling, savedAt, Trouble) = (true, false, false, null, null, null, null);
        ShowGame();
        if (!alone || MapButton.Find(Plate) == null) return;
        if (Data != null) Data->HasChanges = false;
        Agent->Hide();
    });

    public void Back() => Plugin.Framework.RunOnFrameworkThread(() => (Game, Trouble, asks, askedAt) = (false, null, 0, DateTime.UtcNow));

    // --- Aperçu : celui du jeu, déjà habillé avec la planche.
    private static CharaView* View => Agent != null && Agent->CharaViewInitialized ? &Agent->CharaView.CharaView : null;

    public (Dalamud.Bindings.ImGui.ImTextureID Image, System.Numerics.Vector2 Size, System.Numerics.Vector2 Uv)? Picture()
    {
        // Le numéro de l'image va de 0 à 7. ClientObjectId, juste à côté, en vaut 240 de plus : le lire à la place fait planter le jeu.
        if (!Ready || View == null || View->State != 6 || View->ClientObjectIndex > 7) return null;
        var targets = RenderTargetManager.Instance();
        var texture = targets == null ? null : targets->GetCharaViewTexture(View->ClientObjectIndex);
        if (texture == null || texture->D3D11ShaderResourceView == null || texture->AllocatedWidth == 0 || texture->AllocatedHeight == 0) return null;
        var size = new System.Numerics.Vector2(texture->ActualWidth, texture->ActualHeight);
        return (new((nint)texture->D3D11ShaderResourceView), size, size / new System.Numerics.Vector2(texture->AllocatedWidth, texture->AllocatedHeight));
    }

    public void Turn(float by) { if (Ready && View != null && View->State == 6) View->SetCameraYawAndPitch(by, 0); }
    public void Zoom(float by) { if (Ready && View != null && View->State == 6) View->SetCameraDistance(by); }
    public void Center() { if (Ready && View != null && View->State == 6) View->ResetPositions(); }

    // --- Pièces que le job en cours peut porter.
    private uint jobOf;
    private HashSet<uint>? jobs;

    public bool ForJob(Gear gear)
    {
        var job = (uint)PlayerState.Instance()->CurrentClassJobId;
        if (jobs == null || job != jobOf)
        {
            jobOf = job;
            var name = Plugin.DataManager.GetExcelSheet<ClassJob>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(job)?.Abbreviation.ExtractText() ?? string.Empty;
            var mine = typeof(ClassJobCategory).GetProperty(name);
            // Un job que cette version du plugin ne connaît pas : tout est montré.
            jobs = Plugin.DataManager.GetExcelSheet<ClassJobCategory>().Where(c => mine == null || mine.GetValue(c) is true).Select(c => c.RowId).ToHashSet();
        }

        return jobs.Contains(gear.Jobs);
    }

    public static bool Wearable(ItemBook book, Gear gear) => book.Allows(gear, PlayerState.Instance()->Race, PlayerState.Instance()->Sex);
}
