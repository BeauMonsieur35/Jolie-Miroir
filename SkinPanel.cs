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
            Ui.Strip(first: 1);
            Ui.PanelTitle("Skins", Plugin.Flower("fleur_grand"));
            var wide = MathF.Round(592 * ImGuiHelpers.GlobalScale); // six cases
            ImGui.Dummy(new Vector2(wide, 0));
            DrawNow(wide);
            DrawTiles();
            DrawHidden(wide);
            DrawLocks(wide);
            DrawCards(wide);
        }

        ImGui.End();
        Ui.PopStyle();
        if (!open) Toggle();
    }

    private string? refused; // pourquoi la dernière surprise n'a pas pu se mettre

    // Ce qui est mis pour un temps depuis ce panneau : son nom et son image, tant que c'est porté.
    private (Skin? Skin, string Name, SavedSkin? Photo, uint Icon)? lent;

    // En haut, seulement s'il y a un délai : ce qui est porté, le temps qui reste, et de quoi le retirer.
    private void DrawNow(float wide)
    {
        if (disguise.Loan is not { } loan) return;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var from = ImGui.GetCursorScreenPos();
        var high = MathF.Round(60 * scale);
        var side = MathF.Round(46 * scale);
        var pad = MathF.Round(7 * scale);
        draw.AddRectFilled(from, from + new Vector2(wide, high), ImGui.GetColorU32(Ui.Gold with { W = 0.08f }), 8 * scale);
        draw.AddRect(from, from + new Vector2(wide, high), ImGui.GetColorU32(Ui.Gold with { W = 0.35f }), 8 * scale, ImDrawFlags.None, MathF.Max(1, scale));

        var known = lent is { } last && ReferenceEquals(last.Skin, disguise.Wanted) ? lent : null;
        var at = from + new Vector2(pad);
        if ((known?.Photo is { } photo ? window.Thumb(photo) : known?.Icon is > 0 and var icon ? Icon(icon) : null) is { } picture)
            draw.AddImageRounded(picture, at, at + new Vector2(side), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 6 * scale);
        else if (Plugin.Flower(disguise.From switch { Origin.Surprise => "de", Origin.Coin => "piece", Origin.Copy => "baguette", _ => "masque" }) is { } drawing)
            draw.AddImage(drawing, at, at + new Vector2(side));

        var left = loan.Until - DateTime.UtcNow;
        var clock = left > TimeSpan.Zero ? $"{(int)left.TotalMinutes}:{left.Seconds:00}" : "0:00";
        var name = known?.Name ?? disguise.From switch { Origin.Surprise => "Surprise", Origin.Coin => disguise.CoinFace, Origin.Copy => "Copie", _ => "Skin" };
        var line = ImGui.GetTextLineHeight();
        var button = new Vector2(ImGui.CalcTextSize("Supprimer").X + 20 * scale, ImGui.GetFrameHeight());
        var stop = from.X + wide - 10 * scale - button.X;
        var time = stop - 14 * scale - ImGui.CalcTextSize(clock).X;
        var text = new Vector2(at.X + side + 10 * scale, MathF.Round(from.Y + (high - 2 * line) / 2));
        draw.PushClipRect(text, new Vector2(time - 8 * scale, from.Y + high), true);
        draw.AddText(text, ImGui.GetColorU32(Ui.Cream), name);
        draw.AddText(text + new Vector2(0, line), ImGui.GetColorU32(Ui.Muted), left > TimeSpan.Zero ? "Retour à ton skin après" : "Retour à ton skin dès que possible");
        draw.PopClipRect();
        draw.AddText(new Vector2(time, MathF.Round(from.Y + (high - line) / 2)), ImGui.GetColorU32(Ui.Gold), clock);

        ImGui.SetCursorScreenPos(new Vector2(stop, MathF.Round(from.Y + (high - button.Y) / 2)));
        // Le même rouge que « Reset ».
        var red = new Vector4(0.82f, 0.2f, 0.22f, 1);
        ImGui.PushStyleColor(ImGuiCol.Button, red with { W = 0.85f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, red);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, red with { W = 0.7f });
        ImGui.PushStyleColor(ImGuiCol.Text, Vector4.One);
        var remove = ImGui.Button("Supprimer", button);
        ImGui.PopStyleColor(4);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(disguise.Blocked(loan.Back?.Look) ?? "Retirer cette apparence et remettre ton skin d'avant tout de suite");
        if (remove) Plugin.Framework.RunOnFrameworkThread(disguise.GiveBack);
        ImGui.SetCursorScreenPos(from);
        ImGui.Dummy(new Vector2(wide, high));
    }

    // Chapeau, visière et arme : changés tout de suite sur ce qui est porté.
    private void DrawHidden(float wide)
    {
        var own = disguise.OwnHidden;
        var now = disguise.Wanted;
        var worn = now?.Outfit;
        var gap = MathF.Round(8 * ImGuiHelpers.GlobalScale);
        var each = MathF.Floor((wide - 2 * gap) / 3);
        ImGui.Dummy(new Vector2(0, MathF.Round(2 * ImGuiHelpers.GlobalScale)));
        var (hat, visor, arm) = (worn?.HatHidden ?? own.Hat, worn?.VisorUp ?? own.Visor, worn?.ArmHidden ?? own.Arm);
        if (Window.Lit("chapeau", hat, "Masquer le chapeau", "Montrer le chapeau", each, where: string.Empty)) Change(o => o.HatHidden = !hat == own.Hat ? null : !hat);
        ImGui.SameLine(0, gap);
        if (Window.Lit("visiere", visor, "Baisser la visière", "Lever la visière", each, "\nSeules certaines coiffes ont une visière.", string.Empty)) Change(o => o.VisorUp = !visor == own.Visor ? null : !visor);
        ImGui.SameLine(0, gap);
        if (Window.Lit("arme", arm, "Cacher l'arme", "Montrer l'arme", each, "\nSeulement quand elle est rangée : dégainée, elle se voit toujours.", string.Empty)) Change(o => o.ArmHidden = !arm == own.Arm ? null : !arm);

        void Change(Action<Outfit> set)
        {
            if ((now?.Look ?? disguise.OwnLook) is not { } look || disguise.Blocked(now?.Look) != null) return;
            var outfit = worn?.Copy() ?? new Outfit();
            set(outfit);
            var next = new Skin(look, outfit, now?.Voice ?? 0);
            if (next.Voice == 0 && outfit.IsEmpty() && look.Equals(disguise.OwnLook)) next = null;
            window.FollowAuto(now, next);
            if (lent is { } still && ReferenceEquals(still.Skin, now)) lent = still with { Skin = next };
            Plugin.Framework.RunOnFrameworkThread(() => disguise.Adjust(next));
        }
    }

    // Une partie verrouillée ne change plus, sauf avec la surprise et la pièce. En fermer un cadenas garde ce qui est porté.
    private void DrawLocks(float wide)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var locks = disguise.Locks;
        var (look, outfit, arms) = (locks?.Look == true, locks?.Outfit == true, locks?.Arms == true);
        var all = look && outfit && arms;
        var gap = MathF.Round(8 * scale);
        var each = MathF.Floor((wide - 3 * gap) / 4);
        ImGui.TextColored(Ui.TitleInk, "Verrouiller");
        ImGui.SameLine();
        ImGui.TextColored(Ui.Muted, "ne change plus, sauf Surprise et Pièce");
        if (Padlock("Personnage", look, "ta race, ton visage, ta coiffure et ta voix")) disguise.Lock(true, false, false, !look);
        ImGui.SameLine(0, gap);
        if (Padlock("Tenue", outfit, "tes vêtements")) disguise.Lock(false, true, false, !outfit);
        ImGui.SameLine(0, gap);
        if (Padlock("Arme", arms, "l'arme de chaque job")) disguise.Lock(false, false, true, !arms);
        ImGui.SameLine(0, gap);
        if (Padlock("Tout", all, "ton personnage, ta tenue et ton arme")) disguise.Lock(true, true, true, !all);

        bool Padlock(string name, bool on, string what)
        {
            var ink = ImGui.GetColorU32(on ? Ui.Gold : Ui.Cream);
            if (on)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Lerp(Ui.Night(0.065f), Ui.Gold, 0.18f) with { W = 0.92f });
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(Ui.Night(0.065f), Ui.Gold, 0.3f) with { W = 1 });
                ImGui.PushStyleColor(ImGuiCol.Border, Ui.Gold);
                ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
            }

            var pressed = ImGui.Button("##verrou" + name, new Vector2(each, 0));
            if (on)
            {
                ImGui.PopStyleVar();
                ImGui.PopStyleColor(3);
            }

            var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            var text = ImGui.CalcTextSize(name);
            var left = MathF.Round(from.X + (each - text.X - 24 * scale) / 2);
            DrawPadlock(new Vector2(left + 8 * scale, MathF.Round((from.Y + to.Y) / 2)), scale, ink, !on);
            ImGui.GetWindowDrawList().AddText(new Vector2(left + 24 * scale, MathF.Round(from.Y + (to.Y - from.Y - text.Y) / 2)), ink, name);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(on ? $"Verrouillé : {what}.\nClique pour ouvrir." : $"Garde {what}, comme maintenant.\nNi un skin, ni une copie, ni la Garde-Robe, ni un changement automatique n'y touche.\nLa surprise et la pièce, si : à la fin, ce qui est verrouillé revient.");
            return pressed;
        }
    }

    // Dessiné : la police n'a pas de cadenas. center : son milieu ; environ 13 points sur 17.
    private static void DrawPadlock(Vector2 center, float size, uint ink, bool open)
    {
        var draw = ImGui.GetWindowDrawList();
        var top = center + new Vector2(0, -1) * size;
        draw.AddRectFilled(top + new Vector2(-6, 0) * size, top + new Vector2(6, 9) * size, ink, 2 * size);
        var ring = top + new Vector2(open ? 5.5f : 0, -3.5f) * size; // ouvert : l'anse se décale, un pied en l'air
        draw.PathLineTo(ring + new Vector2(-3.5f, 4) * size);
        draw.PathArcTo(ring, 3.5f * size, MathF.PI, MathF.Tau, 12);
        draw.PathLineTo(ring + new Vector2(3.5f, open ? 1.5f : 4) * size);
        draw.PathStroke(ink, ImDrawFlags.None, 1.8f * size);
    }

    // Coin d'une case portée et verrouillée.
    private static void Sealed(Vector2 corner)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = corner + new Vector2(-9, 9) * scale; // dans la case : rien ne la coupe
        ImGui.GetWindowDrawList().AddCircleFilled(at, 11 * scale, ImGui.GetColorU32(Ui.Gold), 24);
        DrawPadlock(at, 0.75f * scale, ImGui.GetColorU32(Ui.Night(0.06f)), false);
    }

    private static readonly int[] Spans = { 5, 15, 30, 60, 0 };

    // Durée d'une partie, en minutes : un clic suffit. 0 : sans limite.
    private static void Duration(string label, int now, Action<int> set, string help)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushID(label + help);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, label);
        var size = new Vector2(MathF.Round(36 * scale), ImGui.GetFrameHeight());
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(2, ImGui.GetStyle().FramePadding.Y));
        for (var i = 0; i < Spans.Length; i++)
        {
            ImGui.SameLine(0, i == 0 ? 8 * scale : 2 * scale);
            var on = Spans[i] == now;
            if (on)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, Ui.Gold);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Ui.Gold);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, Ui.Gold);
                ImGui.PushStyleColor(ImGuiCol.Text, Ui.Night(0.06f));
            }

            var pressed = ImGui.Button(Spans[i] > 0 ? $"{Spans[i]}##{i}" : "##sanslimite", size);
            // Signe infini dessiné : la police ne l'a pas.
            if (Spans[i] == 0) TimerIcon.Endless(ImGui.GetWindowDrawList(), (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2, 0.95f * scale, ImGui.GetColorU32(on ? Ui.Night(0.06f) : Ui.Cream), false);
            if (on) ImGui.PopStyleColor(4);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip((Spans[i] > 0 ? $"{Spans[i]} minutes" : "Sans limite") + "\n" + help);
            if (pressed && !on) set(Spans[i]);
        }

        ImGui.PopStyleVar();
        ImGui.PopID();
    }

    private const string Ends = "\nCompte à partir du prochain clic.\nÀ la fin, ton skin d'avant revient tout seul, jamais en plein combat.";

    private readonly float[] cardHigh = new float[2]; // hauteur commune des deux cadres d'une rangée, mesurée à l'image d'avant

    // En bas, deux par rangée : copier la cible, la surprise, la Garde-Robe et la pièce. Seul sur sa rangée, un cadre prend toute la largeur.
    private void DrawCards(float wide)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(10, 8) * scale;
        var gap = MathF.Round(10 * scale);
        var from = ImGui.GetCursorScreenPos() + new Vector2(0, MathF.Round(4 * scale));
        var half = MathF.Floor((wide - gap) / 2);
        var cards = new List<Action<float>> { DrawCopy };
        if (config.ShowSurpriseButton) cards.Add(_ => DrawSurprise());
        if (config.ShowWardrobe) cards.Add(_ => DrawWardrobe());
        if (config.ShowCoinPanel) cards.Add(DrawCoin);
        var top = from.Y;
        for (var i = 0; i < cards.Count; i += 2)
        {
            var tall = 0f;
            var alone = i + 1 == cards.Count;
            Card(0, cards[i], alone ? wide : half);
            if (!alone) Card(1, cards[i + 1], half);
            cardHigh[i / 2] = tall;
            top += tall + gap;

            void Card(int side, Action<float> body, float each)
            {
                var corner = new Vector2(from.X + side * (half + gap), top);
                ImGui.SetCursorScreenPos(corner + pad);
                ImGui.BeginGroup();
                body(corner.X + each - pad.X);
                ImGui.EndGroup();
                tall = MathF.Max(tall, ImGui.GetItemRectMax().Y + pad.Y - top);
                ImGui.GetWindowDrawList().AddRect(corner, corner + new Vector2(each, MathF.Max(tall, cardHigh[i / 2])), ImGui.GetColorU32(Ui.Gold with { W = 0.45f }), 8 * scale, ImDrawFlags.None, MathF.Max(1, scale));
            }
        }

        ImGui.SetCursorScreenPos(from);
        ImGui.Dummy(new Vector2(wide, top - gap - from.Y));
    }

    private string? wardrobeRefused; // pourquoi le dernier tirage n'a rien donné, tant que la souris y reste
    private DateTime dressed;
    public float WardrobeLeft => MathF.Max(0, config.WardrobeWait - (float)(DateTime.UtcNow - dressed).TotalSeconds);

    // Une des tenues enregistrées, au hasard ; clic droit : ses réglages.
    private void DrawWardrobe()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var left = WardrobeLeft;
        var shut = disguise.Shut(Part.Outfit);
        var few = shut != null || config.Skins.Count(s => s.Part == Part.Outfit && Look.Check(s.Look)) < 2;
        ImGui.TextColored(Ui.TitleInk, "Garde-Robe");
        ImGui.TextColored(Ui.Muted, "Une de tes tenues au hasard");
        ImGui.BeginGroup();
        if (Plugin.Flower("cintre") is { } hanger)
        {
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(36 * scale);
            ImGui.Dummy(new Vector2(side, ImGui.GetFrameHeight()));
            var corner = new Vector2(at.X, MathF.Round(at.Y + (ImGui.GetFrameHeight() - side) / 2));
            ImGui.GetWindowDrawList().AddImage(hanger, corner, corner + new Vector2(side), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, few || left > 0 ? 0.4f : 1)));
            Recharge.Write(ImGui.GetWindowDrawList(), corner, side, left);
            ImGui.SameLine();
        }

        ImGui.BeginDisabled(few || left > 0);
        var pressed = Filled("Garde-Robe !");
        ImGui.EndDisabled();
        ImGui.EndGroup();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (pressed) wardrobeRefused = Wardrobe();
            ImGui.SetTooltip((wardrobeRefused ?? (shut ?? (few ? "Enregistre au moins deux tenues." : left > 0 ? "En recharge. " + Window.LeftWords(left) + "." : "Une autre de tes tenues enregistrées, mise tout de suite.\nTon personnage reste."))) + "\nClic droit : ses réglages");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right)) window.OpenSurprise();
        }
        else wardrobeRefused = null;

        Duration("Durée", config.WardrobeMinutes, v => { config.WardrobeMinutes = v; Plugin.PluginInterface.SavePluginConfig(config); }, "Pour la Garde-Robe. " + Ends);
    }

    // Jamais la tenue déjà portée. Rend la raison si c'est impossible.
    public string? Wardrobe()
    {
        if (WardrobeLeft is > 0 and var left) return "Garde-Robe en recharge. " + Window.LeftWords(left) + ".";
        if (disguise.Shut(Part.Outfit) is { } shut) return shut;
        if (disguise.OwnLook is not { Valid: true }) return "Personnage pas encore chargé.";
        var others = config.Skins.Where(s => s.Part == Part.Outfit && Look.Check(s.Look) && !Worn(s, Part.Outfit, false)).ToList();
        if (others.Count == 0) return "Aucune autre tenue enregistrée.";
        var chosen = others[Random.Shared.Next(others.Count)];
        if (disguise.Blocked(After(chosen, Part.Outfit)?.Look) is { } no) return no;
        Wear(chosen, Part.Outfit, config.WardrobeMinutes);
        dressed = DateTime.UtcNow;
        return null;
    }

    // Bouton plein, comme « Surprise ! ».
    private static bool Filled(string label, float wide = 0)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Ui.Gold with { W = 0.88f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Ui.Gold);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Ui.Gold with { W = 0.75f });
        ImGui.PushStyleColor(ImGuiCol.Text, Ui.Night(0.06f));
        var pressed = ImGui.Button(label, new Vector2(wide, 0));
        ImGui.PopStyleColor(4);
        return pressed;
    }

    private string? coinRefused; // pourquoi le dernier lancer n'a rien donné, tant que la souris y reste

    // Pièce aux mille facettes : l'apparence d'un PNJ, pour un temps ; clic droit : ses réglages.
    private void DrawCoin(float right)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var left = window.CoinLeft;
        ImGui.TextColored(Ui.TitleInk, Window.CoinTitle);
        ImGui.TextColored(Ui.Muted, $"Un PNJ pendant {(config.CoinMinutes == 60 ? "1 h" : config.CoinMinutes + " min")}");
        ImGui.BeginGroup();
        if (Plugin.Flower("piece") is { } coin)
        {
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(36 * scale);
            ImGui.Dummy(new Vector2(side, ImGui.GetFrameHeight()));
            var corner = new Vector2(at.X, MathF.Round(at.Y + (ImGui.GetFrameHeight() - side) / 2));
            ImGui.GetWindowDrawList().AddImage(coin, corner, corner + new Vector2(side), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, left > 0 ? 0.4f : 1)));
            Recharge.Write(ImGui.GetWindowDrawList(), corner, side, left);
            ImGui.SameLine();
        }

        ImGui.BeginDisabled(left > 0);
        var pressed = Filled("Lancer la pièce !");
        ImGui.EndDisabled();
        ImGui.EndGroup();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (pressed) coinRefused = window.TossCoin();
            ImGui.SetTooltip((coinRefused ?? (left > 0 ? "En recharge. " + Window.LeftWords(left) + "." : "Un PNJ au hasard, mis tout de suite.")) + "\nClic droit : ses réglages");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right)) window.OpenCoin();
        }
        else coinRefused = null;

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Ui.Muted, "Parmi");
        for (var i = 0; i < Window.CoinFrom.Length; i++)
        {
            ImGui.SameLine(0, (i == 0 ? 8 : 4) * scale);
            var on = config.CoinMine == (i == 1);
            var name = i == 0 ? "Jeu" : Window.CoinFrom[i];
            var click = on ? Filled(name) : ImGui.Button(name);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(Window.CoinFrom[i]);
            if (!click || on) continue;
            config.CoinMine = i == 1;
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        // Les siens sont déjà enregistrés.
        if (!config.CoinMine && Switch("Enregistrement automatique", config.CoinKeep, "Chaque PNJ donné par la pièce va tout seul dans ta liste « PNJ »,\navec toutes ses tenues."))
        {
            config.CoinKeep = !config.CoinKeep;
            if (config.CoinKeep && window.ToKeep != null) window.KeepStar(); // celui qu'on porte aussi
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        if (window.ToKeep is { } face)
        {
            if (Filled($"Enregistrer « {(face.Length > 16 ? face[..15].Trim() + "…" : face)} »###enregistrerpnj", right - ImGui.GetCursorScreenPos().X)) window.KeepStar();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Range {face} dans ta liste « PNJ », avec toutes ses tenues\net leur extension (ARR, HW, SB…).");
        }
    }

    // Un interrupteur et son nom, qui se cliquent ensemble. Vrai au clic.
    private static bool Switch(string label, bool on, string help)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var from = ImGui.GetCursorScreenPos();
        var size = new Vector2(MathF.Round(40 * scale), MathF.Round(22 * scale));
        var high = ImGui.GetFrameHeight();
        var pressed = ImGui.InvisibleButton("##" + label, new Vector2(size.X + 6 * scale + ImGui.CalcTextSize(label).X, high));
        if (pressed) on = !on;
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(help);
        }

        var draw = ImGui.GetWindowDrawList();
        var track = new Vector2(from.X, MathF.Round(from.Y + (high - size.Y) / 2));
        var radius = size.Y / 2;
        draw.AddRectFilled(track, track + size, ImGui.GetColorU32(on ? Ui.Gold : Ui.Night(0.25f)), radius);
        draw.AddCircleFilled(new Vector2(on ? track.X + size.X - radius : track.X + radius, track.Y + radius), radius - 3 * scale, ImGui.GetColorU32(on ? Ui.Night(0.06f) : Ui.Cream), 20);
        draw.AddText(new Vector2(from.X + size.X + 6 * scale, MathF.Round(from.Y + (high - ImGui.GetTextLineHeight()) / 2)), ImGui.GetColorU32(on ? Ui.Gold : Ui.Muted), label);
        return pressed;
    }

    // Un look au hasard, mis tout de suite ; clic droit : ce qui est mélangé.
    private void DrawSurprise()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var nothing = config.SurpriseMix == Blend.None;
        var left = window.SurpriseLeft;
        ImGui.TextColored(Ui.TitleInk, "Surprise");
        ImGui.TextColored(Ui.Muted, "Un look au hasard");
        ImGui.BeginGroup();
        if (Plugin.Flower("de") is { } die)
        {
            var at = ImGui.GetCursorScreenPos();
            var side = MathF.Round(36 * scale);
            ImGui.Dummy(new Vector2(side, ImGui.GetFrameHeight()));
            var corner = new Vector2(at.X, MathF.Round(at.Y + (ImGui.GetFrameHeight() - side) / 2));
            ImGui.GetWindowDrawList().AddImage(die, corner, corner + new Vector2(side), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, nothing || left > 0 ? 0.4f : 1)));
            Recharge.Write(ImGui.GetWindowDrawList(), corner, side, left);
            ImGui.SameLine();
        }

        ImGui.BeginDisabled(nothing || left > 0);
        ImGui.PushStyleColor(ImGuiCol.Button, Ui.Gold with { W = 0.88f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Ui.Gold);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Ui.Gold with { W = 0.75f });
        ImGui.PushStyleColor(ImGuiCol.Text, Ui.Night(0.06f));
        var pressed = ImGui.Button("Surprise !##mettre");
        ImGui.PopStyleColor(4);
        ImGui.EndDisabled();
        ImGui.EndGroup();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (pressed) refused = window.SurpriseNow(true);
            ImGui.SetTooltip((refused ?? (nothing ? "Rien à mélanger pour l'instant." : left > 0 ? "En recharge. " + Window.LeftWords(left) + "." : "Un look au hasard, mis tout de suite.")) + "\nClic droit : choisir ce qui est mélangé");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right)) window.OpenSurprise();
        }
        else refused = null;

        ImGui.SameLine(0, 12 * scale);
        if (Switch("Chaos", config.SurpriseChaos, "Chaque pièce et chaque teinture est tirée à part :\nni tenue, ni couleurs assorties.\nCompte aussi pour la roulette."))
        {
            config.SurpriseChaos = !config.SurpriseChaos;
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        Duration("Durée", config.SurpriseMinutes, v => { config.SurpriseMinutes = v; Plugin.PluginInterface.SavePluginConfig(config); }, "Pour la surprise et la roulette. " + Ends);
    }

    private (SavedSkin Look, Part Part, DateTime At)? copied; // dernière copie, tant qu'elle est portée
    private Skin? copiedAs; // telle qu'elle est portée, avec ce qui est verrouillé
    private static readonly string[] Copies = { "Skin", "Personnage", "Tenue" }; // dans l'ordre de Part

    // Sous les cases : prendre l'apparence du joueur ou du PNJ ciblé. La copie se met tout de suite ; elle n'est rangée dans les listes que sur demande.
    private void DrawCopy(float right)
    {
        var target = Plugin.Targets.Target;
        var refusal = target is null or Dalamud.Game.ClientState.Objects.Types.ICharacter ? Window.Uncopiable(target?.Address ?? 0) : "Seuls les joueurs et les PNJ peuvent être copiés.";
        var name = target?.Name.TextValue ?? string.Empty;

        ImGui.TextColored(Ui.TitleInk, "Copier la cible");
        var at = ImGui.GetCursorScreenPos();
        ImGui.PushClipRect(at, new Vector2(right, at.Y + ImGui.GetTextLineHeightWithSpacing()), true);
        ImGui.TextColored(refusal == null ? Ui.Cream : Ui.Muted, refusal == null ? name : target == null ? "Aucune cible" : "Cible impossible à copier");
        ImGui.PopClipRect();

        var npc = refusal == null && Window.IsNpc(target!.Address);
        var reason = refusal ?? (window.Book == null ? "Liste des objets en préparation…" : disguise.Blocked(disguise.Wanted?.Look));
        for (var i = 0; i < Copies.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var part = (Part)i;
            var no = reason ?? (npc && part != Part.Both ? "Un PNJ se copie en entier : choisis « Skin »." : disguise.Shut(part, npc));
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
        Duration("Durée", config.CopyMinutes, v => { config.CopyMinutes = v; Plugin.PluginInterface.SavePluginConfig(config); }, "Pour les copies. " + Ends);
        DrawCopied(right);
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
        copiedAs = next;
        lent = (next, name, null, 0);
        var minutes = config.CopyMinutes;
        Plugin.Framework.RunOnFrameworkThread(() => { if (minutes > 0) disguise.Lend(next, minutes); else disguise.Set(next, Change.Copy, from: Origin.Copy); });
    }

    private (string Why, DateTime At)? refusedCopy; // pourquoi la dernière copie n'a pas pu se mettre

    // Après une copie : de quoi l'enregistrer.
    private void DrawCopied(float right)
    {
        if (refusedCopy is { } no)
        {
            if ((DateTime.UtcNow - no.At).TotalSeconds < 5) Wrapped(no.Why);
            else refusedCopy = null;
        }

        if (copied is not { } last) return;
        // Une autre apparence a été mise depuis : plus rien à enregistrer.
        if ((DateTime.UtcNow - last.At).TotalSeconds > 1 && !Worn(last.Look, last.Part, false) && (copiedAs == null || !ReferenceEquals(copiedAs, disguise.Wanted))) { copied = null; return; }
        var called = last.Look.Name;
        var pressed = Ui.GoldButton($"Enregistrer « {(called.Length > 13 ? called[..12].Trim() + "…" : called)} »###enregistrercopie");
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
        const string arms = "Armes";
        if ((config.PanelArms ? Ui.GoldButton(arms) : ImGui.Button(arms)) && !config.PanelArms)
        {
            config.PanelArms = true;
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Tes armes favorites, pour le job en cours");
        // Les PNJ enregistrés ont leur liste, après les armes.
        ImGui.SameLine();
        var npcs = !config.PanelArms && config.PanelList == Part.Npc;
        if ((npcs ? Ui.GoldButton("PNJ") : ImGui.Button("PNJ")) && !npcs)
        {
            (config.PanelList, config.PanelArms) = (Part.Npc, false);
            Plugin.PluginInterface.SavePluginConfig(config);
        }

        if (config.PanelArms) Duration("Durée des armes", config.ArmMinutes, v => { config.ArmMinutes = v; Plugin.PluginInterface.SavePluginConfig(config); }, "Pour les armes. " + Ends);
        else
        {
            var list = config.PanelList;
            var name = list switch { Part.Look => "personnages", Part.Outfit => "tenues", Part.Npc => "PNJ", _ => "skins" };
            Duration("Durée des " + name, config.ListMinutes.GetValueOrDefault(list), v => { config.ListMinutes[list] = v; Plugin.PluginInterface.SavePluginConfig(config); }, $"Pour les {name}. " + Ends);
        }

        ImGui.SameLine();
        ImGui.TextColored(Ui.Muted, "min");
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
        var shut = disguise.Locks?.Arms == true ? "Arme verrouillée : ouvre son cadenas pour en changer." : null;
        var blocked = shut ?? disguise.Blocked(now?.Look);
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
                draw.AddImageRounded(image, from + new Vector2(2 * scale), to - new Vector2(2 * scale), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null && !(on && shut != null) ? 0.4f : hot || on ? 1f : 0.85f)), 5 * scale);
            if (on) draw.AddRect(from, to, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);
            if (on && shut != null) Sealed(new Vector2(to.X, from.Y));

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
            // Avec une durée. Déjà portée sans limite : à la fin, la vraie arme revient.
            var minutes = gear == null || next == null ? 0 : config.ArmMinutes;
            var home = on && disguise.Loan == null;
            Skin? after = null;
            if (home)
            {
                var bare = outfit.Copy();
                bare.Weapons.Remove(real.Category);
                after = new Skin(look, bare, now?.Voice ?? 0);
                if (after.Voice == 0 && bare.IsEmpty() && look.Equals(disguise.OwnLook)) after = null;
            }

            lent = disguise.Loan is { } loan && loan.Kind != Change.Arm && lent is { } still && ReferenceEquals(still.Skin, now) ? still with { Skin = next } : (next, name, null, (gear ?? real).Icon);
            Plugin.Framework.RunOnFrameworkThread(() => { if (minutes > 0) disguise.Lend(next, minutes, Change.Arm, Origin.Skin, home, after); else disguise.Set(next, Change.Arm); });
        }

        ImGui.PopID();
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(Math.Min(tiles.Count, Columns) * (cell.X + gap) - gap, (tiles.Count + Columns - 1) / Columns * (cell.Y + gap) - gap));
        if (tiles.Count == 1) ImGui.TextDisabled("Aucune favorite : clique sur l'étoile d'une arme, dans la page « Armes ».");
    }

    private static readonly string[] Lists = { "Skins", "Personnages", "Tenues" }; // dans l'ordre de Part

    // Ce que donnerait un clic dans une liste. saved null : la première case, son propre personnage. Ce qui est verrouillé reste.
    private Skin? After(SavedSkin? saved, Part part) => disguise.Held(Plain(saved, part));

    private Skin? Plain(SavedSkin? saved, Part part)
    {
        var whole = part is Part.Both or Part.Npc;
        if (saved == null && whole) return null;
        if (!whole && disguise.OwnLook == null) return null;
        var now = disguise.Wanted ?? (whole ? null : new Skin(disguise.OwnLook!, new Outfit(), 0));
        // Un PNJ se porte en entier : prendre un autre personnage ou une autre tenue le quitte, sans mélange.
        if (part == Part.Look && now!.Outfit.Npc) now = now with { Outfit = new Outfit().Over(Outfit.ArmsOf(now.Outfit)) };
        if (part == Part.Outfit && (now!.Outfit.Npc || now.Look.Npc)) now = now with { Look = disguise.OwnLook!, Voice = 0 };
        var next = part switch
        {
            Part.Look => now! with { Look = saved == null ? disguise.OwnLook! : new Look(saved.Look), Voice = saved?.Voice ?? 0 },
            Part.Outfit => now! with { Outfit = saved?.Outfit.Over(Outfit.ArmsOf(disguise.Wanted?.Outfit)) ?? new Outfit() },
            _ => new Skin(new Look(saved!.Look), saved.Outfit.Over(Outfit.ArmsOf(disguise.Wanted?.Outfit)), saved.Voice),
        };
        return next.Voice == 0 && next.Outfit.IsEmpty() && next.Look.Equals(disguise.OwnLook) ? null : next; // plus rien de changé
    }

    private readonly Dictionary<Part, SavedSkin?> clicked = new(); // dernière case cliquée de chaque liste

    // Ce que cette case remet est ce qui est porté. saved null : la première case.
    // weapons faux : même si l'arme, le chapeau ou la visière ont été changés depuis.
    private bool Worn(SavedSkin? saved, Part part, bool weapons = true)
    {
        var now = disguise.Wanted;
        return saved == null
            ? now == null || part == Part.Outfit && now.Outfit.IsEmpty() || part == Part.Look && now.Voice == 0 && now.Look.Equals(disguise.OwnLook)
                || !weapons && part != Part.Look && now.Outfit.Same(new Outfit(), false, false) && (part == Part.Outfit || now.Voice == 0 && now.Look.Equals(disguise.OwnLook))
            : now != null && (part == Part.Outfit || now.Voice == saved.Voice && now.Look.Equals(new Look(saved.Look))) && (part == Part.Look || now.Outfit.Same(saved.Outfit.Over(Outfit.ArmsOf(now.Outfit)), weapons, weapons));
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
            var shut = disguise.Shut(saved == null && part == Part.Npc ? Part.Both : part);
            var blocked = shut ?? disguise.Blocked(part == Part.Outfit ? now?.Look : saved == null ? null : new Look(saved.Look));
            var at = start + new Vector2(i % Columns * (cell.X + gap), i / Columns * (cell.Y + gap));
            ImGui.SetCursorScreenPos(at);
            var pressed = ImGui.InvisibleButton("##skin" + i, cell);
            var hot = ImGui.IsItemHovered();
            var on = i == lit;
            var forms = people != null && i > 0 && people[i - 1].Count > 1 ? people[i - 1] : null; // plusieurs tenues : un menu
            var from = at + new Vector2(MathF.Round((cell.X - side) / 2), 0);
            var to = from + new Vector2(side);
            var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, blocked != null && !(on && shut != null) ? 0.4f : hot || on ? 1f : 0.85f));
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Ui.Night(hot ? 0.22f : 0.12f)), 6 * scale);
            // « Moi » : la photo de ta vraie tête ; la fleur tant qu'elle n'est pas prise.
            var mine = part == Part.Look ? window.MyFace : window.Me; // un modèle se montre sans coiffe
            var image = saved != null ? window.Thumb(saved) : part == Part.Outfit ? Icon(ItemBook.EmptyIcons[1]) : mine != null ? window.Thumb(mine) : null;
            if (image is { } face) draw.AddImageRounded(face, from + new Vector2(2 * scale), to - new Vector2(2 * scale), Vector2.Zero, Vector2.One, tint, 5 * scale);
            else if (saved == null && part != Part.Outfit && mine == null && Plugin.Flower("fleur") is { } flower) draw.AddImage(flower, from, to, Vector2.Zero, Vector2.One, tint);
            if (on) draw.AddRect(from, to, ImGui.GetColorU32(Ui.Gold), 6 * scale, ImDrawFlags.None, 2.5f * scale);
            if (on && shut != null) Sealed(new Vector2(to.X, from.Y));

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
        var blocked = disguise.Shut(Part.Npc) ?? disguise.Blocked(new Look(form.Look));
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
    private void Wear(SavedSkin? saved, Part part, int? span = null)
    {
        var home = part is Part.Both or Part.Npc && disguise.Loan == null && Worn(saved, part); // déjà porté sans limite : à la fin, le vrai personnage
        clicked[part] = saved;
        // Un skin allume aussi son personnage et sa tenue dans leurs listes.
        if (part == Part.Both)
            foreach (var half in new[] { Part.Look, Part.Outfit }) clicked[half] = saved == null ? null : config.Skins.Find(s => s.Part == half && s.With(saved));
        var next = After(saved, part);
        window.Follow(next);
        var change = part switch { Part.Look => Change.Look, Part.Outfit => Change.Outfit, _ => Change.Skin };
        var minutes = saved == null || next == null ? 0 : span ?? config.ListMinutes.GetValueOrDefault(part);
        lent = (next, saved?.Name ?? string.Empty, saved, 0);
        Plugin.Framework.RunOnFrameworkThread(() => { if (minutes > 0) disguise.Lend(next, minutes, change, Origin.Skin, home); else disguise.Set(next, change); });
    }

    internal static ImTextureID? Icon(uint icon) => Plugin.Textures.TryGetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon), out var texture) ? texture.GetWrapOrDefault()?.Handle : null;
}
