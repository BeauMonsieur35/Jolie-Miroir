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
            var right = ImGui.GetItemRectMax().X;
            DrawCopy(right);
            if (config.ShowSurpriseButton) DrawSurprise(right, ImGui.GetItemRectMax().Y);
        }

        ImGui.End();
        Ui.PopStyle();
        if (!open) Toggle();
    }

    private string? refused; // pourquoi la dernière surprise n'a pas pu se mettre

    // Le dé magique, en bas à droite : clic, un look au hasard mis tout de suite ; clic droit, ce qui est mélangé.
    private void DrawSurprise(float right, float bottom)
    {
        if (Plugin.Flower("de") is not { } die) return;
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(MathF.Round(46 * scale));
        var at = new Vector2(right, bottom) - size; // à côté du cadre de copie, toujours tout en bas
        ImGui.SetCursorScreenPos(at);
        var pressed = ImGui.InvisibleButton("##surprise", size);
        var hot = ImGui.IsItemHovered();
        var nothing = config.SurpriseMix == Blend.None;
        var draw = ImGui.GetWindowDrawList();
        draw.AddImage(die, at, at + size, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, nothing ? 0.4f : hot ? 1f : 0.8f)));
        if (!hot) { refused = null; return; }
        ImGui.SetTooltip((refused ?? (nothing ? "Rien à mélanger pour l'instant." : "Surprise ! Un look au hasard, mis tout de suite" + (config.SurpriseMinutes > 0 ? $", pour {config.SurpriseMinutes} min" : string.Empty))) + "\nClic droit : choisir ce qui est mélangé, et la durée");
        if (pressed && !nothing) refused = window.SurpriseNow();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) window.OpenSurprise();
    }

    private (SavedSkin Look, Part Part, DateTime At)? copied; // dernière copie, tant qu'elle est portée
    private static readonly string[] Copies = { "Skin", "Personnage", "Tenue" }; // dans l'ordre de Part

    // Sous les cases : prendre l'apparence du joueur ou du PNJ ciblé. La copie se met tout de suite ; elle n'est rangée dans les listes que sur demande.
    private void DrawCopy(float right)
    {
        var scale = ImGuiHelpers.GlobalScale;
        // Un cadre à part, sous les cases ; le dé reste en dehors, à droite.
        var corner = ImGui.GetCursorScreenPos() + new Vector2(0, 6 * scale);
        var edge = right - (config.ShowSurpriseButton ? 56 * scale : 0);
        var pad = new Vector2(10, 8) * scale;
        ImGui.SetCursorScreenPos(corner + pad);
        var target = Plugin.Targets.Target;
        var refusal = target is null or Dalamud.Game.ClientState.Objects.Types.ICharacter ? Window.Uncopiable(target?.Address ?? 0) : "Seuls les joueurs et les PNJ peuvent être copiés.";
        var name = target?.Name.TextValue ?? string.Empty;

        ImGui.BeginGroup();
        ImGui.TextColored(Ui.Gold, "Copier la cible");
        var at = ImGui.GetCursorScreenPos();
        ImGui.PushClipRect(at, new Vector2(edge - pad.X, at.Y + ImGui.GetTextLineHeightWithSpacing()), true);
        ImGui.TextColored(refusal == null ? Ui.Cream : Ui.Muted, refusal == null ? name : target == null ? "Aucune cible" : "Cible impossible à copier");
        ImGui.PopClipRect();

        var npc = refusal == null && Window.IsNpc(target!.Address);
        var reason = refusal ?? (window.Book == null ? "Liste des objets en préparation…" : disguise.Blocked(disguise.Wanted?.Look));
        for (var i = 0; i < Copies.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var part = (Part)i;
            var no = reason ?? (npc && part != Part.Both ? "Un PNJ se copie en entier : choisis « Skin »." : null);
            ImGui.BeginDisabled(no != null);
            var pressed = ImGui.Button(Copies[i] + "##copier");
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(no ?? part switch
            {
                Part.Look => "Prend sa race, son visage, sa coiffure et sa voix. Ta tenue reste.",
                Part.Outfit => "Prend ses vêtements et son arme, si ton job peut la tenir. Ton personnage reste.",
                _ => "Prend tout : son personnage et sa tenue.",
            } + "\nToi seule le vois.");
            if (pressed && no == null && target != null) Take(target.Address, name, npc ? Part.Npc : part);
        }

        // Le délai se choisit avant de copier.
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "Durée");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.CalcTextSize(Span(0)).X + ImGui.GetFrameHeight() + ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.BeginCombo("##duree", Span(config.CopyMinutes)))
        {
            foreach (var minutes in new[] { 5, 15, 30, 60, 0 })
                if (ImGui.Selectable(Span(minutes), minutes == config.CopyMinutes))
                {
                    config.CopyMinutes = minutes;
                    Plugin.PluginInterface.SavePluginConfig(config);
                }

            ImGui.EndCombo();
        }
        else if (ImGui.IsItemHovered()) ImGui.SetTooltip("Durée de la prochaine copie. À la fin, ton skin d'avant revient tout seul, jamais en plein combat.");

        DrawCopied(edge - pad.X);
        ImGui.EndGroup();
        var end = new Vector2(edge, ImGui.GetItemRectMax().Y + pad.Y);
        ImGui.GetWindowDrawList().AddRect(corner, end, ImGui.GetColorU32(Ui.Gold with { W = 0.45f }), 8 * scale, ImDrawFlags.None, MathF.Max(1, scale));
        ImGui.SetCursorScreenPos(corner);
        ImGui.Dummy(end - corner);

        static string Span(int minutes) => minutes == 0 ? "Sans limite" : $"{minutes} min";
    }

    private void Take(nint address, string name, Part part)
    {
        if (window.Copy(address, name, disguise.Wanted?.Outfit) is not { } copy) return;
        if (disguise.Blocked(part == Part.Outfit ? disguise.Wanted?.Look : new Look(copy.Look)) is { } blocked)
        {
            copied = null;
            refusedCopy = (blocked, DateTime.UtcNow);
            return;
        }

        refusedCopy = null;
        copied = (copy, part, DateTime.UtcNow);
        var next = After(copy, part);
        window.Follow(next);
        var minutes = config.CopyMinutes;
        Plugin.Framework.RunOnFrameworkThread(() => { if (minutes > 0) disguise.Lend(next, minutes); else disguise.Set(next, Change.Copy, from: Origin.Copy); });
    }

    private (string Why, DateTime At)? refusedCopy; // pourquoi la dernière copie n'a pas pu se mettre

    // Après une copie : le temps qui reste, et de quoi l'enregistrer.
    private void DrawCopied(float right)
    {
        if (refusedCopy is { } no)
        {
            if ((DateTime.UtcNow - no.At).TotalSeconds < 5) Wrapped(no.Why);
            else refusedCopy = null;
        }

        if (disguise.Loan is { } loan)
        {
            var left = loan.Until - DateTime.UtcNow;
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Ui.Muted, left > TimeSpan.Zero ? $"Retour à ton skin dans {(int)left.TotalMinutes}:{left.Seconds:00}" : "Retour à ton skin dès que possible");
            ImGui.SameLine();
            // Le même rouge que « Reset ».
            var red = new Vector4(0.82f, 0.2f, 0.22f, 1);
            ImGui.PushStyleColor(ImGuiCol.Button, red with { W = 0.85f });
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, red);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, red with { W = 0.7f });
            ImGui.PushStyleColor(ImGuiCol.Text, Vector4.One);
            var remove = ImGui.Button("Supprimer");
            ImGui.PopStyleColor(4);
            if (remove) Plugin.Framework.RunOnFrameworkThread(disguise.GiveBack);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(disguise.Blocked(loan.Back?.Look) ?? "Retirer cette apparence et remettre ton skin d'avant tout de suite");
        }

        if (copied is not { } last) return;
        // Une autre apparence a été mise depuis : plus rien à enregistrer.
        if ((DateTime.UtcNow - last.At).TotalSeconds > 1 && !Worn(last.Look, last.Part, false)) { copied = null; return; }
        var called = last.Look.Name;
        var pressed = Ui.GoldButton($"Enregistrer « {(called.Length > 16 ? called[..15].Trim() + "…" : called)} »###enregistrercopie");
        if (last.Part == Part.Npc && ImGui.IsItemHovered()) ImGui.SetTooltip("Range aussi ses autres tenues, avec leur extension (ARR, HW, SB…).");
        if (!pressed) return;
        var kept = window.Store(last.Look, last.Part);
        clicked[last.Part] = kept;
        if (last.Part == Part.Both)
            foreach (var half in new[] { Part.Look, Part.Outfit }) clicked[half] = config.Skins.Find(s => s.Part == half && s.With(kept));
        (config.PanelList, config.PanelArms) = (last.Part, false); // sa liste s'ouvre : on l'y voit
        Plugin.PluginInterface.SavePluginConfig(config);
        copied = null;

        void Wrapped(string text)
        {
            ImGui.PushTextWrapPos(right - ImGui.GetWindowPos().X);
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, 0.7f, 0.2f, 1));
            ImGui.TextWrapped(text);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }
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

        // Les PNJ enregistrés ont leur liste, après les armes.
        ImGui.SameLine();
        var npcs = !config.PanelArms && config.PanelList == Part.Npc;
        if ((npcs ? Ui.GoldButton("PNJ") : ImGui.Button("PNJ")) && !npcs)
        {
            (config.PanelList, config.PanelArms) = (Part.Npc, false);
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
        var whole = part is Part.Both or Part.Npc;
        if (saved == null && whole) return null;
        if (!whole && disguise.OwnLook == null) return null;
        var now = disguise.Wanted ?? (whole ? null : new Skin(disguise.OwnLook!, new Outfit(), 0));
        // Un PNJ se porte en entier : prendre un autre personnage ou une autre tenue le quitte, sans mélange.
        if (part == Part.Look && now!.Outfit.Npc) now = now with { Outfit = new Outfit() };
        if (part == Part.Outfit && (now!.Outfit.Npc || now.Look.Npc)) now = now with { Look = disguise.OwnLook!, Voice = 0 };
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
        var all = config.Skins.Where(s => s.Part == part && Look.Check(s.Look)).Prepend(null).ToList();
        // Une seule case allumée, même si plusieurs sont identiques : la dernière cliquée, sinon la première.
        var lit = clicked.TryGetValue(part, out var last) && all.Contains(last) && Worn(last, part) ? all.IndexOf(last) : all.FindIndex(t => Worn(t, part));
        if (lit < 0) lit = last != null && Worn(last, part, false) ? all.IndexOf(last) : all.FindIndex(t => Worn(t, part, false));
        // Les PNJ : une case chacun, avec la tenue portée, sinon la dernière choisie, sinon la plus récente.
        var people = part == Part.Npc ? config.Npcs() : null;
        var tiles = people == null ? all : people.Select(p => (lit > 0 ? p.Find(v => v == all[lit]) : null) ?? p.Find(v => v == last) ?? p[^1]).Prepend(null).ToList();
        lit = lit < 0 ? -1 : tiles.IndexOf(all[lit]);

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
            var forms = people != null && i > 0 && people[i - 1].Count > 1 ? people[i - 1] : null; // plusieurs tenues : un menu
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

            if (forms != null)
            {
                // Petite flèche : un menu s'ouvre.
                var tip = to - new Vector2(12, 11) * scale;
                draw.AddCircleFilled(tip, 9 * scale, ImGui.GetColorU32(Ui.Night(0.1f) with { W = 0.85f }));
                draw.AddTriangleFilled(tip + new Vector2(-4.5f, -2) * scale, tip + new Vector2(4.5f, -2) * scale, tip + new Vector2(0, 3.5f) * scale, ImGui.GetColorU32(hot || on ? Ui.Gold : Ui.Cream));
            }

            var name = (part == Part.Npc ? saved?.Who() : saved?.Name) ?? (part == Part.Outfit ? "La mienne" : "Moi");
            var wide = ImGui.CalcTextSize(name).X;
            draw.PushClipRect(at, at + cell, true);
            draw.AddText(new Vector2(at.X + MathF.Max(0, MathF.Round((cell.X - wide) / 2)), to.Y + 4 * scale), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), name);
            draw.PopClipRect();
            if (hot && forms != null) ImGui.SetTooltip($"{name} : choisir une de ses {forms.Count} tenues");
            else if (hot) ImGui.SetTooltip(blocked ?? (saved == null
                ? part switch { Part.Look => "Remettre mon vrai personnage, en gardant la tenue", Part.Outfit => "Remettre ma vraie tenue, en gardant le personnage", _ => "Revenir à mon vrai personnage" }
                : name + part switch { Part.Look => "\nChange seulement le personnage", Part.Outfit => "\nChange seulement la tenue", _ => string.Empty }));
            if (forms != null)
            {
                if (pressed) ImGui.OpenPopup("tenues" + i);
                // Sous la case ; remonté s'il dépasserait le bas de l'écran.
                var tall = forms.Count * (MathF.Round(52 * scale) + ImGui.GetStyle().ItemSpacing.Y) + 2 * ImGui.GetStyle().WindowPadding.Y;
                var screen = ImGuiHelpers.MainViewport;
                ImGui.SetNextWindowPos(new Vector2(at.X, MathF.Max(screen.Pos.Y, MathF.Min(at.Y + cell.Y + 2 * scale, screen.Pos.Y + screen.Size.Y - tall))));
                if (!ImGui.BeginPopup("tenues" + i)) continue;
                foreach (var form in forms) FormRow(form, forms.IndexOf(form), lit > 0 && form == tiles[lit]);
                ImGui.EndPopup();
                continue;
            }

            if (pressed && blocked == null) Wear(saved, part);
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Math.Min(tiles.Count, Columns) * (cell.X + gap) - gap, (tiles.Count + Columns - 1) / Columns * (cell.Y + gap) - gap));
        if (tiles.Count == 1) ImGui.TextDisabled(part == Part.Npc ? "Cible un PNJ, copie-le avec « Skin », puis enregistre-le." : "Enregistre-les dans « Skins et tenues ».");
    }

    // Une tenue d'un PNJ, dans son menu : sa photo et son extension.
    private void FormRow(SavedSkin form, int rank, bool on)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var side = MathF.Round(52 * scale);
        var at = ImGui.GetCursorScreenPos();
        var blocked = disguise.Blocked(new Look(form.Look));
        ImGui.BeginDisabled(blocked != null);
        var pressed = ImGui.Selectable("##tenue" + rank, on, ImGuiSelectableFlags.None, new Vector2(150 * scale, side));
        ImGui.EndDisabled();
        if (blocked != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(blocked);
        var draw = ImGui.GetWindowDrawList();
        var inset = new Vector2(2 * scale);
        if (window.Thumb(form) is { } face) draw.AddImageRounded(face, at + inset, at + new Vector2(side) - inset, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null ? 0.4f : 1)), 5 * scale);
        draw.AddText(at + new Vector2(side + 8 * scale, MathF.Round((side - ImGui.GetTextLineHeight()) / 2)), ImGui.GetColorU32(on ? Ui.Gold : blocked != null ? Ui.Muted : Ui.Cream), form.Version());
        if (pressed && blocked == null) Wear(form, Part.Npc);
    }

    // Met cette case. saved null : la première, son propre personnage.
    private void Wear(SavedSkin? saved, Part part)
    {
        clicked[part] = saved;
        // Un skin allume aussi son personnage et sa tenue dans leurs listes.
        if (part == Part.Both)
            foreach (var half in new[] { Part.Look, Part.Outfit }) clicked[half] = saved == null ? null : config.Skins.Find(s => s.Part == half && s.With(saved));
        var next = After(saved, part);
        window.Follow(next);
        Plugin.Framework.RunOnFrameworkThread(() => disguise.Set(next, part switch { Part.Look => Change.Look, Part.Outfit => Change.Outfit, _ => Change.Skin }));
    }

    private static ImTextureID? Icon(uint icon) => Plugin.Textures.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon), out var texture) ? texture.GetWrapOrDefault()?.Handle : null;
}
