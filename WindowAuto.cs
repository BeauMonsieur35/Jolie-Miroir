using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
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
            Ui.Right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X - 6 * ImGuiHelpers.GlobalScale;
            var on = config.AutoSkins;
            if (Ui.Card("Skins automatiques", ref on, "Le skin choisi se met tout seul, dès que possible et jamais en plein combat.")) { config.AutoSkins = on; touched = true; }
            Ui.Note("Un skin mis à la main reste jusqu'au prochain changement de job, de lieu ou de moment.");
            if (!config.Skins.Exists(s => s.Part is Part.Both or Part.Npc)) Ui.Note("Enregistre d'abord un skin dans « Skins et tenues ».");
            Ui.EndCard();

            ImGui.BeginDisabled(!on);
            Ui.Split();
            Ui.Card("Lieu et moment", "Passe avant le job. Si plusieurs vont ensemble : donjon d'abord, puis nuit, puis ville. En partant, le skin du job ou celui d'avant revient.");
            MomentRow("Donjon", Moment.Duty, "Donjons, défis, raids et JcJ.");
            MomentRow("Nuit", Moment.Night, "De 18 h à 6 h, heure d'Éorzéa : environ 35 minutes sur 70.");
            MomentRow("Ville", Moment.Town, "Villes, auberges, quartiers résidentiels et maisons.");
            Ui.EndCard();
            DrawSets();
            for (var role = 0; role < Roles.Length; role++)
            {
                if (role == 3) Ui.SecondColumn();
                Ui.Card(Roles[role]);
                foreach (var job in jobs)
                    if (job.Role == role && JobRow("job" + job.Id, job.Name, job.Icon, config.JobSkins.GetValueOrDefault(job.Id)) is { } choice) { config.JobSkins[job.Id] = choice; touched = true; }
                Ui.EndCard();
            }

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

        Ui.Note(some ? "Pour les jobs qui ont plusieurs ensembles." : "Aucun job n'a plusieurs ensembles : le skin du job suffit.");
        Ui.EndCard();
    }

    private string? JobRow(string id, string name, uint icon, string? now)
    {
        var at = ImGui.GetCursorScreenPos();
        var high = ImGui.GetFrameHeight();
        var em = ImGui.GetFontSize();
        Ui.Row("##" + id);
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

    private static readonly string[] Noises = { "Explosion et clochettes", "Petit son du jeu", "Aucun" };

    private void DrawSparkle()
    {
        Ui.Split();
        var on = config.Sparkle;
        if (Ui.Card("Effet de transformation", ref on, "Joué sur ton personnage quand son apparence change. Toi seule le vois.")) { config.Sparkle = on; touched = true; }
        ImGui.BeginDisabled(!on);
        EffectRow("Skin", Change.Skin, "Un skin entier, avec son personnage et sa tenue.");
        EffectRow("Personnage", Change.Look, "Seulement le personnage ou la voix.");
        EffectRow("Tenue", Change.Outfit, "Seulement les vêtements.");
        EffectRow("Arme", Change.Arm, "Seulement l'arme.");
        EffectRow("Copie", Change.Copy, "Quand tu copies ta cible, puis quand la copie se dissipe.");
        Ui.Row("Son de l'explosion colorée", "Joué avec l'effet « Explosion colorée ». « Essayer » le fait entendre.");
        Ui.List(Noises[(int)config.BurstNoise], () =>
        {
            for (var i = 0; i < Noises.Length; i++)
                if (ImGui.Selectable(Noises[i], i == (int)config.BurstNoise)) { config.BurstNoise = (Noise)i; touched = true; }
        });
        Ui.EndRow();
        ImGui.BeginDisabled(config.BurstNoise != Noise.Boom);
        var loud = config.BurstVolume;
        if (Ui.Number("Volume de l'explosion", ref loud, 5, 100, "Suit aussi le volume général et celui des effets sonores du jeu.", "%d %%")) { config.BurstVolume = loud; touched = true; }
        ImGui.EndDisabled();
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
