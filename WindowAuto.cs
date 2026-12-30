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
            if (!config.Skins.Exists(s => s.Part == Part.Both)) Ui.Note("Enregistre d'abord un skin dans « Skins et tenues ».");
            Ui.EndCard();

            ImGui.BeginDisabled(!on);
            Ui.Split();
            Ui.Card("Lieu et moment", "Passe avant le job. Si plusieurs vont ensemble : donjon d'abord, puis nuit, puis ville. En partant, le skin du job ou celui d'avant revient.");
            MomentRow("Donjon", Moment.Duty, "Donjons, défis, raids et JcJ.");
            MomentRow("Nuit", Moment.Night, "De 18 h à 6 h, heure d'Éorzéa : environ 35 minutes sur 70.");
            MomentRow("Ville", Moment.Town, "Villes, auberges, quartiers résidentiels et maisons.");
            Ui.EndCard();
            for (var role = 0; role < Roles.Length; role++)
            {
                if (role == 3) Ui.SecondColumn();
                Ui.Card(Roles[role]);
                foreach (var job in jobs)
                    if (job.Role == role) JobRow(job.Id, job.Name, job.Icon);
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

    private void JobRow(uint id, string name, uint icon)
    {
        var at = ImGui.GetCursorScreenPos();
        var high = ImGui.GetFrameHeight();
        var em = ImGui.GetFontSize();
        Ui.Row("##job" + id);
        var draw = ImGui.GetWindowDrawList();
        Picture(draw, icon, at, high);
        draw.AddText(at + new Vector2(high + em * 0.4f, (high - em) / 2), ImGui.GetColorU32(ImGuiCol.Text), name);
        if (SkinChoice(config.JobSkins.GetValueOrDefault(id) ?? string.Empty, MathF.Max(em * 5, Ui.Right - at.X - high - em * 9.5f)) is { } choice) { config.JobSkins[id] = choice; touched = true; }
        Ui.EndRow();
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
                if (skin.Part == Part.Both && skin.Group.Length > 0) Line(skin.Group, skin.Name, Thumb(skin), skin == saved);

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
        Ui.Split();
        var on = config.Sparkle;
        if (Ui.Card("Effet de transformation", ref on, "Joué sur ton personnage à chaque changement de skin. Toi seule le vois.")) { config.Sparkle = on; touched = true; }
        ImGui.BeginDisabled(!sparkle.Ready);
        Ui.Row("Effet");
        var now = Math.Clamp(config.SparkleKind, 0, Sparkle.All.Length - 1);
        Ui.List(Sparkle.All[now].Name, () =>
        {
            for (var i = 0; i < Sparkle.All.Length; i++)
                if (ImGui.Selectable(Sparkle.All[i].Name, i == now)) { config.SparkleKind = i; touched = true; }
        });
        Ui.EndRow();
        Ui.Row("##essayer");
        Ui.FromLeft = true;
        if (Ui.PlaceButton("Essayer")) Plugin.Framework.RunOnFrameworkThread(() => sparkle.Play(config.SparkleKind));
        Ui.EndRow();
        ImGui.EndDisabled();
        Ui.Note(sparkle.Ready ? "« Essayer » joue l'effet tout de suite sur ton personnage, en jeu." : "Cet effet n'est pas disponible avec cette version du jeu.");
        Ui.EndCard();
        Ui.Join();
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
