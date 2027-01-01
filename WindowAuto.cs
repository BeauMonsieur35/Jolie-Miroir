using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;

namespace JolieMiroir;

// Pages Automatique et Transformation.
public sealed partial class Window
{
    private static readonly string[] Roles = { "Tanks", "Soigneurs", "Mêlée", "Distance", "Mages", "Artisans", "Récolteurs" };
    private List<(int Role, uint Id, string Name, uint Icon)>? roster;

    private void DrawAuto()
    {
        if (items() is not { } book) { Ui.Note("Liste des jobs en préparation…"); return; }
        Develop();
        var jobs = Roster(book);
        if (ImGui.BeginChild("auto", ImGui.GetContentRegionAvail(), false, ImGuiWindowFlags.NoScrollWithMouse))
        {
            var right = Ui.Right;
            Ui.Right = Ui.ScrollRight;
            var on = config.AutoSkins;
            Ui.Note("Le skin choisi se met tout seul, dès que possible et jamais en plein combat. Une surprise, une copie ou un skin mis à la main passe par-dessus, jusqu'à la fin de sa durée ou jusqu'au prochain changement de job, de lieu ou de moment.");
            Ui.Gap();

            ImGui.BeginDisabled(!on);
            Ui.Columns();
            Ui.Card("Lieu et moment", "Un skin entier, qui passe avant le job. Si plusieurs vont ensemble : donjon d'abord, puis nuit, puis ville. En partant, le skin du job ou celui d'avant revient.");
            MomentRow("Donjon", Moment.Duty, "Donjons, défis, raids et JcJ.");
            MomentRow("Nuit", Moment.Night, "De 18 h à 6 h, heure d'Éorzéa : environ 35 minutes sur 70.");
            MomentRow("Ville", Moment.Town, "Villes, auberges, quartiers résidentiels et maisons.");
            Ui.EndCard();
            DrawSets();
            Ui.SecondColumn();
            DrawPick(book, jobs);
            Ui.Join();
            ImGui.EndDisabled();
            Ui.SmoothScroll();
            Ui.Right = right;
        }

        ImGui.EndChild();
    }

    // Les jobs avec leur rôle, dans l'ordre du jeu.
    private List<(int Role, uint Id, string Name, uint Icon)> Roster(ItemBook book)
    {
        return roster ??= book.Jobs.Select(j => (Role(Plugin.DataManager.GetExcelSheet<ClassJob>().GetRow(j.Id).UIPriority), j.Id, j.Name, j.Icon)).OrderBy(j => j.Item1).ToList();

        static int Role(int order) => order > 200 ? 6 : order > 100 ? 5 : Math.Clamp((order - 1) / 10, 0, 4);
    }

    private void MomentRow(string name, Moment moment, string help)
    {
        Ui.Row(name, help);
        if (SkinChoice(config.MomentSkins.GetValueOrDefault(moment) ?? string.Empty, 0) is { } choice) { config.MomentSkins[moment] = choice; touched = true; }
        Ui.EndRow();
    }

    // Un job qui n'a qu'un ensemble se règle par son job : seuls les autres sont montrés, et ceux déjà réglés.
    private void DrawSets()
    {
        Ui.Card("Ensembles d'équipement", "Passe avant le job, et après le lieu et le moment. Le réglage suit le numéro de l'ensemble : si tu changes leur ordre, refais-le.");
        var all = Gearsets.All();
        var choices = Gearsets.Choices(config);
        var some = false;
        foreach (var set in all)
        {
            var now = choices.GetValueOrDefault(set.Key);
            if (string.IsNullOrEmpty(now) && all.Count(s => s.Job == set.Job) < 2) continue;
            some = true;
            if (JobRow("ensemble" + set.Key, $"{set.Number}. {set.Name}", 62000 + set.Job, now) is { } choice) { Gearsets.Choices(config, true)[set.Key] = choice; touched = true; }
        }

        Ui.Note(some ? "Pour les jobs qui ont plusieurs ensembles." : "Aucun job n'a plusieurs ensembles : les choix par job suffisent.");
        Ui.EndCard();
    }

    private uint pickJob, pickWorn; // job montré, et celui du personnage à la dernière image

    // Un job dans le menu, puis ce qu'il met : modèle, tenue et arme, chacun à part.
    private unsafe void DrawPick(ItemBook book, List<(int Role, uint Id, string Name, uint Icon)> jobs)
    {
        if (jobs.Count == 0) return;
        // Au changement de job, la page suit.
        var player = Control.GetLocalPlayer();
        var mine = player == null ? 0 : Auto.JobOf(player->ClassJob);
        if (mine != pickWorn) { pickWorn = mine; if (jobs.Exists(j => j.Id == mine)) pickJob = mine; }
        if (!jobs.Exists(j => j.Id == pickJob)) pickJob = jobs[0].Id;
        var job = jobs.Find(j => j.Id == pickJob);
        var pick = config.Jobs.GetValueOrDefault(job.Id) ?? new JobPick();

        Ui.Card("Par job", "Mis tout seul quand tu passes sur ce job. Ce que tu laisses sur « Ne rien changer » reste comme il était. En doré dans le menu : les jobs déjà réglés.");
        Ui.Row("##job");
        var high = ImGui.GetFrameHeight();
        Picture(ImGui.GetWindowDrawList(), job.Icon, Ui.RowAt, high);
        Ui.List(job.Name, () =>
        {
            var role = -1;
            var side = MathF.Round(high * 1.15f);
            foreach (var one in jobs)
            {
                if (one.Role != role) { role = one.Role; ImGui.TextColored(Ui.Muted, Roles[role]); }
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##job" + one.Id, one.Id == pickJob, ImGuiSelectableFlags.None, new Vector2(0, side))) pickJob = one.Id;
                if (one.Id == job.Id && ImGui.IsWindowAppearing()) ImGui.SetScrollHereY(0.5f);
                Picture(ImGui.GetWindowDrawList(), one.Icon, at, side);
                var made = config.Jobs.GetValueOrDefault(one.Id)?.Sign(config) is { Length: > 0 };
                ImGui.GetWindowDrawList().AddText(at + new Vector2(side * 1.3f, (side - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(made ? Ui.TitleInk : Ui.Cream), one.Name);
            }
        }, Ui.Right - Ui.RowAt.X - high - ImGui.GetFontSize() * 0.4f, "jobs");
        Ui.EndRow();
        Ui.EndCard();

        Ui.Card("Modèle", "Tes personnages enregistrés, puis tes PNJ. Un PNJ se met en entier, avec ses vêtements.");
        var faces = new List<(string, string, Func<ImTextureID?>)> { (Auto.Mine, "Moi", () => MyFace is { } me ? Thumb(me) : null) };
        foreach (var part in new[] { Part.Look, Part.Npc })
            faces.AddRange(config.Skins.Where(s => s.Part == part && Look.Check(s.Look)).Select(s => (s.Mark(), s.Name, (Func<ImTextureID?>)(() => Thumb(s)))));
        if (Choose("modele", faces, pick.LookIn(config)) is { } look) { pick.Look = look; Put(); }
        Ui.EndCard();

        var npc = config.Kept(pick.Look, Part.Npc) != null;
        Ui.Card("Tenue", "Tes tenues enregistrées.");
        if (npc) Ui.Note("Le PNJ choisi garde ses propres vêtements.");
        ImGui.BeginDisabled(npc);
        var clothes = new List<(string, string, Func<ImTextureID?>)> { (Auto.Mine, "La mienne", () => SkinPanel.Icon(ItemBook.EmptyIcons[1])) };
        clothes.AddRange(config.Skins.Where(s => s.Part == Part.Outfit && Look.Check(s.Look)).Select(s => (s.Mark(), s.Name, (Func<ImTextureID?>)(() => Thumb(s)))));
        if (Choose("tenue", clothes, npc ? string.Empty : pick.OutfitIn(config)) is { } outfit) { pick.Outfit = outfit; Put(); }
        ImGui.EndDisabled();
        Ui.EndCard();

        if (!book.JobArms.TryGetValue(job.Id, out var kinds)) return;
        var tools = job.Role >= 5;
        Arms(tools ? "Outil principal" : "Arme", kinds.Main);
        if (kinds.Off != 0) Arms(tools ? "Outil secondaire" : "Bouclier", [kinds.Off]);

        void Arms(string title, uint[] group)
        {
            Ui.Card(title, "Tes favoris pour ce job. Pour en ajouter, clique sur l'étoile d'une arme dans la page « Armes ».");
            // Une seule par apparence, comme dans le panneau.
            var gears = group.SelectMany(k => book.ByCategory.GetValueOrDefault(k) ?? []).Where(g => config.Favorites.Contains(g.Id)).DistinctBy(g => g.Shape).ToList();
            // Une arme choisie reste montrée, même sans son étoile.
            var now = group.Where(pick.Arms.ContainsKey).Select(k => book.ById.GetValueOrDefault(pick.Arms[k])).FirstOrDefault(g => g != null);
            if (now != null && !gears.Exists(g => g.Shape == now.Shape)) gears.Insert(0, now);
            if (gears.Count == 0) Ui.Note("Aucun favori : clique sur une étoile dans la page « Armes ».");
            else if (Choose(title, gears.Select(g => (g.Id.ToString(), g.Name, (Func<ImTextureID?>)(() => SkinPanel.Icon(g.Icon)))).ToList(), now == null ? string.Empty : gears.Find(g => g.Shape == now.Shape)!.Id.ToString()) is { } choice)
            {
                foreach (var kind in group) pick.Arms.Remove(kind);
                if (uint.TryParse(choice, out var id)) pick.Arms[book.ById[id].Category] = id;
                Put();
            }

            Ui.EndCard();
        }

        void Put() => (config.Jobs[job.Id], touched) = (pick, true);
    }

    // Des cases à image, la première pour ne rien changer. Rend le nouveau choix.
    private static string? Choose(string id, List<(string Value, string Name, Func<ImTextureID?> Photo)> all, string now)
    {
        string? next = null;
        var scale = ImGuiHelpers.GlobalScale;
        var gap = MathF.Round(7 * scale);
        var wide = Ui.Right - ImGui.GetCursorScreenPos().X;
        var columns = Math.Max(3, (int)((wide + gap) / (88 * scale + gap)));
        var cell = new Vector2(MathF.Floor((wide + gap) / columns - gap), 0);
        var inset = MathF.Round(5 * scale);
        var side = MathF.Min(cell.X - 2 * inset, MathF.Round(84 * scale));
        cell.Y = side + 2 * inset + ImGui.GetTextLineHeight();
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushID(id);
        for (var i = 0; i <= all.Count; i++)
        {
            var at = start + new Vector2(i % columns * (cell.X + gap), i / columns * (cell.Y + gap));
            ImGui.SetCursorScreenPos(at);
            var (value, name, photo) = i == 0 ? (string.Empty, "Ne rien changer", null) : all[i - 1];
            var on = value == now;
            if (ImGui.InvisibleButton("##case" + i, cell) && !on) next = value;
            var hot = ImGui.IsItemHovered();
            if (hot) ImGui.SetTooltip(name);
            if (!ImGui.IsItemVisible()) continue;
            draw.AddRectFilled(at, at + cell, ImGui.GetColorU32(Ui.Night(hot ? 0.19f : 0.12f)), 6 * scale);
            var ink = ImGui.GetColorU32(on ? Ui.Gold : i == 0 ? Ui.Muted : Ui.Cream);
            draw.PushClipRect(at, at + cell, true);
            if (i == 0)
            {
                // Sur deux lignes, au milieu.
                var line = ImGui.GetTextLineHeight();
                Words("Ne rien", at.Y + cell.Y / 2 - line);
                Words("changer", at.Y + cell.Y / 2);
            }
            else
            {
                var from = new Vector2(MathF.Round(at.X + (cell.X - side) / 2), at.Y + inset);
                if (photo!() is { } image) draw.AddImageRounded(image, from, from + new Vector2(side), Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One), 5 * scale);
                Words(name, from.Y + side + 2 * scale);
            }

            draw.PopClipRect();
            if (on) draw.AddRect(at, at + cell, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2 * scale);

            // Un nom trop long commence à gauche et se coupe au bord.
            void Words(string text, float y) => draw.AddText(new Vector2(at.X + MathF.Max(inset, MathF.Round((cell.X - ImGui.CalcTextSize(text).X) / 2)), MathF.Round(y)), ink, text);
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(wide, (all.Count + columns) / columns * (cell.Y + gap) - gap));
        return next;
    }

    private string? JobRow(string id, string name, uint icon, string? now)
    {
        Ui.Row("##" + id);
        var at = Ui.RowAt;
        var high = ImGui.GetFrameHeight();
        var em = ImGui.GetFontSize();
        var draw = ImGui.GetWindowDrawList();
        Picture(draw, icon, at, high);
        var width = MathF.Max(em * 5, Ui.Right - at.X - high - em * 9.5f);
        draw.PushClipRect(at, new Vector2(Ui.Right - width - em * 0.4f, at.Y + high), true); // un nom trop long s'arrête avant le menu
        draw.AddText(at + new Vector2(high + em * 0.4f, (high - em) / 2), ImGui.GetColorU32(ImGuiCol.Text), name);
        draw.PopClipRect();
        var choice = SkinChoice(now ?? string.Empty, width);
        Ui.EndRow();
        return choice;
    }

    // Menu des skins, avec leur photo. Rend le nouveau choix : vide pour ne rien changer, sinon « moi » ou le numéro du skin.
    private string? SkinChoice(string now, float width)
    {
        string? next = null;
        var saved = config.SkinOf(now);
        Ui.List(now == Auto.Mine ? "Moi" : saved?.Name ?? "Ne rien changer", () =>
        {
            var side = MathF.Round(ImGui.GetFrameHeight() * 1.7f);
            Line(string.Empty, "Ne rien changer", null, saved == null && now != Auto.Mine);
            Line(Auto.Mine, "Moi", Me is { } me ? Thumb(me) : null, now == Auto.Mine);
            foreach (var skin in config.Skins)
                if (skin.Part is Part.Both or Part.Npc && skin.Group.Length > 0) Line(skin.Group, skin.Name, Thumb(skin), skin == saved);

            void Line(string value, string name, ImTextureID? photo, bool on)
            {
                var at = ImGui.GetCursorScreenPos();
                if (ImGui.Selectable("##choix" + value, on, ImGuiSelectableFlags.None, new Vector2(0, side))) next = value;
                var draw = ImGui.GetWindowDrawList();
                if (photo is { } image) draw.AddImageRounded(image, at, at + new Vector2(side), Vector2.Zero, Vector2.One, 0xFFFFFFFF, side * 0.12f);
                draw.AddText(at + new Vector2(side * 1.2f, (side - ImGui.GetFontSize()) / 2), ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream), name);
            }
        }, width, "skin");
        return next;
    }

    private void DrawSparkle()
    {
        Ui.Columns();
        Ui.Card("Effets", "Joués sur ton personnage quand son apparence change. Toi seule les vois.");
        ImGui.BeginDisabled(!config.Sparkle);
        EffectRow("Skin", Change.Skin, "Un skin entier, avec son personnage et sa tenue.");
        EffectRow("Personnage", Change.Look, "Seulement le personnage ou la voix.");
        EffectRow("Tenue", Change.Outfit, "Seulement les vêtements.");
        EffectRow("Arme", Change.Arm, "Seulement l'arme.");
        EffectRow("Copie", Change.Copy, "Quand tu copies ta cible, puis quand la copie se dissipe.");
        ImGui.EndDisabled();
        Ui.Note("« Essayer » joue l'effet tout de suite sur ton personnage, en jeu. Avec « Appliquer », l'effet suit ce qui a changé.");
        Ui.EndCard();
        Ui.Join();
    }

    private void EffectRow(string name, Change change, string help)
    {
        var now = config.EffectOf(change);
        var known = Array.Find(Sparkle.All, e => e.File == now);
        Ui.Row(name, help);
        ImGui.BeginDisabled(known.File == null);
        if (Ui.PlaceButton("Essayer")) Plugin.Framework.RunOnFrameworkThread(() => sparkle.Play(now));
        ImGui.EndDisabled();
        Ui.List(known.Name ?? "Aucun", () =>
        {
            if (ImGui.Selectable("Aucun", known.File == null)) { config.Effects[change] = string.Empty; touched = true; }
            foreach (var (title, file) in Sparkle.All)
                if (ImGui.Selectable(title, file == now)) { config.Effects[change] = file; touched = true; }
        });
        Ui.EndRow();
    }

    // Mis automatiquement : les réglages suivent, sauf si on est en train de les modifier.
    public void FollowAuto(Skin? worn, Skin? next)
    {
        if (IsOpen && draft != null && (worn == null
                ? config.DraftVoice != 0 || !config.DraftOutfit.IsEmpty() || disguise.OwnLook is { } own && !own.Equals(new Look(draft))
                : config.DraftVoice != worn.Voice || !config.DraftOutfit.Same(worn.Outfit) || !worn.Look.Equals(new Look(draft)))) return;
        Follow(next);
    }
}
