using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace JolieMiroir;

// Panneau des skins, sur le modèle du panneau des jobs de Jolie-Auras : un clic met le skin, ou la tenue.
public sealed class SkinPanel(Config config, Disguise disguise, Window window) : IDisposable
{
    private const int Columns = 6;
    private readonly IFontHandle font = Fonts.Make(20);

    public void Dispose() => font.Dispose();

    public void Toggle()
    {
        bringUp = config.SkinPanel = !config.SkinPanel;
        Plugin.PluginInterface.SavePluginConfig(config);
    }

    private bool bringUp; // ouvert d'un clic : la fenêtre devient active, et Échap la referme

    public void Draw()
    {
        if (!config.SkinPanel || !Plugin.ClientState.IsLoggedIn) return;
        if (!Fonts.Ready(font)) return; // s'affiche d'un coup, avec la bonne police
        using var pushed = Fonts.Push(font, 20 * ImGuiHelpers.GlobalScale);
        Ui.PushStyle();
        ImGuiHelpers.ForceNextWindowMainViewport();
        window.Develop(); // les photos qui manquent se font aussi d'ici
        if (bringUp) { ImGui.SetNextWindowFocus(); bringUp = false; }
        Escape.Watch("###joliemiroirskins", Toggle);
        var open = true;
        if (ImGui.Begin("###joliemiroirskins", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollbar))
        {
            Ui.Strip();
            Ui.PanelTitle("Skins", Plugin.Flower("fleur_grand"));
            ImGui.BeginGroup();
            DrawTiles();
            ImGui.EndGroup();
            if (config.ShowSurpriseButton) DrawSurprise(ImGui.GetItemRectMax().X);
        }

        ImGui.End();
        Ui.PopStyle();
        if (!open) Toggle();
    }

    private string? refused; // pourquoi la dernière surprise n'a pas pu se mettre

    // La baguette magique, en bas à droite : clic, un look au hasard mis tout de suite ; clic droit, ce qui est mélangé.
    private void DrawSurprise(float right)
    {
        if (Plugin.Flower("baguette") is not { } wand) return;
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(MathF.Round(46 * scale));
        var at = new Vector2(right - size.X, ImGui.GetCursorScreenPos().Y);
        ImGui.SetCursorScreenPos(at);
        var pressed = ImGui.InvisibleButton("##surprise", size);
        var hot = ImGui.IsItemHovered();
        var nothing = config.SurpriseMix == Blend.None;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 6 * scale);
        draw.AddImage(wand, at, at + size, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, nothing ? 0.4f : hot ? 1f : 0.9f)));
        if (!hot) { refused = null; return; }
        ImGui.SetTooltip((refused ?? (nothing ? "Rien à mélanger pour l'instant." : "Surprise ! Un look au hasard, mis tout de suite")) + "\nClic droit : choisir ce qui est mélangé");
        if (pressed && !nothing) refused = window.SurpriseNow();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) window.OpenSurprise();
    }

    private void DrawTiles()
    {
        for (var i = 0; i < Lists.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var part = (Part)i;
            var on = !config.PanelArms && part == config.PanelList;
            if (!(on ? Ui.GoldButton(Lists[i]) : ImGui.Button(Lists[i])) || on) continue;
            (config.PanelList, config.PanelArms) = (part, false);
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        ImGui.SameLine();
        const string arms = "Armes favorites";
        if ((config.PanelArms ? Ui.GoldButton(arms) : ImGui.Button(arms)) && !config.PanelArms)
        {
            config.PanelArms = true;
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        if (config.PanelArms) DrawArms();
        else DrawList(config.PanelList);
    }

    // Armes marquées d'une étoile, pour le job en cours. Un clic change l'arme et garde tout le reste.
    private unsafe void DrawArms()
    {
        var player = Control.GetLocalPlayer();
        if (window.Book is not { } book || player == null) { ImGui.TextDisabled("Liste des armes en préparation…"); return; }
        var main = book.Weapon(player->DrawData.WeaponData[0].ModelId.Value);
        var off = book.Weapon(player->DrawData.WeaponData[1].ModelId.Value);
        if (off is { TwoHands: true } || off?.Category == main?.Category) off = null; // seulement un bouclier ou un outil secondaire
        if (main == null) ImGui.TextDisabled("Aucune arme reconnue en main.");
        foreach (var real in new[] { main, off })
        {
            if (real == null) continue;
            if (off != null) ImGui.TextColored(Ui.Gold, book.CategoryNames.GetValueOrDefault(real.Category, "Arme"));
            ArmRow(book, real);
        }
    }

    private void ArmRow(ItemBook book, Gear real)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var side = MathF.Round(76 * scale);
        var cell = new Vector2(MathF.Round(92 * scale), side + 4 * scale + ImGui.GetTextLineHeight());
        var gap = MathF.Round(8 * scale);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var now = disguise.Wanted;
        var piece = now?.Outfit.Weapons.GetValueOrDefault(real.Category);
        var shape = piece?.Item is { } id ? book.ById.GetValueOrDefault(id)?.Shape : null;
        var blocked = disguise.Blocked(now?.Look);
        // La vraie arme d'abord, puis les favorites, une seule par apparence.
        var tiles = (book.ByCategory.GetValueOrDefault(real.Category) ?? []).Where(g => config.Favorites.Contains(g.Id)).DistinctBy(g => g.Shape).Prepend(null).ToList();
        ImGui.PushID((int)real.Category);
        for (var i = 0; i < tiles.Count; i++)
        {
            var gear = tiles[i];
            var at = start + new Vector2(i % Columns * (cell.X + gap), i / Columns * (cell.Y + gap));
            ImGui.SetCursorScreenPos(at);
            var pressed = ImGui.InvisibleButton("##arme" + i, cell);
            var hot = ImGui.IsItemHovered();
            var on = gear == null ? piece == null : gear.Shape == shape;
            var from = at + new Vector2(MathF.Round((cell.X - side) / 2), 0);
            var to = from + new Vector2(side);
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 6 * scale);
            if (Icon((gear ?? real).Icon) is { } image)
                draw.AddImageRounded(image, from + new Vector2(2 * scale), to - new Vector2(2 * scale), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null ? 0.4f : hot || on ? 1f : 0.85f)), 5 * scale);
            if (on) draw.AddRect(from, to, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);

            var name = gear?.Name ?? "La mienne";
            var wide = ImGui.CalcTextSize(name).X;
            draw.PushClipRect(at, at + cell, true);
            draw.AddText(new Vector2(at.X + MathF.Max(0, MathF.Round((cell.X - wide) / 2)), to.Y + 4 * scale), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), name);
            draw.PopClipRect();
            if (hot) ImGui.SetTooltip(blocked ?? (gear == null ? $"Remettre ma vraie arme : {real.Name}" : name));
            if (!pressed || blocked != null || (now?.Look ?? disguise.OwnLook) is not { } look) continue;
            var outfit = now?.Outfit.Copy() ?? new Outfit();
            if (gear == null) outfit.Weapons.Remove(real.Category);
            else outfit.Weapons[real.Category] = Window.With(piece, 0, gear.Id);
            var next = new Skin(look, outfit, now?.Voice ?? 0);
            if (next.Voice == 0 && outfit.IsEmpty() && look.Equals(disguise.OwnLook)) next = null;
            window.FollowAuto(now, next);
            Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(next, Change.Arm));
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Math.Min(tiles.Count, Columns) * (cell.X + gap) - gap, (tiles.Count + Columns - 1) / Columns * (cell.Y + gap) - gap));
        if (tiles.Count == 1) ImGui.TextDisabled("Aucune favorite : clique sur l'étoile d'une arme, dans la page « Armes ».");
    }

    private static readonly string[] Lists = { "Skins", "Personnages", "Tenues" }; // dans l'ordre de Part

    // Ce que donnerait un clic dans une liste. saved null : la première case, son propre personnage.
    private Skin? After(SavedSkin? saved, Part part)
    {
        if (saved == null && part == Part.Both) return null;
        if (part != Part.Both && disguise.OwnLook == null) return null;
        var now = disguise.Wanted ?? (part == Part.Both ? null : new Skin(disguise.OwnLook!, new Outfit(), 0));
        var next = part switch
        {
            Part.Look => now! with { Look = saved == null ? disguise.OwnLook! : new Look(saved.Look), Voice = saved?.Voice ?? 0 },
            Part.Outfit => now! with { Outfit = saved?.Outfit.Copy() ?? new Outfit() },
            _ => new Skin(new Look(saved!.Look), saved.Outfit.Copy(), saved.Voice),
        };
        return next.Voice == 0 && next.Outfit.IsEmpty() && next.Look.Equals(disguise.OwnLook) ? null : next; // plus rien de changé
    }

    private readonly Dictionary<Part, SavedSkin?> clicked = new(); // dernière case cliquée de chaque liste

    // Ce que cette case remet est ce qui est porté. saved null : la première case.
    // weapons faux : même si l'arme a été changée depuis.
    private bool Worn(SavedSkin? saved, Part part, bool weapons = true)
    {
        var now = disguise.Wanted;
        return saved == null
            ? now == null || part == Part.Outfit && now.Outfit.IsEmpty() || part == Part.Look && now.Voice == 0 && now.Look.Equals(disguise.OwnLook)
            : now != null && (part == Part.Outfit || now.Voice == saved.Voice && now.Look.Equals(new Look(saved.Look))) && (part == Part.Look || now.Outfit.Same(saved.Outfit, weapons));
    }

    private void DrawList(Part part)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var side = MathF.Round(76 * scale);
        var cell = new Vector2(MathF.Round(92 * scale), side + 4 * scale + ImGui.GetTextLineHeight());
        var gap = MathF.Round(8 * scale);
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var tiles = config.Skins.Where(s => s.Part == part && Look.Check(s.Look)).Prepend(null).ToList();
        // Une seule case allumée, même si plusieurs sont identiques : la dernière cliquée, sinon la première.
        var lit = clicked.TryGetValue(part, out var last) && tiles.Contains(last) && Worn(last, part) ? tiles.IndexOf(last) : tiles.FindIndex(t => Worn(t, part));
        if (lit < 0) lit = last != null && Worn(last, part, false) ? tiles.IndexOf(last) : tiles.FindIndex(t => Worn(t, part, false));

        ImGui.PushID((int)part);
        for (var i = 0; i < tiles.Count; i++)
        {
            var saved = tiles[i];
            var now = disguise.Wanted;
            var blocked = disguise.Blocked(part == Part.Outfit ? now?.Look : saved == null ? null : new Look(saved.Look));
            var at = start + new Vector2(i % Columns * (cell.X + gap), i / Columns * (cell.Y + gap));
            ImGui.SetCursorScreenPos(at);
            var pressed = ImGui.InvisibleButton("##skin" + i, cell);
            var hot = ImGui.IsItemHovered();
            var on = i == lit;
            var from = at + new Vector2(MathF.Round((cell.X - side) / 2), 0);
            var to = from + new Vector2(side);
            var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null ? 0.4f : hot || on ? 1f : 0.85f));
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 6 * scale);
            // « Moi » : la photo de ta vraie tête ; la fleur tant qu'elle n'est pas prise.
            var mine = part == Part.Look ? window.MyFace : window.Me; // un modèle se montre sans coiffe
            var image = saved != null ? window.Thumb(saved) : part == Part.Outfit ? Icon(ItemBook.EmptyIcons[1]) : mine != null ? window.Thumb(mine) : null;
            if (image is { } face) draw.AddImageRounded(face, from + new Vector2(2 * scale), to - new Vector2(2 * scale), Vector2.Zero, Vector2.One, tint, 5 * scale);
            else if (saved == null && part != Part.Outfit && mine == null && Plugin.Flower("fleur") is { } flower) draw.AddImage(flower, from, to, Vector2.Zero, Vector2.One, tint);
            if (on) draw.AddRect(from, to, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);

            var name = saved?.Name ?? (part == Part.Outfit ? "La mienne" : "Moi");
            var wide = ImGui.CalcTextSize(name).X;
            draw.PushClipRect(at, at + cell, true);
            draw.AddText(new Vector2(at.X + MathF.Max(0, MathF.Round((cell.X - wide) / 2)), to.Y + 4 * scale), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), name);
            draw.PopClipRect();
            if (hot) ImGui.SetTooltip(blocked ?? (saved == null
                ? part switch { Part.Look => "Remettre mon vrai personnage, en gardant la tenue", Part.Outfit => "Remettre ma vraie tenue, en gardant le personnage", _ => "Revenir à mon vrai personnage" }
                : name + part switch { Part.Look => "\nChange seulement le personnage", Part.Outfit => "\nChange seulement la tenue", _ => string.Empty }));
            if (!pressed || blocked != null) continue;
            clicked[part] = saved;
            // Un skin allume aussi son personnage et sa tenue dans leurs listes.
            if (part == Part.Both)
                foreach (var half in new[] { Part.Look, Part.Outfit }) clicked[half] = saved == null ? null : config.Skins.Find(s => s.Part == half && s.With(saved));
            var next = After(saved, part);
            window.Follow(next);
            Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(next, part switch { Part.Look => Change.Look, Part.Outfit => Change.Outfit, _ => Change.Skin }));
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Math.Min(tiles.Count, Columns) * (cell.X + gap) - gap, (tiles.Count + Columns - 1) / Columns * (cell.Y + gap) - gap));
        if (tiles.Count == 1) ImGui.TextDisabled("Enregistre-les dans « Skins et tenues ».");
    }

    private static ImTextureID? Icon(uint icon) => Plugin.Textures.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon), out var texture) ? texture.GetWrapOrDefault()?.Handle : null;
}
