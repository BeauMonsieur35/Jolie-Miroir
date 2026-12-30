using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace JolieMiroir;

// Fenêtre « Personnage » du jeu : son personnage porte aussi le skin.
// Le jeu y remet sans cesse le vrai équipement ; comme pour le vrai personnage, seul le dessin est remplacé.
public sealed unsafe partial class Disguise
{
    private const uint SheetReady = 6;
    private bool sheetOld; // il montre encore l'apparence d'avant
    private bool sheetReal;

    // La fenêtre montre le vrai personnage, même si un skin est en place. En jeu, rien ne change.
    public bool SheetReal
    {
        get => sheetReal;
        set { if (sheetReal != value) (sheetReal, sheetOld) = (value, true); }
    }

    private Skin? SheetSkin => sheetReal ? null : Wanted;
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

    // Le cadrage dépend du clan et du genre : ces zooms, homme puis femme pour chaque clan (le premier ne sert pas), sont ceux du jeu pour cette fenêtre.
    private static readonly float[] Zooms =
    {
        1f, 1f, 1.52f, 1.6f, 1.38f, 1.48f,
        1.33f, 1.38f, 1.33f, 1.38f, 2.4f, 2.4f,
        2.4f, 2.4f, 1.6f, 1.65f, 1.6f, 1.65f,
        1.2f, 1.25f, 1.2f, 1.25f, 1.26f, 1.7f,
        1.26f, 1.7f, 1.2f, 1.38f, 1.2f, 1.38f,
        1.31f, 1.31f, 1.31f, 1.31f,
    };

    // Ceux du skin, sinon un grand personnage serait coupé quand le vrai est un Lalafell.
    private void Frame(CharaView* view, Character* body)
    {
        var look = SheetSkin?.Look.Data ?? body->DrawData.CustomizeData;
        var at = look.Tribe * 2 + look.Sex;
        if (at >= Zooms.Length || view->ZoomRatio == Zooms[at]) return;
        view->ZoomRatio = Zooms[at];
        view->ResetPositions();
    }

    private void KeepSheet()
    {
        if (hidden != 0) return;
        var view = Sheet();
        if (view == null) { sheetOld = false; return; } // fermée : elle prendra la bonne apparence en s'ouvrant
        if (view->State != SheetReady) return;
        var body = view->GetCharacter();
        if (body == null) return;
        Frame(view, body);
        if (body->DrawObject == null) return;
        if (sheetOld)
        {
            // Sans dessin, le jeu recommence de lui-même son aperçu, en repassant par OnCreate.
            sheetOld = false;
            body->DisableDraw();
            return;
        }

        if (SheetSkin is { } shown) Size.Put((GameObject*)body, MathF.Min(shown.Outfit.Size, Size.MostShown));
        if (SheetSkin is not { } skin || view->CharacterDataCopied || view->CharacterLoaded) return;
        var drawing = (CharacterBase*)body->DrawObject;
        if (drawing->GetModelType() != CharacterBase.ModelType.Human || drawing->HasModelInSlotLoaded != 0 || drawing->HasModelFilesInSlotLoaded != 0) return;
        var human = (Human*)drawing;
        if (skin.Outfit.VisorUp is { } up) PutVisor(human, up);
        if (FaceModel(ItemBook.FaceOf(skin.Outfit)) is { } face) PutFace(human, face, sheetFace);
    }
}
