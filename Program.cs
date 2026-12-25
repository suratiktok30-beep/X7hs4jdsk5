using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Impulsum16;

static class Program { [STAThread] static void Main() { ApplicationConfiguration.Initialize(); Application.Run(new MainForm()); } }

record Club(string Persona, string Name, string Abbr, long Coins);

class MainForm : Form
{
    const string ManifestUrl = "https://zntfihdnyiftermwdxdk.supabase.co/storage/v1/object/public/updates/version.json";
    const string DiscordClientId = "1584485857602179175";
    const string SupabaseUrl = "https://zntfihdnyiftermwdxdk.supabase.co";
    const string SupabaseAnonKey = "sb_publishable_KMcwBUJIv-1GU2w4hXfDfA_eAu34DrW";
    const string AppealProfile = "https://discord.com/users/1392599345488203931";
    string? did;
    const int CbPort = 53682;
    const string Invite = "https://discord.gg/impulsum", InviteApi = "https://discord.com/api/v10/invites/impulsum";
    const string Tag = "# IMPULSUM16";
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Impulsum16");
    static readonly string AuthFile = Path.Combine(Data, "auth.json");
    enum St { Login, Join, Ready, Banned }
    enum Scr { Login, Update, Menu }
    St state = St.Login; string? token, guildId, dname;
    static readonly string[] Hosts = { "gosredirector.ea.com", "winter15.gosredirector.ea.com" };
    static readonly string HostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
    // folder of the exe itself (NOT AppContext.BaseDirectory: for a self-extracting single-file exe that is a temp folder that changes every build)
    static readonly string Dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    // state holders (not shown as controls; the window paints them itself)
    readonly Button btn = new() { Text = "CHECKING...", Enabled = false };
    readonly Button btn2 = new() { Text = "I JOINED - CHECK AGAIN", Visible = false };
    readonly ProgressBar bar = new() { Visible = false };
    readonly Label info = new();
    readonly TextBox ip = new();
    string? game, patchUrl, exeUrl, remoteVer; bool needsUpdate, needExe, needPatch;
    Club? club;

    string F(string n) => Path.Combine(Dir, n);     // next to the exe (server folder, patches)
    static string D(string n) => Path.Combine(Data, n);   // settings that must survive updates
    const string AppVersion = "1.0.4";   // version of this launcher build: bump it together with "version" in version.json
    string LocalVersion
    {
        get
        {
            string f = "1.0.0"; try { if (File.Exists(D("impulsum_version.txt"))) f = File.ReadAllText(D("impulsum_version.txt")).Trim(); } catch { }
            return Version.TryParse(f, out var fv) && fv > Version.Parse(AppVersion) ? f : AppVersion;   // never older than the exe itself (stops update loops)
        }
    }

    // ---------------- look ----------------
    const int W = 960, H = 600;
    static readonly Color Gold = Color.FromArgb(233, 168, 28), Mut = Color.FromArgb(211, 222, 239), Ink = Color.FromArgb(11, 20, 36), Blurple = Color.FromArgb(88, 101, 242);
    static readonly string HeadFam = FontFamily.Families.Any(f => f.Name == "Bahnschrift") ? "Bahnschrift" : "Segoe UI";
    readonly Dictionary<string, Font> fonts = new();
    Bitmap? bg, logo, coin, back, hero; int heroFor = -1; readonly Bitmap?[] players = new Bitmap?[3]; int pi = -1; Scr lastScr = (Scr)(-1);
    readonly Random rnd = new(7); const int N = 170;
    readonly float[] sx = new float[N], sy = new float[N], sv = new float[N], sd = new float[N], sz = new float[N]; readonly int[] sa = new int[N];
    bool running = true;
    float view = 1, offX, offY;               // 960x600 design space -> real screen
    Rectangle rMin, rClose;
    readonly Stopwatch session = new();       // runs while FIFA 16 is open
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    Rectangle rBtn, rBtn2, rSet, rOut;

    Font Fn(bool head, float px, bool bold = true)
    {
        var k = $"{head}{px}{bold}";
        if (!fonts.TryGetValue(k, out var f)) fonts[k] = f = new Font(head ? HeadFam : "Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        return f;
    }
    static Bitmap? Res(string suffix)
    {
        try
        {
            var asm = typeof(MainForm).Assembly;
            var n = asm.GetManifestResourceNames().FirstOrDefault(x => x.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (n == null) return null;
            using var s = asm.GetManifestResourceStream(n)!; using var b = new Bitmap(s); return new Bitmap(b);
        }
        catch { return null; }
    }
    // fit to 450x600 and fade the edges (soft oval) so the photo blends into the scene
    static Bitmap? MakePlayer(Bitmap? src, float posY)
    {
        if (src == null) return null;
        var dst = new Bitmap(450, 600, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float s = Math.Max(450f / src.Width, 600f / src.Height), w = src.Width * s, h = src.Height * s;
            g.DrawImage(src, (450 - w) / 2f, (600 - h) * posY, w, h);
        }
        var bd = dst.LockBits(new Rectangle(0, 0, 450, 600), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var buf = new byte[bd.Stride * 600];
        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
        double cx = .46 * 450, cy = .46 * 600, rx = .72 * 450, ry = .82 * 600;
        for (int y = 0; y < 600; y++)
            for (int x = 0; x < 450; x++)
            {
                double d = Math.Sqrt(Math.Pow((x - cx) / rx, 2) + Math.Pow((y - cy) / ry, 2));
                double a = d <= .52 ? 1 : d >= 1 ? 0 : 1 - (d - .52) / .48;
                int i = y * bd.Stride + x * 4; buf[i + 3] = (byte)(buf[i + 3] * a);
            }
        System.Runtime.InteropServices.Marshal.Copy(buf, 0, bd.Scan0, buf.Length);
        dst.UnlockBits(bd); src.Dispose(); return dst;
    }

    Scr Cur => state == St.Ready ? (needsUpdate ? Scr.Update : Scr.Menu) : Scr.Login;
    void PickPlayer() { var ok = Enumerable.Range(0, 3).Where(i => players[i] != null && i != pi).ToList(); if (ok.Count > 0) pi = ok[rnd.Next(ok.Count)]; }

    public MainForm()
    {
        Text = "IMPULSUM 16"; ClientSize = new Size(W, H); FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; WindowState = FormWindowState.Maximized; KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        BackColor = Color.FromArgb(11, 20, 36); DoubleBuffered = true;
        try { Directory.CreateDirectory(Data); foreach (var n in new[] { "impulsum_game.txt", "impulsum_server.txt", "impulsum_version.txt" }) if (!File.Exists(D(n)) && File.Exists(F(n))) File.Copy(F(n), D(n)); } catch { }
        ip.Text = File.Exists(D("impulsum_server.txt")) ? File.ReadAllText(D("impulsum_server.txt")).Trim() : "127.0.0.1";
        bg = Res("bg.jpg"); logo = Res("logo.png"); coin = Res("coin.png");
        players[0] = MakePlayer(Res("p1.jpg"), .15f); players[1] = MakePlayer(Res("p2.jpg"), .10f); players[2] = MakePlayer(Res("p3.jpg"), .18f);
        for (int i = 0; i < N; i++) { sx[i] = rnd.Next(0, W); sy[i] = rnd.Next(0, H); sv[i] = 4f + (float)rnd.NextDouble() * 5f; sd[i] = (rnd.Next(2) == 0 ? -1 : 1) * (.5f + (float)rnd.NextDouble() * 1.5f); sz[i] = 2f + rnd.Next(5); sa[i] = 130 + rnd.Next(110); }
        btn2.Click += async (_, _) => await CheckDiscord();
        Shown += async (_, _) => { _ = Animate(); await CheckUpdate(); await TryStoredLogin(); };
        KeyDown += (_, k) => { if (k.KeyCode == Keys.Escape) WindowState = FormWindowState.Minimized; };
        FormClosing += (_, _) => { running = false; SavePlayTime(); StopServer(); CleanHosts(); };
    }

    // 60 fps loop; movement is scaled by real elapsed time so speed stays the same if a frame is late
    async Task Animate()
    {
        const double frame = 1000.0 / 60;
        timeBeginPeriod(1);
        var clock = Stopwatch.StartNew(); double last = 0, next = 0;
        while (running && !IsDisposed)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            float k = (float)Math.Min((now - last) / 33.0, 3); last = now;   // speeds were tuned for 33 ms steps
            for (int i = 0; i < N; i++)
            {
                sy[i] += sv[i] * k; sx[i] += sd[i] * k;
                if (sy[i] > H + 6) { sy[i] = -8; sx[i] = rnd.Next(0, W); }
                if (sx[i] < -10) sx[i] = W + 5; else if (sx[i] > W + 10) sx[i] = -5;
            }
            if (Cur != lastScr) { lastScr = Cur; PickPlayer(); }
            if (WindowState != FormWindowState.Minimized) Refresh();
            next = Math.Max(next + frame, clock.Elapsed.TotalMilliseconds);
            await Task.Delay(Math.Max(1, (int)(next - clock.Elapsed.TotalMilliseconds)));
        }
        timeEndPeriod(1);
    }

    // ---------------- hours played (saved on this PC, per Discord account) ----------------
    string PlayFile => D($"playtime_{did}.txt");
    string? savedFor; double savedSec;       // cached so painting doesn't read the disk every frame
    double SavedSeconds() { if (savedFor != did) { savedFor = did; savedSec = ReadSeconds(); } return savedSec; }
    double ReadSeconds() { try { return double.Parse(File.ReadAllText(PlayFile), System.Globalization.CultureInfo.InvariantCulture); } catch { return 0; } }
    void SavePlayTime()
    {
        if (did == null || session.Elapsed.TotalSeconds < 1) return;
        double total = SavedSeconds() + session.Elapsed.TotalSeconds;
        try { File.WriteAllText(PlayFile, total.ToString(System.Globalization.CultureInfo.InvariantCulture)); savedSec = total; } catch { return; }
        if (session.IsRunning) session.Restart(); else session.Reset();
    }

    // ---------------- painting ----------------
    static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath(); int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    void Txt(Graphics g, string s, Font f, Color c, float x, float y, float w = 0, StringAlignment al = StringAlignment.Near)
    {
        using var b = new SolidBrush(c); using var sf = new StringFormat { Alignment = al };
        if (w > 0) g.DrawString(s, f, b, new RectangleF(x, y, w, 400), sf); else g.DrawString(s, f, b, x, y);
    }
    void Glass(Graphics g, Rectangle r)
    {
        using var p = Round(r, 14); using var b = new SolidBrush(Color.FromArgb(185, 10, 19, 34)); using var pen = new Pen(Color.FromArgb(48, 255, 255, 255));
        g.FillPath(b, p); g.DrawPath(pen, p);
    }
    void Btn(Graphics g, Rectangle r, string text, Color fill, Color fg, bool on, float px, bool glow = false)
    {
        if (glow && on) { using var gl = new SolidBrush(Color.FromArgb(40, fill)); var rr = r; rr.Inflate(5, 5); using var gp = Round(rr, 12); g.FillPath(gl, gp); }
        using var p = Round(r, 8); using var b = new SolidBrush(on ? fill : Color.FromArgb(110, fill));
        g.FillPath(b, p);
        using var br = new SolidBrush(on ? fg : Color.FromArgb(170, fg)); using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, Fn(true, px), br, r, sf);
    }
    void Clock(Graphics g, float x, float y)
    {
        using var pen = new Pen(Gold, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawEllipse(pen, x, y, 46, 46);
        g.DrawLine(pen, x + 23, y + 23, x + 23, y + 10); g.DrawLine(pen, x + 23, y + 23, x + 33, y + 28);
    }
    void Stat(Graphics g, float x, float y, float room, string val, string name)
    {
        float px = 28; while (px > 14 && g.MeasureString(val, Fn(true, px)).Width > room) px -= 2;
        Txt(g, val, Fn(true, px), Color.White, x, y + 2); Txt(g, name, Fn(false, 12, false), Mut, x + 1, y + 36);
    }
    void Shield(Graphics g, float x, float y, string abbr)
    {
        using var p = new GraphicsPath();
        p.AddPolygon(new[] { new PointF(x + 29, y), new PointF(x + 54, y + 8), new PointF(x + 54, y + 32), new PointF(x + 46, y + 52), new PointF(x + 29, y + 64), new PointF(x + 12, y + 52), new PointF(x + 4, y + 32), new PointF(x + 4, y + 8) });
        using (var gl = new SolidBrush(Color.FromArgb(50, Gold))) { using var m = new Matrix(); m.Translate(-6, -6); m.Scale(1.2f, 1.2f); using var gp = (GraphicsPath)p.Clone(); gp.Transform(m); g.FillPath(gl, gp); }
        using var f = new SolidBrush(Gold); using var pen = new Pen(Color.White, 2);
        g.FillPath(f, p); g.DrawPath(pen, p);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var tb = new SolidBrush(Ink); g.DrawString(abbr, Fn(true, 20), tb, new RectangleF(x + 4, y + 14, 50, 30), sf);
    }

    // background layers are drawn once at screen size and reused, which is what makes 60 fps possible full screen
    void BuildScene()
    {
        int cw = Math.Max(1, ClientSize.Width), ch = Math.Max(1, ClientSize.Height);
        view = Math.Min((float)cw / W, (float)ch / H); offX = (cw - W * view) / 2; offY = (ch - H * view) / 2;
        back?.Dispose(); back = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(back);
        g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (bg != null)
        {
            float s = Math.Max((float)cw / bg.Width, (float)ch / bg.Height), sw = cw / s, sh = ch / s;
            g.DrawImage(bg, new Rectangle(0, 0, cw, ch), new RectangleF((bg.Width - sw) / 2, (bg.Height - sh) / 2, sw, sh), GraphicsUnit.Pixel);
        }
        using (var ov = new LinearGradientBrush(new Rectangle(0, 0, cw, ch), Color.FromArgb(64, 8, 16, 31), Color.FromArgb(102, 8, 16, 31), 90f)) g.FillRectangle(ov, 0, 0, cw, ch);
        g.TranslateTransform(offX, offY); g.ScaleTransform(view, view);
        using var gp = new GraphicsPath(); gp.AddEllipse(-20, 60, 480, 480);
        using var pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(68, 233, 168, 28), SurroundColors = new[] { Color.FromArgb(0, 233, 168, 28) } };
        g.FillPath(pg, gp);
        heroFor = -1;
    }
    void BuildHero()
    {
        heroFor = pi; hero?.Dispose(); hero = null;
        if (pi < 0 || players[pi] == null) return;
        hero = new Bitmap(Math.Max(1, (int)(450 * view)), Math.Max(1, (int)(600 * view)), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(hero); g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(players[pi]!, 0, 0, hero.Width, hero.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; int cw = ClientSize.Width, ch = ClientSize.Height;
        if (cw < 1 || ch < 1) return;
        if (back == null || back.Width != cw || back.Height != ch) BuildScene();
        if (heroFor != pi) BuildHero();
        g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(back!, 0, 0); g.CompositingMode = CompositingMode.SourceOver;
        if (hero != null) g.DrawImageUnscaled(hero, (int)offX, (int)offY);
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.TranslateTransform(offX, offY); g.ScaleTransform(view, view);
        // snow covers the whole screen, including any side margins
        float fx = cw / view / W, fy = ch / view / H, left = -offX / view, top = -offY / view;
        using (var snowBr = new SolidBrush(Color.White)) for (int i = 0; i < N; i++) { snowBr.Color = Color.FromArgb(sa[i], 255, 255, 255); g.FillEllipse(snowBr, left + sx[i] * fx, top + sy[i] * fy, sz[i], sz[i]); }
        rBtn = rBtn2 = rSet = rOut = Rectangle.Empty;
        switch (Cur) { case Scr.Login: PaintLogin(g); break; case Scr.Update: PaintUpdate(g); break; default: PaintMenu(g); break; }
        g.ResetTransform();
        using (var led = new LinearGradientBrush(new Rectangle(0, ch - 4, cw, 4), Gold, Color.White, 0f)) g.FillRectangle(led, 0, ch - 4, cw, 4);
        // minimise / close (there is no title bar in full screen)
        rMin = new Rectangle(cw - 104, 8, 44, 32); rClose = new Rectangle(cw - 52, 8, 44, 32);
        using var wp = new Pen(Color.White, 2);
        g.DrawLine(wp, rMin.X + 15, rMin.Y + 16, rMin.X + 29, rMin.Y + 16);
        g.DrawLine(wp, rClose.X + 16, rClose.Y + 10, rClose.X + 28, rClose.Y + 22); g.DrawLine(wp, rClose.X + 28, rClose.Y + 10, rClose.X + 16, rClose.Y + 22);
    }

    void Logo(Graphics g, int x, int y, int s)
    {
        if (logo == null) return;
        using var p = new GraphicsPath(); p.AddEllipse(x, y, s, s); using var pen = new Pen(Color.FromArgb(120, Gold), 3);
        var old = g.Clip; g.SetClip(p); g.DrawImage(logo, x, y, s, s); g.Clip = old; g.DrawEllipse(pen, x, y, s, s);
    }

    void PaintLogin(Graphics g)
    {
        var r = new Rectangle(480, 100, 420, btn2.Visible ? 440 : 380); Glass(g, r);
        Logo(g, 514, 134, 56);
        string label = state == St.Join ? "ALMOST THERE" : state == St.Banned ? "ACCOUNT" : "WELCOME BACK";
        string title = state == St.Join ? "Join us" : state == St.Banned ? "Banned" : "Sign in";
        string sub = state == St.Join ? "You must join discord.gg/impulsum to play." : state == St.Banned ? "You are banned. Ask the developers for an appeal." : "Use your Discord account to join. It opens in your browser.";
        Txt(g, label, Fn(true, 15), Gold, 514, 206); Txt(g, title, Fn(true, 60), Color.White, 512, 224);
        Txt(g, sub, Fn(false, 16, false), Mut, 514, 300, 352);
        rBtn = new Rectangle(514, 366, 352, 56);
        Btn(g, rBtn, btn.Text, state == St.Login ? Blurple : Gold, state == St.Login ? Color.White : Ink, btn.Enabled, 20, true);
        if (btn2.Visible) { rBtn2 = new Rectangle(514, 432, 352, 40); Btn(g, rBtn2, btn2.Text, Color.FromArgb(60, 255, 255, 255), Color.White, true, 15); }
        Foot(g);
    }
    void PaintUpdate(Graphics g)
    {
        Glass(g, new Rectangle(480, 90, 420, 420)); Logo(g, 514, 124, 56);
        Txt(g, "UPDATE AVAILABLE", Fn(true, 15), Gold, 514, 196);
        Txt(g, remoteVer ?? "", Fn(true, 84), Color.White, 510, 212);
        Txt(g, needExe || remoteVer != LocalVersion ? "You have " + LocalVersion : "Game files need to be downloaded", Fn(false, 15, false), Mut, 514, 318);
        if (bar.Visible)
        {
            var tr = new Rectangle(514, 352, 352, 12); using var tp = Round(tr, 6); using var tb = new SolidBrush(Color.FromArgb(255, 28, 47, 79)); g.FillPath(tb, tp);
            int fw = (int)(352 * Math.Clamp(bar.Value, 0, 100) / 100.0);
            if (fw > 6) { var fr = new Rectangle(514, 352, fw, 12); using var fp = Round(fr, 6); using var fb = new LinearGradientBrush(tr, Gold, Color.White, 0f); g.FillPath(fb, fp); }
        }
        rBtn = new Rectangle(514, 394, 352, 56);
        Btn(g, rBtn, btn.Text, Gold, Ink, btn.Enabled, 22, true);
        Foot(g);
    }
    void PaintMenu(Graphics g)
    {
        Glass(g, new Rectangle(480, 80, 430, 430));
        Txt(g, "IMPULSUM", Fn(true, 28), Color.White, 502, 98); Txt(g, "16", Fn(true, 28), Gold, 634, 98);
        var sc = new Rectangle(502, 146, 386, 88); using (var sp = Round(sc, 10)) { using var sb = new SolidBrush(Color.FromArgb(150, 10, 19, 34)); using var pn = new Pen(Color.FromArgb(40, 255, 255, 255)); g.FillPath(sb, sp); g.DrawPath(pn, sp); }
        double hours = (SavedSeconds() + session.Elapsed.TotalSeconds) / 3600;
        Clock(g, 520, 167); Stat(g, 576, 164, 90, hours.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "HOURS PLAYED");
        if (coin != null) { float cwid = 70, chgt = cwid * coin.Height / coin.Width; g.DrawImage(coin, 672, 190 - chgt / 2, cwid, chgt); }
        Stat(g, 750, 164, 132, club?.Coins.ToString("N0") ?? "-", "COINS");
        rBtn = new Rectangle(502, 254, 386, 112);
        Btn(g, rBtn, btn.Text, Gold, Ink, btn.Enabled, 44, true);
        rSet = new Rectangle(502, 384, 120, 28); rOut = new Rectangle(768, 384, 120, 28);
        Txt(g, "Settings", Fn(false, 14, false), Mut, 502, 386); Txt(g, "Log out", Fn(false, 14, false), Mut, 768, 386, 120, StringAlignment.Far);
        if (club != null)   // club card only appears once the club has been created in game
        {
            var cr = new Rectangle(30, 484, 360, 92); Glass(g, cr); Shield(g, 46, 498, Abbr(club));
            Txt(g, club.Persona.ToUpperInvariant(), Fn(true, 30), Color.White, 116, 496, 262); Txt(g, club.Name, Fn(false, 17, false), Color.White, 116, 538, 262);
        }
        Foot(g);
    }
    static string Abbr(Club c) { var s = string.IsNullOrWhiteSpace(c.Abbr) ? new string(c.Name.Where(char.IsLetterOrDigit).Take(3).ToArray()) : c.Abbr; return s.ToUpperInvariant(); }
    void Foot(Graphics g)
    {
        var t = info.Text; if (t.Length > 70) t = t.Substring(0, 70) + "...";
        Txt(g, t, Fn(false, 13, false), Mut, 480, 560, 420, StringAlignment.Far);
    }

    Point ToDesign(Point p) => new((int)((p.X - offX) / view), (int)((p.Y - offY) / view));
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = ToDesign(e.Location);
        bool hand = rMin.Contains(e.Location) || rClose.Contains(e.Location) || (rBtn.Contains(at) && btn.Enabled) || rBtn2.Contains(at) || rSet.Contains(at) || rOut.Contains(at);
        Cursor = hand ? Cursors.Hand : Cursors.Default;
    }
    protected override async void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        try
        {
            if (e.Button != MouseButtons.Left) return;
            if (rClose.Contains(e.Location)) { Close(); return; }
            if (rMin.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            var at = ToDesign(e.Location);
            if (rBtn.Contains(at) && btn.Enabled) await OnClick();
            else if (rBtn2.Contains(at)) await CheckDiscord();
            else if (rSet.Contains(at)) ShowSettings(e.Location);
            else if (rOut.Contains(at)) LogOut();
        }
        catch (Exception ex) { info.Text = ex.Message; }
    }
    void LogOut() { try { File.Delete(AuthFile); } catch { } token = null; club = null; did = null; state = St.Login; btn2.Visible = false; ApplyState(); }
    void ShowSettings(Point at)
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Change FIFA 16 location...", null, (_, _) => { var p = Ask(); if (p != null) { game = p; info.Text = "FIFA 16 location saved"; } });
        m.Items.Add("Check for updates", null, async (_, _) => { await CheckUpdate(); ApplyState(); });
        m.Items.Add("Repair files (download again)", null, async (_, _) => { try { File.Delete(D("impulsum_version.txt")); } catch { } await CheckUpdate(); ApplyState(); });
        m.Show(this, at);
    }

    // ---------------- update / play (unchanged logic) ----------------
    async Task CheckUpdate()
    {
        game = FindGame();
        try
        {
            using var d = JsonDocument.Parse(await Http.GetStringAsync($"{ManifestUrl}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"));
            remoteVer = d.RootElement.GetProperty("version").GetString(); patchUrl = d.RootElement.TryGetProperty("patchUrl", out var pu) ? pu.GetString() : null; exeUrl = d.RootElement.TryGetProperty("exeUrl", out var eu) ? eu.GetString() : null;
            // launcher exe: only when the published exe is newer than this build. "exeVersion" is optional (defaults to "version").
            var exeVer = d.RootElement.TryGetProperty("exeVersion", out var ev) ? ev.GetString() : remoteVer;
            needExe = !string.IsNullOrEmpty(exeUrl) && Version.Parse(exeVer!) > Version.Parse(AppVersion);
            // files: when there is a newer version, or the server was never downloaded
            needPatch = !string.IsNullOrEmpty(patchUrl) && (Version.Parse(remoteVer!) > Version.Parse(LocalVersion) || !File.Exists(F(Path.Combine("server", "LocalFUT16.exe"))));
            needsUpdate = needExe || needPatch;
        }
        catch (Exception e) { info.Text = "Update check failed: " + e.Message; needsUpdate = needExe = needPatch = false; }
        btn.Text = "LOGIN WITH DISCORD"; btn.Enabled = true;
    }

    Process? srv;
    void StartServer(string serverIp)
    {
        string exe = F(Path.Combine("server", "LocalFUT16.exe"));
        if (!File.Exists(exe) || (serverIp != "127.0.0.1" && serverIp != "localhost")) return;
        if (Process.GetProcessesByName("LocalFUT16").Length > 0) return;
        srv = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
    }
    void StopServer() { try { if (srv is { HasExited: false }) srv.Kill(true); } catch { } srv = null; }

    async Task OnClick()
    {
        if (state == St.Login) { await DiscordLogin(); return; }
        if (state == St.Banned) { Process.Start(new ProcessStartInfo(AppealProfile) { UseShellExecute = true }); return; }
        if (state == St.Ready && did != null && await IsBanned(did)) { state = St.Banned; ShowBan(); ApplyState(); return; }
        if (state == St.Join) { Process.Start(new ProcessStartInfo(Invite) { UseShellExecute = true }); btn2.Visible = true; return; }
        if (needsUpdate) { await Update(); return; }
        game ??= FindGame() ?? Ask();
        if (game == null) { info.Text = "fifa16.exe not found"; return; }
        try
        {
            StartServer(ip.Text.Trim());
            AddHosts(ip.Text.Trim());
            btn.Enabled = false; btn.Text = "PLAYING..."; WindowState = FormWindowState.Minimized;
            var p = Process.Start(new ProcessStartInfo(game) { WorkingDirectory = Path.GetDirectoryName(game)!, UseShellExecute = true });
            session.Restart();
            await Task.Run(() => { p?.WaitForExit(); });
        }
        catch (Exception e) { info.Text = e.Message; }
        finally { session.Stop(); SavePlayTime(); StopServer(); CleanHosts(); WindowState = FormWindowState.Maximized; await LoadClub(); ApplyState(); }
    }

    async Task SelfUpdate()
    {
        string exe = Environment.ProcessPath!, tmp = exe + ".new", verFile = D("impulsum_version.txt");
        using (var r = await Http.GetAsync(exeUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            r.EnsureSuccessStatusCode(); long total = r.Content.Headers.ContentLength ?? -1, got = 0;
            await using var src = await r.Content.ReadAsStreamAsync(); await using var dst = File.Create(tmp);
            var buf = new byte[81920]; int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n)); got += n;
                int pct = total > 0 ? (int)(got * 100 / total) : 0; bar.Value = pct; btn.Text = $"UPDATING... {pct}%";
            }
        }
        btn.Text = "RESTARTING...";
        string cmd = Path.Combine(Path.GetTempPath(), "impulsum_upd.cmd");
        File.WriteAllText(cmd, string.Join("\r\n", new[] {
            "@echo off", "set n=0", ":r", "ping 127.0.0.1 -n 2 >nul",
            $"move /y \"{tmp}\" \"{exe}\" >nul 2>nul",
            $"if not exist \"{tmp}\" goto ok", "set /a n+=1", "if %n% LSS 30 goto r", "goto end",
            ":ok", $">\"{verFile}\" echo {remoteVer}", ":end",
            $"start \"\" \"{exe}\"", "del \"%~f0\"" }) + "\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
        Application.Exit();
    }

    async Task ApplyPatch()
    {
        string zip = Path.Combine(Path.GetTempPath(), "impulsum_patch.zip");
        try
        {
            using (var r = await Http.GetAsync(patchUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                r.EnsureSuccessStatusCode(); long total = r.Content.Headers.ContentLength ?? -1, got = 0;
                await using var src = await r.Content.ReadAsStreamAsync(); await using var dst = File.Create(zip);
                var buf = new byte[81920]; int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n)); got += n;
                    int pct = total > 0 ? (int)(got * 100 / total) : 0; bar.Value = pct; btn.Text = $"UPDATING... {pct}%";
                }
            }
            bar.Value = 100; btn.Text = "EXTRACTING FILES...";
            bool hasGame;
            using (var z0 = ZipFile.OpenRead(zip)) hasGame = z0.Entries.Any(en => en.FullName.Replace('\\', '/').StartsWith("game/", StringComparison.OrdinalIgnoreCase));
            if (hasGame) { game ??= FindGame() ?? Ask(); if (game == null) throw new Exception("fifa16.exe not found - needed to update game files"); }
            string gameDir = game != null ? Path.GetDirectoryName(game)! : Dir;
            await Task.Run(() =>
            {
                using var z = ZipFile.OpenRead(zip);
                foreach (var en in z.Entries)
                {
                    string rel = en.FullName.Replace('\\', '/'); if (rel.EndsWith("/")) continue;
                    string baseDir = Dir;
                    if (rel.StartsWith("game/", StringComparison.OrdinalIgnoreCase)) { baseDir = gameDir; rel = rel.Substring(5); }
                    string dest = Path.GetFullPath(Path.Combine(baseDir, rel));
                    if (!dest.StartsWith(Path.GetFullPath(baseDir), StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    en.ExtractToFile(dest, true);
                }
            });
        }
        finally { try { File.Delete(zip); } catch { } }
    }

    // one update can carry both: files (patchUrl zip) and a new launcher exe (exeUrl). Files first, then the launcher replaces itself.
    async Task Update()
    {
        btn.Enabled = false; bar.Visible = true;
        try
        {
            if (needPatch) await ApplyPatch();
            if (needExe) { await SelfUpdate(); return; }
            Directory.CreateDirectory(Data); File.WriteAllText(D("impulsum_version.txt"), remoteVer);
            needsUpdate = needPatch = false; info.Text = "Updated to " + remoteVer;
        }
        catch (Exception e) { info.Text = "Update failed: " + e.Message; try { File.Delete(Environment.ProcessPath + ".new"); } catch { } }
        finally { bar.Visible = false; btn.Enabled = true; ApplyState(); }
    }

    // ---------------- Discord login (implicit grant, no secret in the launcher) ----------------
    static JsonElement DGet(string url, string? tok)
    {
        using var r = new HttpRequestMessage(HttpMethod.Get, url); if (tok != null) r.Headers.Authorization = new("Bearer", tok);
        using var resp = Http.Send(r); var txt = new StreamReader(resp.Content.ReadAsStream()).ReadToEnd();
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException(((int)resp.StatusCode).ToString());
        return JsonDocument.Parse(txt).RootElement.Clone();
    }
    void ApplyState()
    {
        btn2.Visible = state == St.Join && btn2.Visible;
        btn.Enabled = true;
        btn.Text = state == St.Banned ? "CONTACT DEVELOPER" : state == St.Login ? "LOGIN WITH DISCORD" : state == St.Join ? "JOIN DISCORD SERVER" : needsUpdate ? "UPDATE NOW" : "PLAY";
        if (state == St.Ready) { if (!info.Text.StartsWith("Update failed") && !info.Text.StartsWith("Updated") && !info.Text.StartsWith("FIFA")) info.Text = $"Logged in as {dname}  |  v{LocalVersion}"; }
        else if (state != St.Login) info.Text = "";
    }
    async Task TryStoredLogin()
    {
        try
        {
            if (File.Exists(AuthFile)) { token = JsonDocument.Parse(File.ReadAllText(AuthFile)).RootElement.GetProperty("accessToken").GetString(); await CheckDiscord(); return; }
        }
        catch { }
        state = St.Login; ApplyState();
    }
    async Task DiscordLogin()
    {
        if (DiscordClientId.StartsWith("PUT_")) { info.Text = "Set DiscordClientId in Program.cs first"; return; }
        btn.Enabled = false; btn.Text = "WAITING FOR DISCORD..."; token = null;
        try
        {
            using var l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{CbPort}/"); l.Start();
            string redir = Uri.EscapeDataString($"http://127.0.0.1:{CbPort}/callback");
            Process.Start(new ProcessStartInfo($"https://discord.com/oauth2/authorize?client_id={DiscordClientId}&response_type=token&redirect_uri={redir}&scope=identify%20guilds.members.read") { UseShellExecute = true });
            var until = DateTime.UtcNow.AddMinutes(3);
            var t = l.GetContextAsync();
            while (token == null && DateTime.UtcNow < until)
            {
                if (await Task.WhenAny(t, Task.Delay(1000)) != t) continue;
                var c = t.Result; t = l.GetContextAsync(); var path = c.Request.Url!.AbsolutePath;
                if (path == "/token") { token = System.Web.HttpUtility.ParseQueryString(c.Request.Url.Query)["access_token"]; Reply(c, "ok"); }
                else Reply(c, "<html><body style='font-family:sans-serif;background:#12121a;color:#fff;text-align:center;padding-top:80px'><h2 id=m>Finishing login...</h2><script>var h=new URLSearchParams(location.hash.slice(1));var t=h.get('access_token');if(t){fetch('/token?access_token='+encodeURIComponent(t)).then(function(){document.getElementById('m').textContent='Logged in! You can close this tab.'})}else{document.getElementById('m').textContent='Login failed.'}</script></body></html>");
            }
            l.Stop();
        }
        catch (Exception e) { info.Text = "Login error: " + e.Message; }
        if (token == null) { state = St.Login; ApplyState(); return; }
        await CheckDiscord();
    }
    static void Reply(HttpListenerContext c, string html) { var b = Encoding.UTF8.GetBytes(html); c.Response.ContentType = html == "ok" ? "text/plain" : "text/html"; c.Response.OutputStream.Write(b); c.Response.Close(); }
    async Task CheckDiscord()
    {
        btn.Enabled = false; btn.Text = "CHECKING DISCORD...";
        try
        {
            var me = await Task.Run(() => DGet("https://discord.com/api/v10/users/@me", token));
            dname = me.GetProperty("username").GetString();
            guildId ??= await Task.Run(() => DGet(InviteApi, null).GetProperty("guild").GetProperty("id").GetString());
            bool member = true;
            try { await Task.Run(() => DGet($"https://discord.com/api/v10/users/@me/guilds/{guildId}/member", token)); }
            catch (HttpRequestException e) when (e.Message is "404" or "403") { member = false; }
            did = me.GetProperty("id").GetString();
            if (member && await IsBanned(did!))
            {
                try { File.Delete(AuthFile); } catch { }
                state = St.Banned; ShowBan(); ApplyState(); return;
            }
            if (member)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AuthFile)!);
                File.WriteAllText(AuthFile, JsonSerializer.Serialize(new { accessToken = token, discordId = me.GetProperty("id").GetString(), username = dname, savedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }));
                state = St.Ready; await LoadClub();
            }
            else { state = St.Join; btn2.Visible = true; }
        }
        catch (HttpRequestException e) when (e.Message == "401") { try { File.Delete(AuthFile); } catch { } state = St.Login; }
        catch (Exception e) { info.Text = "Discord check failed: " + e.Message; state = St.Login; }
        ApplyState();
    }

    async Task<bool> IsBanned(string id)
    {
        if (SupabaseAnonKey.StartsWith("PUT_")) return false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, SupabaseUrl + "/rest/v1/rpc/is_banned") { Content = new StringContent(JsonSerializer.Serialize(new { p_discord = id }), Encoding.UTF8, "application/json") };
            req.Headers.Add("apikey", SupabaseAnonKey);
            using var r = await Http.SendAsync(req); return (await r.Content.ReadAsStringAsync()).Trim() == "true";
        }
        catch { return false; }
    }
    static string? Str(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static long Lng(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    // persona + club for the main menu. Returns nothing until the player has created a club in game.
    async Task LoadClub()
    {
        club = null; if (did == null) return;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, SupabaseUrl + "/rest/v1/rpc/launcher_me") { Content = new StringContent(JsonSerializer.Serialize(new { p_discord = did }), Encoding.UTF8, "application/json") };
            req.Headers.Add("apikey", SupabaseAnonKey);
            using var r = await Http.SendAsync(req); var txt = (await r.Content.ReadAsStringAsync()).Trim();
            if (!r.IsSuccessStatusCode || txt.Length == 0 || txt == "null") return;
            using var d = JsonDocument.Parse(txt); var o = d.RootElement; if (o.ValueKind != JsonValueKind.Object) return;
            var name = Str(o, "club") ?? ""; if (name.Length == 0) return;
            club = new Club(Str(o, "persona") ?? dname ?? "", name, Str(o, "abbr") ?? "", Lng(o, "coins"));
        }
        catch { }
    }
    void ShowBan()
    {
        MessageBox.Show("You are banned. Ask the developers for an appeal.", "IMPULSUM 16", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    string? Ask()
    {
        using var d = new OpenFileDialog { Title = "Select fifa16.exe", Filter = "FIFA 16|fifa16.exe" };
        if (d.ShowDialog() != DialogResult.OK) return null; Directory.CreateDirectory(Data); File.WriteAllText(D("impulsum_game.txt"), d.FileName); return d.FileName;
    }
    string? FindGame()
    {
        if (File.Exists(D("impulsum_game.txt"))) { var p = File.ReadAllText(D("impulsum_game.txt")).Trim(); if (File.Exists(p)) return p; }
        string? found = null;
        if (File.Exists(F("fifa16.exe"))) found = F("fifa16.exe");
        if (found == null)
            foreach (var k in new[] { @"SOFTWARE\WOW6432Node\EA Games\FIFA 16", @"SOFTWARE\EA Games\FIFA 16" })
                if (Registry.LocalMachine.OpenSubKey(k)?.GetValue("Install Dir") is string s && File.Exists(Path.Combine(s, "fifa16.exe"))) { found = Path.Combine(s, "fifa16.exe"); break; }
        if (found == null)
            foreach (var dr in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
                foreach (var rel in new[] { @"Program Files (x86)\Origin Games\FIFA 16", @"Program Files\EA Games\FIFA 16", @"Program Files (x86)\EA Games\FIFA 16", @"Program Files (x86)\Steam\steamapps\common\FIFA 16", @"Games\FIFA 16", @"FIFA 16" })
                { var p = Path.Combine(dr.RootDirectory.FullName, rel, "fifa16.exe"); if (found == null && File.Exists(p)) found = p; }
        if (found != null) { try { Directory.CreateDirectory(Data); File.WriteAllText(D("impulsum_game.txt"), found); } catch { } }
        return found;
    }

    static void AddHosts(string addr)
    {
        CleanHosts(); var sb = new StringBuilder(File.ReadAllText(HostsPath, Encoding.Latin1).TrimEnd() + "\r\n");
        foreach (var h in Hosts) sb.Append($"{addr} {h} {Tag}\r\n");
        File.WriteAllText(HostsPath, sb.ToString(), Encoding.Latin1); Process.Start(new ProcessStartInfo("ipconfig", "/flushdns") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
    }
    static void CleanHosts()
    {
        try
        {
            if (!File.Exists(HostsPath)) return; var all = File.ReadAllLines(HostsPath, Encoding.Latin1);
            var keep = all.Where(l => !l.Contains(Tag)).ToArray(); if (keep.Length != all.Length) File.WriteAllText(HostsPath, string.Join("\r\n", keep) + "\r\n", Encoding.Latin1);
        }
        catch { }
    }
}
