using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace JolieMiroir;

// Fenêtre « Personnage » du jeu : son personnage porte aussi le skin.
// Le jeu y remet sans cesse le vrai équipement ; comme pour le vrai personnage, seul le dessin est remplacé.
public sealed unsafe partial class Disguise
{
    private delegate float RatioOf(nint view, uint race, uint sex);

    private const uint SheetReady = 6;
    private Hook<RatioOf>? ratio;
    private bool sheetOld; // il montre encore l'apparence d'avant
    private readonly FaceTry sheetFace = new();

    private static CharaView* Sheet()
    {
        var agents = AgentModule.Instance();
        var agent = agents == null ? null : (AgentStatus*)agents->GetAgentByInternalId(AgentId.Status);
        return agent == null || agent->CharaView.State == 0 ? null : (CharaView*)&agent->CharaView;
    }

    // Le jeu y donne la même taille à tout le monde : ce n'est donc pas tout à fait l'apparence du vrai personnage.
    private const int HeightAt = 3;
    private const byte SheetHeight = 50;

    private static bool IsSheet(CustomizeData* customize, Character* body)
    {
        var mine = customize->Data;
        return mine[HeightAt] == SheetHeight && mine.SequenceEqual(body->DrawData.CustomizeData.Data);
    }

    private static Character* SheetBody()
    {
        var view = Sheet();
        return view == null ? null : view->GetCharacter();
    }

    // Le cadrage dépend de la race : celle du skin, sinon un grand personnage serait coupé.
    private void WatchSheet()
    {
        if (ratio != null) return;
        var agents = AgentModule.Instance();
        var agent = agents == null ? null : (AgentStatus*)agents->GetAgentByInternalId(AgentId.Status);
        var table = agent == null ? null : *(nint**)&agent->CharaView;
        if (table == null) return;
        var at = table[12];
        // Un saut au début : la fonction est déjà suivie (reste d'une mise à jour du plugin sans relancer le jeu).
        if (*(uint*)at != 0xA8EC8148 && *(byte*)at != 0xE9 && *(ushort*)at != 0x25FF) { Plugin.Log.Warning("Fenêtre Personnage : cadrage laissé tel quel"); return; }
        ratio = Plugin.GameInterop.HookFromAddress<RatioOf>(at, OnRatio);
        ratio.Enable();
    }

    private float OnRatio(nint view, uint race, uint sex)
    {
        if (Wanted is { } skin && view == (nint)Sheet()) (race, sex) = ((uint)skin.Look.Race, skin.Look.Sex);
        return ratio!.Original(view, race, sex);
    }

    private void KeepSheet()
    {
        if (hidden != 0) return;
        var view = Sheet();
        if (view == null) { sheetOld = false; return; } // fermée : elle prendra la bonne apparence en s'ouvrant
        if (view->State != SheetReady) return;
        var body = view->GetCharacter();
        if (body == null || body->DrawObject == null) return;
        if (sheetOld)
        {
            // Sans dessin, le jeu recommence de lui-même son aperçu, en repassant par OnCreate.
            sheetOld = false;
            body->DisableDraw();
            return;
        }

        if (Wanted is not { } skin || view->CharacterDataCopied || view->CharacterLoaded) return;
        var drawing = (CharacterBase*)body->DrawObject;
        if (drawing->GetModelType() != CharacterBase.ModelType.Human || drawing->HasModelInSlotLoaded != 0 || drawing->HasModelFilesInSlotLoaded != 0) return;
        var human = (Human*)drawing;
        if (skin.Outfit.VisorUp is { } up) PutVisor(human, up);
        if (FaceModel(ItemBook.FaceOf(skin.Outfit)) is { } face) PutFace(human, face, sheetFace);
    }
}
