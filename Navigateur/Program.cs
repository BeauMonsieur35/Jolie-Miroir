using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JolieMiroir.Navigateur;

// Fenêtre de navigation de Jolie-Miroir. Arguments : dossier de son profil, numéro du processus du jeu.
// Elle ne lit une page que quand elle est affichée, et n'envoie la tenue au plugin qu'au clic sur « Importer », en bas ou sur une case de la liste.
internal static class Program
{
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[1], out var game)) return;
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.Run(new Browser(args[0], game));
    }
}

internal sealed class Browser : Form
{
    private const string Host = "ffxiv.eorzeacollection.com", Home = "https://ffxiv.eorzeacollection.com/glamours";

    // Nom, emplacement et teintures de chaque pièce de la page ; rien si ce n'est pas un glamour.
    private const string Reader = """
        (() => {
          const clean = e => e ? e.textContent.replace(/⬤/g, '').replace(/\s+/g, ' ').trim() : '';
          const pieces = [...document.querySelectorAll('.list.box')].map(box => ({
            slot: clean(box.querySelector('.gear-icon-box-slot-name')),
            name: clean(box.querySelector('.list-item-title')),
            dyes: [...box.querySelectorAll('.list-item-description .tag')].map(clean).filter(d => d)
          })).filter(p => p.slot && p.name);
          return { title: document.title.split(' | ')[0].trim(), pieces };
        })()
        """;

    // Pubs coupées : leur emplacement vide s'efface, et le titre de la liste remonte sous le menu. Posé avant l'affichage : rien ne saute.
    private const string Tidy = """
        if (location.hostname === 'ffxiv.eorzeacollection.com') {
          const style = new CSSStyleSheet();
          style.replaceSync('.c-publicity { display: none !important; } .b-title { margin-top: 0 !important; }');
          document.adoptedStyleSheets = [...document.adoptedStyleSheets, style];
        }
        """;
    // Un bouton sur chaque case de la liste. Il ouvre la page du glamour comme un clic sur la case, avec Mark au bout de l'adresse :
    // une fois la page affichée et lue, on revient à la liste (voir Hurry).
    private const string Mark = "#jolie-importer";
    private const string Buttons = """
        if (location.hostname === 'ffxiv.eorzeacollection.com' && window === top) {
          const style = new CSSStyleSheet();
          style.replaceSync(`
            .jolie-importer { position: absolute; right: 8px; bottom: 40px; z-index: 30; padding: 7px 12px; border: 0; border-radius: 6px; cursor: pointer;
              background: #8fa8d8; color: #06060c; font: 600 14px/1.1 sans-serif; box-shadow: 0 2px 8px #000a; }
            .jolie-importer:hover { background: #b7c9ee; }
            .jolie-importer.fait { background: #3aa864; color: #fff; }
            .c-glamour-grid-item { position: relative; }
            .c-glamour-grid-item:has(.jolie-importer) .c-glamour-grid-item-content { padding-bottom: 78px; }`);
          document.adoptedStyleSheets = [...document.adoptedStyleSheets, style];
          const done = () => { try { return JSON.parse(sessionStorage.getItem('jolie-importees')) || []; } catch { return []; } };
          const paint = (button, path) => {
            const ready = done().includes(path);
            button.classList.toggle('fait', ready);
            button.textContent = ready ? '✓ Importée' : '＋ Importer';
          };
          const dress = all => {
            for (const card of document.querySelectorAll('.c-glamour-grid-item')) {
              const link = card.querySelector('a.c-glamour-grid-item-link[href*="/glamour/"]');
              if (!link) continue;
              const path = new URL(link.href).pathname;
              let button = card.querySelector(':scope > .jolie-importer');
              if (button && button.dataset.path === path && !all) continue;
              if (!button) {
                button = document.createElement('button');
                button.type = 'button';
                button.className = 'jolie-importer';
                button.title = 'Importer cette tenue dans Jolie-Miroir';
                button.addEventListener('click', e => {
                  e.preventDefault();
                  e.stopPropagation();
                  button.textContent = 'Import…';
                  location.href = button.dataset.path + '#jolie-importer';
                });
                card.append(button);
              }
              button.dataset.path = path;
              paint(button, path);
            }
          };
          let soon = 0;
          new MutationObserver(() => { soon ||= setTimeout(() => { soon = 0; dress(false); }, 100); }).observe(document, { childList: true, subtree: true });
          addEventListener('pageshow', () => dress(true)); // de retour sur la liste
        }
        """;
    private (string Path, DateTime Since, string? Read)? hurry; // demandé depuis une case : sa page, et ce qui y a été lu en dernier
    private string? tidy; // numéro de ce script tant qu'il est en place

    private static readonly Color Night = Color.FromArgb(6, 6, 12), Raised = Color.FromArgb(35, 38, 54), Field = Color.FromArgb(23, 26, 38);
    private static readonly Color Strip = Color.FromArgb(0x8F, 0xA8, 0xD8), Cream = Color.FromArgb(0xF6, 0xEE, 0xD4), Muted = Color.FromArgb(0x90, 0x92, 0xAB);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    private readonly string profile;
    private readonly int game;
    private readonly WebView2 web = new();
    private readonly PrivateFontCollection fonts = new();
    private readonly Font text, title;
    private readonly Image icon;
    private readonly Pill back, next, again, home, ads, close, import;
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 700 };
    private readonly StreamWriter output = new(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    private string status = "Chargement…", address = Home;
    private string? found;
    private bool withAds; // réglage gardé dans le dossier du profil
    private string going = Host; // site de la page en cours
    private bool reading, above;
    private DateTime sent;

    // Sans pubs, une page du site ne charge que ce dont elle a besoin. Ailleurs (connexion par un autre site), rien n'est coupé.
    private static readonly string[] Needed = { "eorzeacollection.com", "cloudflare.com", "finalfantasyxiv.com", "fonts.googleapis.com", "fonts.gstatic.com", "cdn.jsdelivr.net" };
    private string AdsFile => Path.Combine(profile, "pubs.txt");
    private string AdsWords => withAds ? "Pubs : oui" : "Pubs : non";
    private static bool Within(string host, string site) => host == site || host.EndsWith("." + site, StringComparison.OrdinalIgnoreCase);

    private bool Unwanted(string address) => !withAds && Within(going, "eorzeacollection.com") && Uri.TryCreate(address, UriKind.Absolute, out var to)
        && (to.Scheme == Uri.UriSchemeHttp || to.Scheme == Uri.UriSchemeHttps) && !Array.Exists(Needed, site => Within(to.Host, site));

    private Task arranging = Task.CompletedTask;

    private async Task Arrange(CoreWebView2 core)
    {
        if (tidy != null) core.RemoveScriptToExecuteOnDocumentCreated(tidy);
        tidy = null;
        await arranging; // les boutons d'abord
        if (!withAds) tidy = await core.AddScriptToExecuteOnDocumentCreatedAsync(Tidy);
    }

    private async void ToggleAds()
    {
        withAds = !withAds;
        ads.Text = AdsWords;
        ads.Invalidate();
        try
        {
            Directory.CreateDirectory(profile);
            if (withAds) File.WriteAllText(AdsFile, string.Empty);
            else File.Delete(AdsFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // le réglage vaut alors pour cette fois

        if (web.CoreWebView2 is not { } core) return;
        ads.Enabled = false; // un clic à la fois
        try
        {
            await Arrange(core);
            core.Reload();
        }
        catch (Exception e) when (e is InvalidOperationException or COMException) { } // fenêtre en train de se fermer
        finally { ads.Enabled = true; }
    }

    private int S(float points) => (int)Math.Round(points * DeviceDpi / 96f);

    public Browser(string profile, int game)
    {
        (this.profile, this.game) = (profile, game);
        Text = "Jolie-Miroir : trouver une tenue";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Night;
        DoubleBuffered = ResizeRedraw = true;
        LoadFont("Barlow-Medium.ttf");
        LoadFont("Urbanist-ExtraBold.ttf");
        text = new Font(Family("Barlow"), S(16), FontStyle.Regular, GraphicsUnit.Pixel);
        title = new Font(Family("Urbanist"), S(19), fonts.Families.Length > 1 && !Family("Urbanist").IsStyleAvailable(FontStyle.Regular) ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        icon = Image.FromStream(Open("icon.png"));
        using (var small = new Bitmap(icon, 32, 32)) Icon = Icon.FromHandle(small.GetHicon());

        back = Button("←", () => { if (web.CoreWebView2?.CanGoBack == true) web.CoreWebView2.GoBack(); });
        next = Button("→", () => { if (web.CoreWebView2?.CanGoForward == true) web.CoreWebView2.GoForward(); });
        again = Button("Recharger", () => web.CoreWebView2?.Reload());
        home = Button("Accueil", () => web.CoreWebView2?.Navigate(Home));
        withAds = File.Exists(AdsFile);
        ads = Button(AdsWords, ToggleAds);
        close = Button("×", Close);
        import = Button("Importer dans Jolie-Miroir", Send);
        import.Main = true;
        import.Enabled = false;
        Controls.Add(web);
        var screen = Screen.PrimaryScreen.WorkingArea;
        MinimumSize = new Size(S(620), S(420));
        Size = new Size(Math.Min(S(1585), screen.Width * 9 / 10), Math.Min(S(1080), screen.Height * 9 / 10));
        clock.Tick += (_, _) => { Follow(); Look(); };
        Shown += (_, _) => Start();
        Listen();

        Pill Button(string label, Action action)
        {
            var made = new Pill(label, text, Raised, Strip, Cream, Night);
            made.Click += (_, _) => action();
            Controls.Add(made);
            return made;
        }
    }

    private static Stream Open(string name) => typeof(Browser).Assembly.GetManifestResourceStream(name)!;

    private void LoadFont(string name)
    {
        using var from = Open(name);
        var bytes = new byte[from.Length];
        var at = 0;
        while (at < bytes.Length) at += from.Read(bytes, at, bytes.Length - at);
        var memory = Marshal.AllocCoTaskMem(bytes.Length); // gardée : la police s'en sert jusqu'à la fin
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        fonts.AddMemoryFont(memory, bytes.Length);
    }

    private FontFamily Family(string start)
    {
        foreach (var one in fonts.Families) if (one.Name.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return one;
        return FontFamily.GenericSansSerif;
    }

    private async void Start()
    {
        var round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4); // coins arrondis de Windows 11
        clock.Start();
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, profile);
            await web.EnsureCoreWebView2Async(environment);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = core.Settings.AreHostObjectsAllowed = core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = core.Settings.IsGeneralAutofillEnabled = false;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            // Les liens du site s'ouvrent ici ; les autres, dans le navigateur habituel, et seulement si on a cliqué.
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!e.IsUserInitiated || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var to) || to.Scheme != Uri.UriSchemeHttps) return;
                if (to.Host == Host) core.Navigate(to.AbsoluteUri);
                else Process.Start(new ProcessStartInfo(to.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            };
            core.SourceChanged += (_, _) => { address = core.Source.Replace(Mark, string.Empty); Found(null, 0); };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) => { if (Unwanted(e.Request.Uri)) e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", string.Empty); };
            core.NavigationStarting += (_, e) =>
            {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var to))
                {
                    going = to.Host;
                    if (e.IsUserInitiated && to.Host == Host && to.Fragment == Mark && to.AbsolutePath.StartsWith("/glamour/")) hurry = (to.AbsolutePath, DateTime.UtcNow, null);
                    else if (hurry is { } wanted && (to.Host != Host || to.AbsolutePath != wanted.Path)) hurry = null; // parti ailleurs
                }

                clock.Interval = hurry == null ? 700 : 250;
                Say(hurry == null ? "Chargement…" : "Import…");
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.HttpStatusCode == 0 && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Say("La page ne s'ouvre pas. Vérifie ta connexion.");
                else if (!e.IsSuccess) Say("Le site vérifie ou refuse l'accès.");
                else if (hurry == null) Waiting();
            };
            arranging = core.AddScriptToExecuteOnDocumentCreatedAsync(Buttons);
            await Arrange(core);
            core.Navigate(Home);
        }
        catch (WebView2RuntimeNotFoundException) { Say("Il manque « WebView2 » de Microsoft Edge sur cet ordinateur."); }
        catch (Exception e) { Say("Navigateur impossible à ouvrir : " + e.Message); }
    }

    // Le plugin parle par l'entrée : « montre » la ramène devant ; fermée (jeu quitté ou plugin coupé), la fenêtre s'en va.
    private void Listen()
    {
        var thread = new Thread(() =>
        {
            try
            {
                using var input = new StreamReader(Console.OpenStandardInput());
                while (input.ReadLine() is { } line) if (line == "montre") Try(() => { if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); });
            }
            catch (IOException) { }

            Try(Close);
        }) { IsBackground = true };
        HandleCreated += (_, _) => { if (thread.ThreadState.HasFlag(System.Threading.ThreadState.Unstarted)) thread.Start(); };

        void Try(Action action)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { } // déjà fermée
        }
    }

    // Devant le jeu tant que c'est lui, ou elle, qui sert ; jamais devant une autre application.
    private void Follow()
    {
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var process);
        var own = process == game || process == Process.GetCurrentProcess().Id;
        if (own == above || front == IntPtr.Zero) return;
        above = own;
        const uint still = 0x1 | 0x2 | 0x10; // ni taille, ni place, ni activation
        SetWindowPos(Handle, own ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, still);
        if (!own) SetWindowPos(Handle, front, 0, 0, 0, 0, still);
    }

    private async void Look()
    {
        if (reading || web.CoreWebView2 is not { } core || !Uri.TryCreate(core.Source, UriKind.Absolute, out var at)) return;
        if (at.Host != Host || !at.AbsolutePath.StartsWith("/glamour/")) { Found(null, 0); return; }
        reading = true;
        try
        {
            var page = core.Source;
            var json = await core.ExecuteScriptAsync(Reader);
            var count = json.Split(new[] { "\"slot\":" }, StringSplitOptions.None).Length - 1;
            if (core.Source != page) return;
            Found(count > 0 ? json : null, count);
            await Hurry(core, at.AbsolutePath);
        }
        catch (Exception e) when (e is InvalidOperationException or COMException) { } // page en train de changer
        finally { reading = false; }
    }

    // Tenue demandée depuis une case : envoyée dès que la page ne change plus, puis retour à la liste.
    private async Task Hurry(CoreWebView2 core, string path)
    {
        if (hurry is not { } wanted || wanted.Path != path) return;
        if (found == null || found != wanted.Read)
        {
            hurry = wanted with { Read = found };
            if ((DateTime.UtcNow - wanted.Since).TotalSeconds < 25) return;
            (hurry, clock.Interval) = (null, 700);
            Say("Cette tenue ne se lit pas toute seule.");
            return;
        }

        (hurry, clock.Interval) = (null, 700);
        Send();
        // Le chemin a déjà servi d'adresse ; il est tout de même écrit comme un texte, jamais comme du code.
        var quoted = "decodeURIComponent('" + Uri.EscapeDataString(path).Replace("'", "%27") + "')";
        await core.ExecuteScriptAsync("(() => { let all = []; try { all = JSON.parse(sessionStorage.getItem('jolie-importees')) || []; } catch { } const path = " + quoted
            + "; if (!all.includes(path)) all.push(path); sessionStorage.setItem('jolie-importees', JSON.stringify(all.slice(-500))); })()");
        if (core.CanGoBack) core.GoBack();
    }

    private void Waiting()
    {
        if ((DateTime.UtcNow - sent).TotalSeconds > 3) Say("Clique sur « Importer » sur une case, ou ouvre un glamour.");
    }

    private void Found(string? json, int count)
    {
        if (json == null && found != null) Waiting();
        found = json;
        import.Enabled = json != null;
        if (json != null && hurry == null && (DateTime.UtcNow - sent).TotalSeconds > 3) Say(count > 1 ? $"Glamour reconnu : {count} pièces" : "Glamour reconnu : 1 pièce");
    }

    private void Send()
    {
        if (found == null) return;
        try { output.WriteLine(found); }
        catch (IOException) { Close(); return; }
        sent = DateTime.UtcNow;
        Say("Importée : elle est dans l'aperçu de Jolie-Miroir.");
    }

    private void Say(string words)
    {
        if (status == words) return;
        status = words;
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (import == null) return;
        var (edge, high, gap) = (S(14), S(34), S(7));
        var (top, x) = (S(54), edge);
        close.Bounds = new Rectangle(ClientSize.Width - edge - high, S(12), high, high);
        foreach (var (button, wide) in new[] { (back, 40), (next, 40), (again, 92) })
        {
            button.Bounds = new Rectangle(x, top, S(wide), high);
            x += S(wide) + gap;
        }

        ads.Bounds = new Rectangle(ClientSize.Width - edge - S(98), top, S(98), high);
        home.Bounds = new Rectangle(ads.Left - gap - S(78), top, S(78), high);
        import.Bounds = new Rectangle(ClientSize.Width - edge - S(224), ClientSize.Height - S(12) - high, S(224), high);
        var from = top + high + S(10);
        web.Bounds = new Rectangle(edge, from, ClientSize.Width - edge * 2, Math.Max(1, import.Top - S(10) - from));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var strip = new SolidBrush(Strip)) g.FillRectangle(strip, 0, 0, ClientSize.Width, S(3));
        g.DrawImage(icon, S(12), S(11), S(36), S(36));
        using var cream = new SolidBrush(Cream);
        using var muted = new SolidBrush(Muted);
        using var blue = new SolidBrush(Strip);
        using var line = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        const string name = "Trouver une tenue";
        g.DrawString(name, title, cream, new RectangleF(S(56), S(12), S(400), S(34)), line);
        g.DrawString("Expérimental", text, blue, new RectangleF(S(64) + g.MeasureString(name, title).Width, S(12), S(140), S(34)), line);
        var field = new Rectangle(again.Right + S(7), again.Top, home.Left - again.Right - S(14), again.Height);
        using (var shape = Pill.Round(field, S(6))) using (var fill = new SolidBrush(Field)) g.FillPath(fill, shape);
        g.DrawString(address.Replace("https://", string.Empty), text, muted, new RectangleF(field.X + S(8), field.Y, field.Width - S(16), field.Height), line);
        g.DrawString(status, text, cream, new RectangleF(S(14), import.Top, import.Left - S(28), import.Height), line);
    }

    // La fenêtre se déplace par le haut, et s'agrandit par ses bords.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.Y > S(52)) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84) return;
        var packed = m.LParam.ToInt64();
        var at = PointToClient(new Point((short)packed, (short)(packed >> 16)));
        var edge = S(7);
        var (left, right, top, bottom) = (at.X < edge, at.X >= ClientSize.Width - edge, at.Y < edge, at.Y >= ClientSize.Height - edge);
        var hit = top ? left ? 13 : right ? 14 : 12 : bottom ? left ? 16 : right ? 17 : 15 : left ? 10 : right ? 11 : 0;
        if (hit != 0) m.Result = new IntPtr(hit);
    }
}

// Bouton aux couleurs du plugin.
internal sealed class Pill : Control
{
    private readonly Color raised, strip, cream, night;
    private bool hot;
    public bool Main { get; set; }

    public Pill(string label, Font font, Color raised, Color strip, Color cream, Color night)
    {
        (Text, Font, this.raised, this.strip, this.cream, this.night) = (label, font, raised, strip, cream, night);
        DoubleBuffered = true;
        BackColor = night;
        Cursor = Cursors.Hand;
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        var lit = Main && Enabled;
        var back = lit ? strip : raised;
        if (hot && Enabled) back = ControlPaint.Light(back, 0.25f);
        using var shape = Round(ClientRectangle, Math.Max(4, Height / 6));
        using var fill = new SolidBrush(back);
        using var ink = new SolidBrush(lit ? night : Enabled ? cream : Color.FromArgb(110, cream));
        using var middle = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.FillPath(fill, shape);
        g.DrawString(Text, Font, ink, ClientRectangle, middle);
    }
}
