using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace JolieMiroir;

// Liste des PNJ enregistrés : une ligne par PNJ, ses tenues dans un menu.
public sealed partial class Window
{
    private readonly HashSet<SavedSkin> shown = new(); // tenue choisie dans le menu de chaque PNJ

    // seen : ce que montre l'aperçu ; set : ce qui est dans les réglages.
    private void DrawNpcs(SavedSkin? seen, SavedSkin? set)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var people = config.Npcs();
        var gone = new List<SavedSkin>();
        var up = -1;
        for (var i = 0; i < people.Count; i++)
        {
            var forms = people[i];
            // Celle que montrent les réglages ; sinon la dernière choisie dans le menu ; sinon la plus récente.
            var skin = (set != null && forms.Contains(set) ? set : forms.Find(shown.Contains)) ?? forms[^1];
            ImGui.PushID(i);
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(MathF.Max(84 * scale, ImGui.GetFrameHeight() * 3 + 8 * scale));
            SavedSkin? over = null, picked = null;
            // Un clic sur la photo le choisit. Le survol ne change rien : l'aperçu reste sur le PNJ choisi.
            if (ImGui.InvisibleButton("##choisir", new Vector2(side))) picked = skin;
            var hot = ImGui.IsItemHovered();
            if (hot) ImGui.SetTooltip("Montrer ce PNJ dans l'aperçu");
            ImGui.SetCursorScreenPos(at + new Vector2(side + 8 * scale, 0));
            ImGui.BeginGroup();
            var wide = MathF.Max(80, Ui.Right - ImGui.GetCursorScreenPos().X);
            ImGui.SetNextItemWidth(wide);
            var name = skin.Who();
            if (ImGui.InputText("##renommer", ref name, 19))
            {
                foreach (var form in forms) form.Name = name + form.Name[form.Who().Length..];
                touched = true;
            }

            ImGui.SetNextItemWidth(wide);
            ImGui.BeginDisabled(forms.Count == 1);
            if (ImGui.BeginCombo("##tenue", skin.Version()))
            {
                over = skin; // menu ouvert : l'aperçu montre déjà ce PNJ, pas celui des réglages
                foreach (var form in forms)
                {
                    if (ImGui.Selectable($"{form.Version()}##{forms.IndexOf(form)}", form == skin)) picked = form;

                    if (ImGui.IsItemHovered()) over = form; // l'aperçu la montre
                }

                ImGui.EndCombo();
            }

            ImGui.EndDisabled();
            if (ImGui.Button("Choisir")) picked = skin;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Le montre dans l'aperçu. « Appliquer » le met en jeu.");
            ImGui.SameLine();
            ImGui.BeginDisabled(i == 0);
            if (ImGui.ArrowButton("##monter", ImGuiDir.Up)) up = i;
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (Erase("Supprimer", i * 2, forms.Count > 1 ? $"Supprime seulement cette tenue : {skin.Version()}." : "Supprime ce PNJ.")) gone.Add(skin);
            if (forms.Count > 1)
            {
                ImGui.SameLine();
                if (Erase("Tout supprimer", i * 2 + 1, $"Supprime ce PNJ et ses {forms.Count} tenues.")) gone.AddRange(forms);
            }

            ImGui.EndGroup();
            if (Thumb(over ?? skin) is { } face) ImGui.GetWindowDrawList().AddImageRounded(face, at, at + new Vector2(side), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6 * scale);
            if (skin == seen || over != null || hot) ImGui.GetWindowDrawList().AddRect(at, at + new Vector2(side), ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);
            ImGui.SetCursorScreenPos(at);
            ImGui.Dummy(new Vector2(1, side + 6 * scale));
            if (over != null) pointed = over;
            if (picked != null)
            {
                shown.ExceptWith(forms);
                shown.Add(picked);
                Load(picked, Part.Npc);
            }

            ImGui.PopID();
        }

        if (up > 0)
        {
            (people[up], people[up - 1]) = (people[up - 1], people[up]);
            // Les mêmes places dans la liste, dans le nouvel ordre.
            var order = new Queue<SavedSkin>(people.SelectMany(p => p));
            for (var i = 0; i < config.Skins.Count; i++) if (config.Skins[i].Part == Part.Npc) config.Skins[i] = order.Dequeue();
            touched = true;
        }

        if (gone.Count == 0) return;
        gone.ForEach(DropPhoto);
        config.Skins.RemoveAll(gone.Contains);
        shown.ExceptWith(gone);
        sure = -1;
        touched = true;

        // Deux clics pour supprimer.
        bool Erase(string label, int id, string help)
        {
            var pressed = ImGui.Button((sure == id ? "Sûr ?" : label) + "##" + id);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(help);
            if (pressed && sure == id) return true;
            if (pressed) sure = id;
            else if (sure == id && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsItemHovered()) sure = -1;
            return false;
        }
    }
}
