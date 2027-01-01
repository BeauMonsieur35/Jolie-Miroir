using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace JolieMiroir;

// Taille d'un PNJ. En plus de la taille choisie à la création, le jeu en donne une à part à certains (Ryne : 0,84) : elle multiplie tout le corps.
public static unsafe class Size
{
    // Au-delà, un géant sortirait de l'aperçu et de la fenêtre Personnage.
    public const float MostShown = 1.15f;

    public static float Of(Character* who)
    {
        var size = who->DrawObject != null ? ((DrawObject*)who->DrawObject)->Scale.X : who->Scale;
        return Sane(size);
    }

    public static float Sane(float size) => float.IsFinite(size) && size is > 0.1f and < 10 ? MathF.Round(size, 3) : 1;

    // Seul le dessin change de taille. Comme le jeu : la taille du personnage, puis le dessin est prévenu.
    public static void Put(GameObject* thing, float by, bool beast = false)
    {
        var body = thing == null ? null : (CharacterBase*)thing->DrawObject;
        if (body == null || !beast && body->GetModelType() != CharacterBase.ModelType.Human) return;
        var size = thing->Scale * by;
        if (!float.IsFinite(size) || size <= 0 || MathF.Abs(body->Scale.X - size) < 0.0005f) return;
        body->Scale = new(size, size, size);
        body->ObjectFlags |= 2;
        if ((body->OutlineFlags & 0xF) == 3) ((DrawObject*)body)->UpdateTransforms(true);
    }
}

public sealed unsafe partial class Disguise
{
    private float sized = 1; // taille en place

    // Remise à chaque image : le jeu redonne la vraie à chaque fois qu'il redessine.
    private void KeepSize(float wanted)
    {
        if (wanted == 1 && sized == 1) return;
        var player = Control.GetLocalPlayer();
        var manager = GameObjectManager.Instance();
        if (player == null || manager == null) return;
        sized = wanted;
        Size.Put((GameObject*)player, wanted, Wanted?.Beast != null);
        // Copies du personnage, en cinématique et en mode pose.
        for (var i = CopyStart; i < CopyEnd; i++)
        {
            var thing = manager->Objects.IndexSorted[i].Value;
            if (thing == null || thing->DrawObject == null || !thing->IsCharacter() || (nint)thing == (nint)SheetBody()) continue;
            if (IsCopy(&((Character*)thing)->DrawData, player)) Size.Put(thing, wanted);
        }
    }
}
