// WakfuFocus v2 - gestion des fenetres Wakfu en multicompte.
// Ne joue jamais a ta place : il change seulement de fenetre au premier plan.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// ---------------------------------------------------------------- Raccourci
public class Shortcut
{
    public bool IsMouse;     // true = bouton lateral de souris
    public int MouseButton;  // 1 = bouton 4 (arriere), 2 = bouton 5 (avant)
    public Keys KeyData;     // touche + modificateurs (Ctrl/Shift/Alt)

    public static Shortcut Default() { Shortcut s = new Shortcut(); s.KeyData = (Keys)0xDE; return s; } // ²

    public override string ToString()
    {
        if (IsMouse) return MouseButton == 1 ? "Souris : bouton 4 (arrière)" : "Souris : bouton 5 (avant)";
        List<string> parts = new List<string>();
        if ((KeyData & Keys.Control) != 0) parts.Add("Ctrl");
        if ((KeyData & Keys.Shift) != 0) parts.Add("Maj");
        if ((KeyData & Keys.Alt) != 0) parts.Add("Alt");
        Keys code = KeyData & Keys.KeyCode;
        string name;
        if ((int)code == 0xDE) name = "²";
        else if (code >= Keys.D0 && code <= Keys.D9) name = ((int)(code - Keys.D0)).ToString();
        else if (code >= Keys.NumPad0 && code <= Keys.NumPad9) name = "Pavé num " + ((int)(code - Keys.NumPad0));
        else name = code.ToString();
        parts.Add(name);
        return string.Join(" + ", parts.ToArray());
    }

    public string Serialize() { return IsMouse ? "mouse:" + MouseButton : "key:" + (int)KeyData; }

    public static Shortcut Parse(string s)
    {
        Shortcut r = new Shortcut();
        try
        {
            if (s.StartsWith("mouse:")) { r.IsMouse = true; r.MouseButton = int.Parse(s.Substring(6)); return r; }
            if (s.StartsWith("key:")) { r.KeyData = (Keys)int.Parse(s.Substring(4)); return r; }
        }
        catch { }
        return Default();
    }
}

// ---------------------------------------------------------------- Reglages
public class Calib
{
    public string Title = "";
    public int X, Y, W, H, CW, CH;
    public byte[] Sig;
    public List<byte[]> Not = new List<byte[]>();
    public int POX, POY, PW, PH;   // zone du « Prêt », comptée depuis le coin bas-droit
    string NotStr() { string r = POX > 0 ? "|P:" + POX + "," + POY + "," + PW + "," + PH : ""; foreach (byte[] nb in Not) r += "|" + Convert.ToBase64String(nb); return r; }

    public string Serialize()
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Title)) + "|" + X + "|" + Y + "|" + W + "|" + H + "|" + CW + "|" + CH + "|" + Convert.ToBase64String(Sig) + NotStr();
    }

    public static Calib Parse(string v)
    {
        try
        {
            string[] p = v.Split('|');
            if (p.Length < 8) return null;
            Calib c = new Calib();
            c.Title = Encoding.UTF8.GetString(Convert.FromBase64String(p[0]));
            c.X = int.Parse(p[1]); c.Y = int.Parse(p[2]); c.W = int.Parse(p[3]); c.H = int.Parse(p[4]);
            c.CW = int.Parse(p[5]); c.CH = int.Parse(p[6]);
            c.Sig = Convert.FromBase64String(p[7]); for (int i = 8; i < p.Length; i++) { if (p[i].StartsWith("P:")) { string[] q = p[i].Substring(2).Split(','); c.POX = int.Parse(q[0]); c.POY = int.Parse(q[1]); c.PW = int.Parse(q[2]); c.PH = int.Parse(q[3]); continue; } byte[] nb = Convert.FromBase64String(p[i]); if (nb.Length == Vision.N * Vision.N * 3) c.Not.Add(nb); }
            if (c.Sig.Length != Vision.N * Vision.N * 3 || c.W < 2 || c.H < 2 || c.CW < 1 || c.CH < 1) return null;
            return c;
        }
        catch { return null; }
    }

    public Rectangle PretFor(int cw, int ch)
    {
        if (POX <= 0) return ZoneFor(cw, ch);
        Rectangle r = new Rectangle(cw - POX, ch - POY, PW, PH);
        r.Intersect(new Rectangle(0, 0, cw, ch));
        return r;
    }

    // Zone dans une fenetre de taille cw x ch (mise a l'echelle si la taille a change).
    public Rectangle ZoneFor(int cw, int ch)
    {
        Rectangle r;
        if (cw == CW && ch == CH) r = new Rectangle(X, Y, W, H);
        else r = new Rectangle(cw - (CW - X), ch - (CH - Y), W, H);
        r.Intersect(new Rectangle(0, 0, cw, ch));
        return r;
    }
}

// Lecture de l'image d'une fenetre (meme en arriere-plan) et comparaison d'une zone.
public static class Vision
{
    public const int N = 24;
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    // Capture la zone client. Reutilise "reuse" si la taille convient. null si impossible.
    public static Bitmap Capture(IntPtr h, Bitmap reuse)
    {
        try
        {
            if (IsIconic(h) || IsHungAppWindow(h)) return null;
            RECT r;
            if (!GetClientRect(h, out r) || r.R < 50 || r.B < 50) return null;
            Bitmap b = reuse;
            if (b == null || b.Width != r.R || b.Height != r.B) b = new Bitmap(r.R, r.B, PixelFormat.Format32bppRgb);
            bool ok;
            using (Graphics g = Graphics.FromImage(b))
            {
                IntPtr dc = g.GetHdc();
                ok = PrintWindow(h, dc, 3);
                g.ReleaseHdc(dc);
            }
            if (!ok) { if (b != reuse) b.Dispose(); return null; }
            return b;
        }
        catch { return null; }
    }

    public static byte[] Signature(Bitmap src, Rectangle zone)
    {
        byte[] sig = new byte[N * N * 3];
        using (Bitmap t = new Bitmap(N, N, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(t))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(src, new Rectangle(0, 0, N, N), zone, GraphicsUnit.Pixel);
            }
            BitmapData d = t.LockBits(new Rectangle(0, 0, N, N), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            for (int y = 0; y < N; y++)
                Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), sig, y * N * 3, N * 3);
            t.UnlockBits(d);
        }
        return sig;
    }

    // Ecart apres normalisation de la luminosite/contraste par couleur :
    // reste faible quand l'ecran est assombri par une fenetre du jeu.
    public static int NormDiff(byte[] a, byte[] b)
    {
        int n = a.Length / 3; double tot = 0;
        for (int ch = 0; ch < 3; ch++)
        {
            double ma = 0, mb = 0, va = 0, vb = 0, sum = 0;
            for (int i = ch; i < a.Length; i += 3) { ma += a[i]; mb += b[i]; }
            ma /= n; mb /= n;
            for (int i = ch; i < a.Length; i += 3) { va += (a[i] - ma) * (a[i] - ma); vb += (b[i] - mb) * (b[i] - mb); }
            double sa = Math.Sqrt(va / n), sb = Math.Sqrt(vb / n);
            if (sa < 3 || sb < 3) return 99;
            for (int i = ch; i < a.Length; i += 3) sum += Math.Abs((a[i] - ma) / sa - (b[i] - mb) / sb);
            tot += sum / n;
        }
        return (int)(tot / 3 * 40);
    }

    // Ecart moyen par composante (0 = identique, 255 = oppose).
    public static int Diff(byte[] a, byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return (int)(sum / a.Length);
    }
}

public class Settings
{
    public Shortcut Next = Shortcut.Default();
    public bool AutoFocus = true;
    public bool DirectKeys = true;      // Ctrl+F1..F4
    public bool OnlyInWakfu = true;     // raccourcis actifs seulement si Wakfu est au premier plan
    public bool ScreenDetect = true;
    public bool CharKeys = false; public string[] CharName = { "", "", "", "", "", "" }; public Shortcut[] CharKey = new Shortcut[6];
    public int ArrangeMode = 0; public bool ArrangeAuto = false;
    public bool MeterOn = false; public int MeterX = -1, MeterY = -1;
    public bool MHeal = true, MArmor = true, MTaken = false, MFoes = true, MXp = true, MSession = false, MKeep = true, MSummon = true, MKamas = true, MDmg = true, MLoot = true;
    public bool MSummary = true, MAlert = true, MHideOut = false, MClick = false, MUpdate = true; public int MOpacity = 90, MSumSecs = 15, MNotif = 0; public bool SeenIntro = false;
    public bool MRare = true, MLootCommon = true, MLootUses = true, MKamasAll = false; public int MRareMin = 4;
    public string UpdLast = "";
    public List<string> Teams = new List<string>();
    public int DetectMode = -1; // 0 = titre, 1 = image, 2 = les deux
    public int Threshold = 12;
    public bool Debug = false;
    public Shortcut CalibKey = Shortcut.Parse("key:" + (int)(Keys.Control | Keys.Alt | Keys.C)), PretKey = Shortcut.Parse("key:" + (int)(Keys.Control | Keys.Alt | Keys.P)), DetectKey = Shortcut.Parse("key:" + (int)(Keys.Control | Keys.Alt | Keys.D));
    public List<Calib> Calibs = new List<Calib>();

    public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WakfuFocus"); } }
    static string FilePath { get { return Path.Combine(Dir, "config.ini"); } }

    public static Settings Load()
    {
        Settings s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                if (k == "next") s.Next = Shortcut.Parse(v);
                else if (k == "autofocus") s.AutoFocus = v == "1";
                else if (k == "directkeys") s.DirectKeys = v == "1";
                else if (k == "onlyinwakfu") s.OnlyInWakfu = v == "1";
                else if (k == "screendetect") s.ScreenDetect = v == "1";
                else if (k == "detectmode") { int dm; if (int.TryParse(v, out dm) && dm >= 0 && dm <= 2) s.DetectMode = dm; }
                else if (k == "msummon") s.MSummon = v == "1"; else if (k == "mkeep") s.MKeep = v == "1"; else if (k == "mxp") s.MXp = v == "1"; else if (k == "mkamas") s.MKamas = v == "1"; else if (k == "mdmg") s.MDmg = v == "1"; else if (k == "mloot") s.MLoot = v == "1";
                else if (k == "msummary") s.MSummary = v == "1"; else if (k == "malert") s.MAlert = v == "1"; else if (k == "mhideout") s.MHideOut = v == "1"; else if (k == "mclick") s.MClick = v == "1"; else if (k == "mupdate") s.MUpdate = v == "1";
                else if (k == "mopacity") { int op; if (int.TryParse(v, out op) && op >= 20 && op <= 100) s.MOpacity = op; }
                else if (k == "msumsecs") { int ss; if (int.TryParse(v, out ss) && ss >= 0 && ss <= 600) s.MSumSecs = ss; }
                else if (k == "mnotif") { int nn; if (int.TryParse(v, out nn) && nn >= 0 && nn <= 2) s.MNotif = nn; }
                else if (k == "seenintro") s.SeenIntro = v == "1";
                else if (k == "mrare") s.MRare = v == "1"; else if (k == "mlootcommon") s.MLootCommon = v == "1"; else if (k == "mlootuses") s.MLootUses = v == "1";
                else if (k == "mkamasall") s.MKamasAll = v == "1";
                else if (k == "mraremin") { int rm; if (int.TryParse(v, out rm) && rm >= 2 && rm <= 7) s.MRareMin = rm; }
                else if (k == "updlast") s.UpdLast = v; else if (k == "team") s.Teams.Add(v); else if (k == "msession") s.MSession = v == "1"; else if (k == "mheal") s.MHeal = v == "1"; else if (k == "marmor") s.MArmor = v == "1"; else if (k == "mtaken") s.MTaken = v == "1"; else if (k == "mfoes") s.MFoes = v == "1";
                else if (k == "meter") s.MeterOn = v == "1";
                else if (k == "meterx") int.TryParse(v, out s.MeterX);
                else if (k == "metery") int.TryParse(v, out s.MeterY);
                else if (k == "charkeys") s.CharKeys = v == "1";
                else if (k == "arrangemode") { int am; if (int.TryParse(v, out am) && am >= 0 && am <= 2) s.ArrangeMode = am; }
                else if (k == "arrangeauto") s.ArrangeAuto = v == "1";
                else if (k.Length == 5 && k.StartsWith("char")) { try { int ci = k[4] - '1'; if (ci >= 0 && ci < 6) { int p = v.IndexOf('|'); string nm = p < 0 ? v : v.Substring(0, p), ks = p < 0 ? "" : v.Substring(p + 1); s.CharName[ci] = Encoding.UTF8.GetString(Convert.FromBase64String(nm)); s.CharKey[ci] = ks.Length > 0 ? Shortcut.Parse(ks) : null; } } catch { } }
                else if (k == "debug") s.Debug = v == "1";
                else if (k == "calibkey") s.CalibKey = Shortcut.Parse(v);
                else if (k == "pretkey") s.PretKey = Shortcut.Parse(v);
                else if (k == "detectkey") s.DetectKey = Shortcut.Parse(v);
                else if (k == "threshold") { int th; if (int.TryParse(v, out th) && th >= 1 && th <= 100) s.Threshold = th; }
                else if (k == "calib") { Calib c = Calib.Parse(v); if (c != null) s.Calibs.Add(c); }
            }
        }
        catch { }
        return s;
    }

    // Calibrage fourni a cote de l'exe : permet de donner le logiciel deja regle.
    public static string ExeDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
    static string PresetPath { get { return Path.Combine(ExeDir, "WakfuFocus-calibrage.txt"); } }
    public void LoadPreset()
    {
        try
        {
            if (!File.Exists(PresetPath)) return;
            foreach (string line in File.ReadAllLines(PresetPath))
                if (line.StartsWith("calib=")) { Calib c = Calib.Parse(line.Substring(6)); if (c != null) Calibs.Add(c); }
            if (Calibs.Count > 0) ScreenDetect = true;
        }
        catch { }
    }

    void SavePreset()
    {
        try
        {
            List<string> pl = new List<string>();
            foreach (Calib c in Calibs) pl.Add("calib=" + c.Serialize());
            if (pl.Count > 0) File.WriteAllLines(PresetPath, pl.ToArray());
        }
        catch { }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            List<string> lines = new List<string>();
            lines.Add("next=" + Next.Serialize());
            lines.Add("autofocus=" + (AutoFocus ? "1" : "0"));
            lines.Add("directkeys=" + (DirectKeys ? "1" : "0"));
            lines.Add("onlyinwakfu=" + (OnlyInWakfu ? "1" : "0"));
            lines.Add("screendetect=" + (ScreenDetect ? "1" : "0"));
            lines.Add("threshold=" + Threshold);
            lines.Add("detectmode=" + DetectMode);
            lines.Add("meter=" + (MeterOn ? "1" : "0")); lines.Add("mheal=" + (MHeal ? "1" : "0")); lines.Add("marmor=" + (MArmor ? "1" : "0")); lines.Add("mtaken=" + (MTaken ? "1" : "0")); lines.Add("mfoes=" + (MFoes ? "1" : "0")); lines.Add("mxp=" + (MXp ? "1" : "0")); lines.Add("mkamas=" + (MKamas ? "1" : "0")); lines.Add("mdmg=" + (MDmg ? "1" : "0")); lines.Add("mloot=" + (MLoot ? "1" : "0"));
            lines.Add("msummary=" + (MSummary ? "1" : "0")); lines.Add("malert=" + (MAlert ? "1" : "0")); lines.Add("mhideout=" + (MHideOut ? "1" : "0")); lines.Add("mclick=" + (MClick ? "1" : "0")); lines.Add("mupdate=" + (MUpdate ? "1" : "0")); lines.Add("mopacity=" + MOpacity); lines.Add("msumsecs=" + MSumSecs); lines.Add("mnotif=" + MNotif); lines.Add("seenintro=" + (SeenIntro ? "1" : "0"));
            lines.Add("mkamasall=" + (MKamasAll ? "1" : "0")); lines.Add("mrare=" + (MRare ? "1" : "0")); lines.Add("mlootcommon=" + (MLootCommon ? "1" : "0")); lines.Add("mlootuses=" + (MLootUses ? "1" : "0")); lines.Add("mraremin=" + MRareMin);
            lines.Add("updlast=" + UpdLast);
            foreach (string t in Teams) lines.Add("team=" + t); lines.Add("mkeep=" + (MKeep ? "1" : "0")); lines.Add("msummon=" + (MSummon ? "1" : "0")); lines.Add("msession=" + (MSession ? "1" : "0")); lines.Add("meterx=" + MeterX); lines.Add("metery=" + MeterY);
            lines.Add("charkeys=" + (CharKeys ? "1" : "0")); lines.Add("arrangemode=" + ArrangeMode); lines.Add("arrangeauto=" + (ArrangeAuto ? "1" : "0"));
            for (int ci = 0; ci < 6; ci++) lines.Add("char" + (ci + 1) + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(CharName[ci] ?? "")) + "|" + (CharKey[ci] == null ? "" : CharKey[ci].Serialize()));
            lines.Add("debug=" + (Debug ? "1" : "0")); lines.Add("calibkey=" + CalibKey.Serialize()); lines.Add("pretkey=" + PretKey.Serialize()); lines.Add("detectkey=" + DetectKey.Serialize());
            foreach (Calib c in Calibs) lines.Add("calib=" + c.Serialize());
            File.WriteAllLines(FilePath, lines.ToArray()); SavePreset();
        }
        catch { }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool GetStartup()
    {
        try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue("WakfuFocus") != null; } }
        catch { return false; }
    }
    public static void SetStartup(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                if (on) k.SetValue("WakfuFocus", "\"" + Application.ExecutablePath + "\" --startup");
                else if (k.GetValue("WakfuFocus") != null) k.DeleteValue("WakfuFocus");
            }
        }
        catch { }
    }
}

// ---------------------------------------------------------------- Fenetre de reglages
// Couleurs de l'interface : bleu nuit, turquoise et or.
public static class Theme
{
    public static readonly Color Bg = Color.FromArgb(14, 16, 28), Panel = Color.FromArgb(30, 34, 50), Hover = Color.FromArgb(42, 46, 70),
        Text = Color.FromArgb(232, 236, 244), Muted = Color.FromArgb(166, 172, 194), Accent = Color.FromArgb(47, 200, 232), Gold = Color.FromArgb(236, 72, 153);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    static Bitmap Nebula(Size sz)
    {
        Bitmap b = new Bitmap(Math.Max(1, sz.Width), Math.Max(1, sz.Height));
        using (Graphics g = Graphics.FromImage(b))
        {
            g.Clear(Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
            float rx = sz.Width * 0.95f, ry = sz.Height * 0.55f;
            Glow(g, 0, 0, rx, ry, Color.FromArgb(70, 160, 32, 108));
            Glow(g, sz.Width, sz.Height, rx, ry, Color.FromArgb(70, 18, 140, 185));
            Random rnd = new Random(11);
            for (int i = 0; i < 35; i++)
            {
                int x = rnd.Next(sz.Width), y = rnd.Next(sz.Height), a = rnd.Next(25, 70); float d = rnd.Next(10, 18) / 10f;
                using (Brush br = new SolidBrush(Color.FromArgb(a, 255, 255, 255))) g.FillEllipse(br, x, y, d, d);
            }
        }
        return b;
    }

    static void Glow(Graphics g, float cx, float cy, float rx, float ry, Color c)
    {
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(cx - rx, cy - ry, 2 * rx, 2 * ry);
            using (PathGradientBrush pb = new PathGradientBrush(p))
            {
                pb.CenterPoint = new PointF(cx, cy); pb.CenterColor = c; pb.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                g.FillPath(pb, p);
            }
        }
    }

    // Icones : police de symboles de Windows (Segoe Fluent Icons sur Windows 11, MDL2 sur Windows 10).
    static Font gf; static bool gfTried;
    public static Font GlyphFont
    {
        get
        {
            if (!gfTried)
            {
                gfTried = true;
                foreach (string n in new string[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                    try { Font f = new Font(n, 10f); if (f.Name == n) { gf = f; break; } f.Dispose(); } catch { }
            }
            return gf;
        }
    }
    static Font sgf; public static Font SmallGlyph { get { if (sgf == null && GlyphFont != null) sgf = new Font(GlyphFont.FontFamily, 8.5f); return sgf; } }
    public static void Ico(Control parent, Control c, string glyph, Color col)
    {
        if (GlyphFont == null) return;
        Label g = new Label(); g.Text = glyph; g.Font = GlyphFont; g.ForeColor = col; g.BackColor = Color.Transparent;
        g.TextAlign = ContentAlignment.MiddleCenter;
        g.SetBounds(c.Left - 2, c.Top + (c.Height - 20) / 2, 22, 20); parent.Controls.Add(g);
        c.Left += 22; c.Width -= 22;
    }
    public static void Header(Control parent, Label l, string glyph)
    {
        if (GlyphFont == null) return;
        Label g = new Label(); g.Text = glyph; g.Font = GlyphFont; g.ForeColor = Gold; g.BackColor = Color.Transparent;
        g.SetBounds(l.Left - 1, l.Top, 20, 18); parent.Controls.Add(g);
        l.Left += 21; l.Width -= 21;
    }

    public static void DarkTitle(Form f) { try { int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } }
    // Redessine le fond et les cartes (quand la mise en page change).
    public static void Cards(Form f, Rectangle[] cards)
    {
        TabForm tf = f as TabForm; if (tf != null) tf.CardsNow = cards; if (tf != null && tf.TwoCol) { tf.Arrange(cards); return; }
        CardsRaw(f, cards);
    }
    public static void CardsRaw(Form f, Rectangle[] cards)
    {
        Bitmap bgi = Nebula(f.ClientSize);
        if (cards != null) using (Graphics g = Graphics.FromImage(bgi))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Rectangle r in cards) using (GraphicsPath p = NiceButton.Round(r, 14f))
            {
                using (Brush b = new SolidBrush(Color.FromArgb(205, 18, 21, 34))) g.FillPath(b, p);
                using (Pen pn = new Pen(Color.FromArgb(48, 255, 255, 255))) g.DrawPath(pn, p);
            }
        }
        Image old = f.BackgroundImage; f.BackgroundImage = bgi; if (old != null) old.Dispose();
        f.Invalidate(true);
    }
    public static void Apply(Form f) { Apply(f, null); }
    public static void Apply(Form f, Rectangle[] cards)
    {
        TabForm tf0 = f as TabForm; if (tf0 != null) tf0.CardsNow = cards;
        Bitmap bgi = Nebula(f.ClientSize);
        if (cards != null) using (Graphics g = Graphics.FromImage(bgi))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Rectangle r in cards) using (GraphicsPath p = NiceButton.Round(r, 14f))
            {
                using (Brush b = new SolidBrush(Color.FromArgb(205, 18, 21, 34))) g.FillPath(b, p);
                using (Pen pn = new Pen(Color.FromArgb(48, 255, 255, 255))) g.DrawPath(pn, p);
            }
        }
        f.BackgroundImage = bgi; f.BackgroundImageLayout = ImageLayout.None;
        f.BackColor = Bg; f.ForeColor = Text;
        foreach (Control c in f.Controls)
        {
            if (c is NiceButton) { c.ForeColor = Text; }
            else if (c is Button)
            {
                Button b = (Button)c;
                b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Accent; b.FlatAppearance.MouseOverBackColor = Hover;
                b.BackColor = Panel; b.ForeColor = Text; b.Cursor = Cursors.Hand;
                if (b == f.AcceptButton) { b.BackColor = Accent; b.ForeColor = Bg; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(130, 225, 245); b.Font = new Font(f.Font, FontStyle.Bold); }
            }
            else if (c is ComboBox) { c.BackColor = Panel; c.ForeColor = Text; ((ComboBox)c).FlatStyle = FlatStyle.Flat; }
            else if (c is TextBox) { c.BackColor = Panel; c.ForeColor = Text; ((TextBox)c).BorderStyle = BorderStyle.FixedSingle; }
            else if (c is Label) { c.ForeColor = c.ForeColor == Color.DimGray ? Muted : Text; c.BackColor = Color.Transparent; }
            else { c.ForeColor = Text; c.BackColor = Color.Transparent; }
        }
        f.Paint += delegate(object s, PaintEventArgs e)
        {
            using (LinearGradientBrush br = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, f.ClientSize.Width), 3), Gold, Accent, 0f)) e.Graphics.FillRectangle(br, 0, 0, f.ClientSize.Width, 3);
        };
        try { int on = 1; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { }
    }

    class Colors : ProfessionalColorTable
    {
        public override Color MenuItemSelected { get { return Hover; } }
        public override Color MenuItemBorder { get { return Accent; } }
        public override Color MenuBorder { get { return Accent; } }
        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color SeparatorDark { get { return Panel; } }
        public override Color SeparatorLight { get { return Panel; } }
    }

    public static void Menu(ContextMenuStrip m)
    {
        m.Renderer = new ToolStripProfessionalRenderer(new Colors());
        m.BackColor = Bg; m.ForeColor = Text;
        foreach (ToolStripItem i in m.Items) i.ForeColor = Text;
    }
}

// Bouton dessine a la main : coins arrondis, degrade, survol, voyant optionnel.
public class NiceButton : Button
{
    public int Kind = 0;                 // 0 normal, 1 principal (cyan), 2 rose
    public bool Led = false, On = false; // voyant a gauche
    public string Glyph; // icone a gauche du texte
    bool hov, down;
    public NiceButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand; TabStop = false;
    }
    protected override void OnMouseEnter(EventArgs e) { hov = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hov = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    public static GraphicsPath Round(RectangleF r, float d)
    {
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        if (Parent != null)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(-Left, -Top);
            PaintEventArgs pe = new PaintEventArgs(g, Bounds);
            InvokePaintBackground(Parent, pe); InvokePaint(Parent, pe);
            g.Restore(st);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color c1, c2, bd, fg;
        if (Kind == 1) { c1 = Color.FromArgb(92, 224, 245); c2 = Color.FromArgb(26, 158, 198); bd = Color.FromArgb(150, 236, 250); fg = Color.FromArgb(6, 18, 32); }
        else if (Kind == 2) { c1 = Color.FromArgb(240, 98, 170); c2 = Color.FromArgb(196, 44, 122); bd = Color.FromArgb(255, 170, 210); fg = Color.White; }
        else { c1 = Color.FromArgb(56, 54, 106); c2 = Color.FromArgb(32, 31, 66); bd = Color.FromArgb(96, 102, 158); fg = Theme.Text; }
        if (hov)
        {
            if (Kind == 0) { c1 = Color.FromArgb(80, 62, 134); c2 = Color.FromArgb(48, 38, 92); bd = Theme.Accent; }
            else { c1 = ControlPaint.Light(c1, 0.3f); c2 = ControlPaint.Light(c2, 0.2f); }
        }
        if (down) { c1 = ControlPaint.Dark(c1, 0.06f); c2 = ControlPaint.Dark(c2, 0.06f); }
        if (!Enabled) { c1 = c2 = Color.FromArgb(28, 30, 44); bd = Color.FromArgb(44, 48, 66); fg = Color.FromArgb(110, 116, 138); }
        RectangleF r = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 3f);
        using (GraphicsPath p = Round(r, 10f))
        {
            using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(0, -1, Width, Height + 2), c1, c2, 90f)) g.FillPath(br, p);
            using (Pen hl = new Pen(Color.FromArgb(Kind == 0 ? 40 : 90, 255, 255, 255))) g.DrawLine(hl, r.X + 7, r.Y + 1.5f, r.Right - 7, r.Y + 1.5f);
            using (Pen pn = new Pen(bd)) g.DrawPath(pn, p);
        }
        Rectangle tr = new Rectangle(0, 0, Width, Height - 2);
        if (Led)
        {
            float cy = (Height - 2) / 2f; Color lc = On ? Color.FromArgb(84, 238, 150) : Color.FromArgb(112, 114, 140);
            if (On) using (Brush gl = new SolidBrush(Color.FromArgb(60, lc))) g.FillEllipse(gl, 10, cy - 9, 18, 18);
            using (Brush lb = new SolidBrush(lc)) g.FillEllipse(lb, 14, cy - 5, 10, 10);
            tr = new Rectangle(22, 0, Width - 26, Height - 2);
        }
        Font ft = Kind == 0 ? Font : new Font(Font, FontStyle.Bold);
        if (!string.IsNullOrEmpty(Glyph) && Theme.GlyphFont != null)
        {
            Size ts = TextRenderer.MeasureText(Text, ft); int gw = 16, total = gw + 6 + ts.Width;
            int x0 = Math.Max(tr.X + 6, tr.X + (tr.Width - total) / 2);
            TextRenderer.DrawText(g, Glyph, Theme.GlyphFont, new Rectangle(x0, tr.Y, gw, tr.Height), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Text, ft, new Rectangle(x0 + gw + 6, tr.Y, Math.Max(1, tr.Right - (x0 + gw + 6) - 4), tr.Height), fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else TextRenderer.DrawText(g, Text, ft, tr, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Kind != 0) ft.Dispose();
    }
}

// Fenetre "Plus d'options" : touches par perso et rangement des fenetres.
// ---------------------------------------------------------------- Compteur de degats
// Lit le journal de chat que Wakfu ecrit sur le PC (lecture seule). Rien n'est envoye au jeu.
public class MeterRow
{
    public string Name; public long Dmg, Heal, Taken, Armor, SumDmg; public int Hits; public bool Cast;
    public Dictionary<string, long> Spells = new Dictionary<string, long>();
    public MeterRow Copy() { MeterRow r = (MeterRow)MemberwiseClone(); r.Spells = new Dictionary<string, long>(Spells); return r; }
    public void AddSpell(string label, long n) { if (string.IsNullOrEmpty(label)) label = "?"; long v; Spells.TryGetValue(label, out v); Spells[label] = v + n; }
    public void Merge(MeterRow o)
    {
        Dmg += o.Dmg; SumDmg += o.SumDmg; Heal += o.Heal; Taken += o.Taken; Armor += o.Armor; Hits += o.Hits; Cast |= o.Cast;
        foreach (KeyValuePair<string, long> kv in o.Spells) AddSpell(kv.Key, kv.Value);
    }
    public List<KeyValuePair<string, long>> TopSpells()
    {
        List<KeyValuePair<string, long>> l = new List<KeyValuePair<string, long>>(Spells);
        l.Sort((a, b) => b.Value.CompareTo(a.Value));
        if (l.Count > 5) l.RemoveRange(5, l.Count - 5);
        return l;
    }
}

// Donnees officielles du jeu (https://wakfu.cdn.ankama.com/gamedata), sous licence Ankama :
// telechargees sur le PC de chaque joueur (jamais redistribuees), puis resumees dans un petit index.
public static class GameData
{
    public class Info { public int Rarity, Level; public bool Equip; public string Uses = ""; }
    static Dictionary<string, Info> map = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
    static readonly object L = new object();
    public static volatile string Status = "pas encore téléchargées";
    public static string Version = "";
    public static int Count { get { lock (L) return map.Count; } }
    public const string Copyright = "WAKFU MMORPG : © 2012-2026 Ankama Studio. Tous droits réservés.";
    public static readonly string[] RarityName = { "Commun", "Commun", "Rare", "Mythique", "Légendaire", "Relique", "Épique", "Souvenir" };
    static string Dir { get { return Path.Combine(Settings.Dir, "gamedata"); } }
    public static Color RarityColor(int r)
    {
        switch (r)
        {
            case 2: return Color.FromArgb(110, 220, 110);
            case 3: return Color.FromArgb(255, 160, 70);
            case 4: return Color.FromArgb(255, 220, 80);
            case 5: return Color.FromArgb(190, 120, 255);
            case 6: return Color.FromArgb(255, 100, 200);
            case 7: return Color.FromArgb(110, 200, 255);
            default: return Color.FromArgb(225, 228, 240);
        }
    }
    public static Info Get(string name) { if (name == null) return null; lock (L) { Info i; return map.TryGetValue(name.Trim(), out i) ? i : null; } }

    public static void LoadLocal()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            string[] f = Directory.GetFiles(Dir, "index-*.txt"); if (f.Length == 0) return;
            Array.Sort(f); string p = f[f.Length - 1];
            Dictionary<string, Info> m = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
            {
                string[] q = line.Split('\t'); if (q.Length < 5) continue;
                Info i = new Info(); int.TryParse(q[1], out i.Rarity); int.TryParse(q[2], out i.Level); i.Equip = q[3] == "1"; i.Uses = q[4];
                m[q[0]] = i;
            }
            lock (L) map = m;
            Version = Path.GetFileNameWithoutExtension(p).Substring(6);
            Status = "version " + Version + " · " + m.Count.ToString("#,0", new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " " }) + " objets";
        }
        catch { }
    }

    static object Json(System.Net.WebClient wc, string url)
    {
        System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer(); js.MaxJsonLength = int.MaxValue;
        return js.DeserializeObject(wc.DownloadString(url));
    }
    static Dictionary<string, object> D(object o, string k) { Dictionary<string, object> d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
    static int I(object o, string k) { Dictionary<string, object> d = o as Dictionary<string, object>; object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return 0; try { return Convert.ToInt32(v); } catch { return 0; } }
    static string Fr(object o) { Dictionary<string, object> t = D(o, "title"); object v; return t != null && t.TryGetValue("fr", out v) && v != null ? v.ToString().Trim() : null; }

    // Telecharge la version courante si l'index local n'est pas a jour.
    public static void Update(bool force)
    {
        try
        {
            System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;
            using (System.Net.WebClient wc = new System.Net.WebClient())
            {
                wc.Encoding = Encoding.UTF8; wc.Headers.Add("User-Agent", "WakfuFocus");
                const string B = "https://wakfu.cdn.ankama.com/gamedata/";
                object cfg = Json(wc, B + "config.json"); string ver = null;
                Dictionary<string, object> cd = cfg as Dictionary<string, object>; if (cd != null && cd.ContainsKey("version")) ver = cd["version"].ToString();
                if (string.IsNullOrEmpty(ver)) return;
                string idx = Path.Combine(Dir, "index-" + ver + ".txt");
                if (!force && File.Exists(idx)) { if (Version != ver) LoadLocal(); return; }
                Status = "téléchargement de la version " + ver + "…";
                Dictionary<int, string> cat = new Dictionary<int, string>();
                foreach (object o in (object[])Json(wc, B + ver + "/recipeCategories.json")) { string n = Fr(o); if (n != null) cat[I(D(o, "definition"), "id")] = n; }
                Dictionary<int, int> recCat = new Dictionary<int, int>();
                foreach (object o in (object[])Json(wc, B + ver + "/recipes.json")) recCat[I(o, "id")] = I(o, "categoryId");
                Dictionary<int, Dictionary<string, int>> uses = new Dictionary<int, Dictionary<string, int>>();
                foreach (object o in (object[])Json(wc, B + ver + "/recipeIngredients.json"))
                {
                    int it = I(o, "itemId"), c; string cn;
                    if (!recCat.TryGetValue(I(o, "recipeId"), out c) || !cat.TryGetValue(c, out cn)) continue;
                    Dictionary<string, int> u; if (!uses.TryGetValue(it, out u)) uses[it] = u = new Dictionary<string, int>();
                    int k; u.TryGetValue(cn, out k); u[cn] = k + 1;
                }
                Dictionary<string, Info> m = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
                Action<int, string, int, int, bool> Add = (id, name, rar, lvl, eq) =>
                {
                    if (string.IsNullOrEmpty(name)) return;
                    Info i = new Info(); i.Rarity = rar; i.Level = lvl; i.Equip = eq;
                    Dictionary<string, int> u; if (uses.TryGetValue(id, out u)) { List<KeyValuePair<string, int>> l = new List<KeyValuePair<string, int>>(u); l.Sort((a, b) => b.Value.CompareTo(a.Value)); List<string> s = new List<string>(); foreach (KeyValuePair<string, int> kv in l) s.Add(kv.Key + " ×" + kv.Value); i.Uses = string.Join(", ", s.ToArray()); }
                    Info old; if (m.TryGetValue(name, out old)) { if (old.Rarity >= rar && old.Uses.Length >= i.Uses.Length) return; if (old.Uses.Length > i.Uses.Length) i.Uses = old.Uses; }
                    m[name] = i;
                };
                foreach (object o in (object[])Json(wc, B + ver + "/jobsItems.json")) { Dictionary<string, object> d = D(o, "definition"); Add(I(d, "id"), Fr(o), I(d, "rarity"), I(d, "level"), false); }
                foreach (object o in (object[])Json(wc, B + ver + "/items.json")) { Dictionary<string, object> it = D(D(o, "definition"), "item"); Add(I(it, "id"), Fr(o), I(D(it, "baseParameters"), "rarity"), I(it, "level"), true); }
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, Info> kv in m) lines.Add(kv.Key.Replace("\t", " ") + "\t" + kv.Value.Rarity + "\t" + kv.Value.Level + "\t" + (kv.Value.Equip ? 1 : 0) + "\t" + kv.Value.Uses);
                foreach (string f in Directory.GetFiles(Dir, "index-*.txt")) try { File.Delete(f); } catch { }
                File.WriteAllLines(idx, lines.ToArray(), Encoding.UTF8);
                LoadLocal();
            }
        }
        catch (Exception ex) { if (Count == 0) Status = "indisponibles (" + ex.Message + ")"; }
    }
}

public class CharStat
{
    public string Name; public long Dmg, Heal, Armor, Taken, Hits;
    public List<KeyValuePair<string, long>> Spells = new List<KeyValuePair<string, long>>();
    public long Get(int k) { return k == 0 ? Dmg : k == 1 ? Heal : k == 2 ? Armor : Taken; }
}

public class FightRecord
{
    public DateTime When; public int Secs; public long TeamDmg, Xp, Kamas, Items; public string Best = ""; public long BestDmg;
    public List<CharStat> Chars = new List<CharStat>();                                          // detail par perso (combats recents)
    public List<KeyValuePair<string, long>> Foes = new List<KeyValuePair<string, long>>();       // monstres (degats subis)
    public string Title { get { if (Foes.Count == 0) return "Combat"; string t = Foes[0].Key; if (Foes.Count > 1) t += " + " + (Foes.Count - 1); return t; } }
    static string PackChars(List<CharStat> l)
    {
        StringBuilder b = new StringBuilder();
        foreach (CharStat c in l)
        {
            b.Append(B(c.Name)).Append('*').Append(c.Dmg).Append('*').Append(c.Heal).Append('*').Append(c.Armor).Append('*').Append(c.Taken).Append('*').Append(c.Hits).Append('*');
            foreach (KeyValuePair<string, long> kv in c.Spells) b.Append(B(kv.Key)).Append('~').Append(kv.Value).Append(',');
            b.Append(';');
        }
        return b.ToString();
    }
    static List<CharStat> UnpackChars(string x)
    {
        List<CharStat> l = new List<CharStat>();
        foreach (string e in x.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string[] q = e.Split('*'); CharStat c = new CharStat(); c.Name = U(q[0]); c.Dmg = long.Parse(q[1]); c.Heal = long.Parse(q[2]); c.Armor = long.Parse(q[3]); c.Taken = long.Parse(q[4]); c.Hits = long.Parse(q[5]);
                if (q.Length > 6) foreach (string sp in q[6].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) { string[] z = sp.Split('~'); c.Spells.Add(new KeyValuePair<string, long>(U(z[0]), long.Parse(z[1]))); }
                l.Add(c);
            }
            catch { }
        }
        return l;
    }
    public List<KeyValuePair<string, long>> Team = new List<KeyValuePair<string, long>>();
    public List<KeyValuePair<string, long>> Loot = new List<KeyValuePair<string, long>>();
    static string B(string x) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(x)); }
    static string U(string x) { return Encoding.UTF8.GetString(Convert.FromBase64String(x)); }
    static string Pack(List<KeyValuePair<string, long>> l) { StringBuilder b = new StringBuilder(); foreach (KeyValuePair<string, long> kv in l) b.Append(B(kv.Key)).Append('*').Append(kv.Value).Append(';'); return b.ToString(); }
    static List<KeyValuePair<string, long>> Unpack(string x) { List<KeyValuePair<string, long>> l = new List<KeyValuePair<string, long>>(); foreach (string e in x.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) { string[] q = e.Split('*'); l.Add(new KeyValuePair<string, long>(U(q[0]), long.Parse(q[1]))); } return l; }
    public string Serialize() { return When.Ticks + "|" + Secs + "|" + TeamDmg + "|" + Xp + "|" + Kamas + "|" + Items + "|" + Pack(Team) + "|" + Pack(Loot) + "|" + Pack(Foes) + "|" + PackChars(Chars); }
    public static FightRecord Parse(string line)
    {
        try
        {
            string[] p = line.Split('|'); FightRecord f = new FightRecord();
            f.When = new DateTime(long.Parse(p[0])); f.Secs = int.Parse(p[1]); f.TeamDmg = long.Parse(p[2]); f.Xp = long.Parse(p[3]); f.Kamas = long.Parse(p[4]); f.Items = long.Parse(p[5]);
            f.Team = Unpack(p[6]); f.Loot = Unpack(p[7]);
            if (p.Length > 8) f.Foes = Unpack(p[8]);
            if (p.Length > 9) f.Chars = UnpackChars(p[9]);
            if (f.Team.Count > 0) { f.Best = f.Team[0].Key; f.BestDmg = f.Team[0].Value; }
            return f;
        }
        catch { return null; }
    }
}

public class XpRow { public string Name; public long Gained, Remaining; public XpRow Copy() { return (XpRow)MemberwiseClone(); } }

public class FightStats
{
    public Dictionary<string, MeterRow> Rows = new Dictionary<string, MeterRow>();
    public bool Active, Ended; public string Caster, CastSpell;
    public Func<string, bool> IsAlly; // tes persos : les coups entre eux ne comptent pas comme degats
    // Qui a cree quoi pendant le combat : invocations, etats (poisons...), sorts deja lances.
    Dictionary<string, string> summonOwner = new Dictionary<string, string>(), effectOwner = new Dictionary<string, string>();
    static System.Text.RegularExpressions.Regex Rx(string p) { return new System.Text.RegularExpressions.Regex(p); }
    static readonly System.Text.RegularExpressions.Regex CastRx = Rx(@"^(.+?) lance le sort (.+?)(?: \(Critiques\))?$");
    static readonly System.Text.RegularExpressions.Regex SummonRx = Rx(@"^(.+?)\s?: (?:Invoque|Pose) un\(e\) (.+?)\s*$");
    static readonly System.Text.RegularExpressions.Regex PvRx = Rx(@"^(.+?)\s?: ([+-])([\d\s  ]+) PV\b\s*(.*)$");
    static readonly System.Text.RegularExpressions.Regex ArmRx = Rx(@"^(.+?)\s?: ([\d\s  ]+) Armure\s*(.*)$");
    static readonly System.Text.RegularExpressions.Regex StateRx = Rx(@"^(.+?)\s?: (.+?) \((?:Niv\. \d+|[+-]\d+ Niv\.)\)(.*)$");
    static readonly System.Text.RegularExpressions.Regex CreatureRx = Rx(@"^(.+?)\s?: Invoque une cr\u00e9ature du Gobgob");
    string pendingCreature;
    static readonly System.Text.RegularExpressions.Regex TurnEndRx = Rx(@"secondes? reportées? pour le tour suivant");
    static readonly System.Text.RegularExpressions.Regex ParRx = Rx(@"\(([^()]*)\)");
    static readonly List<string> NotSource = new List<string>(new string[] { "feu", "eau", "terre", "air", "neutre", "lumière", "stasis", "parade !", "critiques", "critique" });

    MeterRow Row(string n) { MeterRow r; if (!Rows.TryGetValue(n, out r)) { r = new MeterRow(); r.Name = n; Rows[n] = r; } return r; }
    public static long Num(string s) { long v = 0; foreach (char c in s) if (c >= '0' && c <= '9') v = v * 10 + (c - '0'); return v; }
    static string Norm(string s) { return s.Trim().ToLowerInvariant(); }

    // Une invocation est comptee pour son invocateur.
    string Owner(string name)
    {
        for (int i = 0; i < 5; i++) { string o; if (!summonOwner.TryGetValue(Norm(name), out o) || o == name) break; name = o; }
        return name;
    }

    // Le nom entre parentheses a la fin d'une ligne : "(Terre) (Terrain infecte)" -> "Terrain infecte".
    static string SourceTag(string tail)
    {
        System.Text.RegularExpressions.MatchCollection mc = ParRx.Matches(tail);
        for (int i = mc.Count - 1; i >= 0; i--) { string v = mc[i].Groups[1].Value.Trim(); if (v.Length > 0 && !NotSource.Contains(v.ToLowerInvariant())) return v; }
        return null;
    }

    string SourceOwner(string src)
    {
        string k = Norm(src), by;
        if (summonOwner.TryGetValue(k, out by) || effectOwner.TryGetValue(k, out by)) return Owner(by);
        return null;
    }

    // Auteur d'un effet : la source nommee si on la connait, sinon le dernier lanceur du tour en cours.
    string Author(string tail, out bool summon)
    {
        summon = false; string src = SourceTag(tail), by;
        if (src != null)
        {
            if (summonOwner.TryGetValue(Norm(src), out by)) { summon = true; return Owner(by); }
            if (effectOwner.TryGetValue(Norm(src), out by)) { string o = Owner(by); summon = o != by; return o; }
        }
        if (Caster != null) { string o = Owner(Caster); summon = o != Caster; return o; }
        return null;
    }
    string Author(string tail) { bool sm; return Author(tail, out sm); }

    public void Feed(string msg)
    {
        if (msg.StartsWith("Combat termin")) { if (Active) { Active = false; Ended = true; } return; }
        System.Text.RegularExpressions.Match m = CastRx.Match(msg);
        if (m.Success)
        {
            if (!Active) { Rows.Clear(); summonOwner.Clear(); effectOwner.Clear(); pendingCreature = null; Active = true; Ended = false; }
            Caster = m.Groups[1].Value.Trim(); CastSpell = m.Groups[2].Value.Trim();
            effectOwner[Norm(CastSpell)] = Caster;
            Row(Owner(Caster)).Cast = true; return;
        }
        if (!Active) return;
        // Creature du Gobgob : nommee par la ligne qui suit son invocation.
        if (pendingCreature != null) { int c = msg.IndexOf(": "); if (c > 0) { string nm = msg.Substring(0, c).Trim(); if (nm != pendingCreature) summonOwner[Norm(nm)] = pendingCreature; } pendingCreature = null; }
        System.Text.RegularExpressions.Match cr = CreatureRx.Match(msg); if (cr.Success) { pendingCreature = cr.Groups[1].Value.Trim(); return; }
        if (TurnEndRx.IsMatch(msg)) { Caster = null; CastSpell = null; return; }
        m = SummonRx.Match(msg);
        if (m.Success) { summonOwner[Norm(m.Groups[2].Value)] = m.Groups[1].Value.Trim(); return; }
        m = PvRx.Match(msg);
        if (m.Success)
        {
            string tail = m.Groups[4].Value, target = m.Groups[1].Value.Trim(), victim = Owner(target), who = null; bool viaS; who = Author(tail, out viaS); long n = Num(m.Groups[3].Value);
            if (m.Groups[2].Value == "-")
            {
                if (victim == target && who != victim) Row(victim).Taken += n;
                if (who == null || who == victim || (IsAlly != null && IsAlly(who) && IsAlly(victim))) return;
                MeterRow r = Row(who); r.Dmg += n; r.Hits++; if (viaS) r.SumDmg += n; r.AddSpell(SourceTag(tail) ?? CastSpell, n);
            }
            else if (who != null) Row(who).Heal += n;
            return;
        }
        m = ArmRx.Match(msg);
        if (m.Success) { string who = Author(m.Groups[3].Value); if (who != null) Row(who).Armor += Num(m.Groups[2].Value); return; }
        m = StateRx.Match(msg);
        if (m.Success)
        {
            string src = SourceTag(m.Groups[3].Value), known = src != null ? SourceOwner(src) : null, by = known ?? Caster;
            if (by != null)
            {
                effectOwner[Norm(m.Groups[2].Value)] = by;
                if (src != null && known == null && !Rows.ContainsKey(src)) effectOwner[Norm(src)] = by;
            }
        }
    }
}

public class Meter
{
    public readonly object Lock = new object();
    FightStats raw = new FightStats(), dedup = new FightStats();
    List<KeyValuePair<long, string>> pend = new List<KeyValuePair<long, string>>();
    Dictionary<string, MeterRow> session = new Dictionary<string, MeterRow>();
    Dictionary<string, XpRow> xp = new Dictionary<string, XpRow>();
    Dictionary<string, long> loot = new Dictionary<string, long>();
    long kamas, kamasAll; double kOff;
    public volatile bool KamasAll; // false = kamas des combats seulement ; true = solde (gains - pertes, ventes comprises)
    // Combat en cours / termine : pour le resume et l'historique
    long fsKamas, fsXp; Dictionary<string, long> fsLoot = new Dictionary<string, long>(); DateTime fsTime = DateTime.UtcNow, pendingEnd = DateTime.MinValue; List<MeterRow> endRows;
    public DateTime LastEnd = DateTime.MinValue;
    public DateTime FightStart { get { return fsTime; } }
    public DateTime Now { get { return Clock(); } }
    public Func<DateTime> Clock = delegate { return DateTime.UtcNow; };
    public List<FightRecord> History = new List<FightRecord>();
    public string HistPath = Path.Combine(Settings.Dir, "historique.txt");
    List<string> alerts = new List<string>(); Dictionary<string, DateTime> alertSeen = new Dictionary<string, DateTime>();
    Func<string, bool> ally = delegate { return true; };
    DateTime start = DateTime.UtcNow;
    int total, matched; bool lastDual;
    public volatile bool Run; public volatile string LogPath;
    public Func<string, bool> IsAlly { set { raw.IsAlly = value; dedup.IsAlly = value; ally = value; } }
    static readonly System.Text.RegularExpressions.Regex LineRx = new System.Text.RegularExpressions.Regex(@"(\d\d):(\d\d):(\d\d),(\d{3}).*?- \[Information \(combat\)\] (.*)$");
    static readonly System.Text.RegularExpressions.Regex JeuRx = new System.Text.RegularExpressions.Regex(@"- \[Information \(jeu\)\] (.*)$");
    static readonly System.Text.RegularExpressions.Regex KamasRx = new System.Text.RegularExpressions.Regex(@"^Vous avez gagn\u00e9 ([\d\s\u00a0\u202f]+) kamas\.");
    static readonly System.Text.RegularExpressions.Regex KamasLossRx = new System.Text.RegularExpressions.Regex(@"^Vous avez perdu ([\d\s\u00a0\u202f]+) kamas\.");
    static readonly System.Text.RegularExpressions.Regex LootRx = new System.Text.RegularExpressions.Regex(@"^Vous avez ramass\u00e9 (\d+)x (.+?)\s*\.?\s*$");
    static readonly System.Text.RegularExpressions.Regex XpRx = new System.Text.RegularExpressions.Regex(@"^(.+?) : \+([\d\s  ]+) points d'XP\.(?:.*Prochain niveau dans : ([\d\s  ]+))?");

    // Avec deux clients ouverts, chaque ligne est ecrite deux fois : on apparie chaque ligne
    // avec sa copie (moins de 2 s d'ecart) et on ne compte la paire qu'une fois.
    long lastEndT = -1, curStartT = -1, lastStartT = -1; FightRecord ready, lastRec; DateTime lastGain = DateTime.MinValue;
    public volatile bool LastRecChanged;
    public static StringBuilder Trace;
    static string TS(long t) { return t < 0 ? "-" : TimeSpan.FromMilliseconds(t).ToString(@"hh\:mm\:ss\.fff"); }
    static readonly System.Text.RegularExpressions.Regex TimeRx = new System.Text.RegularExpressions.Regex(@"^(\d\d):(\d\d):(\d\d),(\d{3})");
    static long T(string line) { System.Text.RegularExpressions.Match m = TimeRx.Match(line); if (!m.Success) return -1; return ((long.Parse(m.Groups[1].Value) * 60 + long.Parse(m.Groups[2].Value)) * 60 + long.Parse(m.Groups[3].Value)) * 1000 + long.Parse(m.Groups[4].Value); }
    // Une ligne ecrite en retard par l'autre client, mais qui date du dernier combat deja resume ?
    bool LateForLast(long t) { return lastRec != null && pendingEnd == DateTime.MinValue && t >= 0 && lastStartT >= 0 && t >= lastStartT && t <= lastEndT + 1500; }
    long CountXp(string msg)
    {
        System.Text.RegularExpressions.Match x = XpRx.Match(msg);
        if (!x.Success) return 0;
        string n = x.Groups[1].Value.Trim(); XpRow r;
        if (!xp.TryGetValue(n, out r)) { r = new XpRow(); r.Name = n; xp[n] = r; }
        r.Gained += FightStats.Num(x.Groups[2].Value);
        if (x.Groups[3].Success) r.Remaining = FightStats.Num(x.Groups[3].Value);
        lastGain = Clock();
        return FightStats.Num(x.Groups[2].Value);
    }
    public void FeedLine(string line)
    {
        System.Text.RegularExpressions.Match m = LineRx.Match(line);
        if (!m.Success) { FeedJeu(line); return; }
        long t = ((long.Parse(m.Groups[1].Value) * 60 + long.Parse(m.Groups[2].Value)) * 60 + long.Parse(m.Groups[3].Value)) * 1000 + long.Parse(m.Groups[4].Value);
        string msg = m.Groups[5].Value.TrimEnd();
        lock (Lock)
        {
            // Avec deux clients, l'un ecrit parfois ses lignes en retard, apres la fin du combat :
            // ces lignes appartiennent au combat termine (deja compte par l'autre client) -> on les ignore.
            // Seule l'XP est propre a chaque client : on la garde.
            if (lastEndT >= 0 && t <= lastEndT + 1500 && t >= lastEndT - 600000 && (!raw.Active || t < curStartT))
            {
                long g = CountXp(msg);
                if (g > 0 && LateForLast(t)) { lastRec.Xp += g; SaveHistory(); LastRecChanged = true; }
                return;
            }
            bool was = raw.Active;
            raw.Feed(msg);
            if (raw.Active && !was)
            {
                if (Trace != null) Trace.AppendLine("START " + TS(t) + " pending=" + (pendingEnd != DateTime.MinValue) + " lastEnd=" + TS(lastEndT) + " msg=" + msg);
                if (pendingEnd != DateTime.MinValue) { ready = Build(); pendingEnd = DateTime.MinValue; }
                total = 0; matched = 0; curStartT = t;
                fsKamas = kamas; fsLoot = new Dictionary<string, long>(loot); fsTime = Clock(); fsXp = 0; foreach (XpRow q in xp.Values) fsXp += q.Gained;
            }
            pend.RemoveAll(p => Math.Abs(t - p.Key) > 4000);
            total++;
            int i = pend.FindIndex(p => p.Value == msg);
            if (i >= 0) { pend.RemoveAt(i); matched++; }
            else
            {
                pend.Add(new KeyValuePair<long, string>(t, msg));
                dedup.Feed(msg);
                CountXp(msg);
            }
            // Fin du combat : on l'ajoute au total de la session.
            if (was && !raw.Active)
                foreach (MeterRow r in (Dual ? dedup : raw).Rows.Values)
                { MeterRow s; if (session.TryGetValue(r.Name, out s)) s.Merge(r); else session[r.Name] = r.Copy(); }
            if (was && !raw.Active)
            {
                Save(); LastEnd = Clock(); pendingEnd = Clock(); lastEndT = t; lastStartT = curStartT; if (Trace != null) Trace.AppendLine("END " + TS(t) + " start=" + TS(curStartT));
                endRows = new List<MeterRow>(); foreach (MeterRow r in (Dual ? dedup : raw).Rows.Values) endRows.Add(r.Copy());
            }
        }
    }

    // Kamas et butin : chaque client ecrit seulement ce que gagnent SES personnages
    // ("Vous avez ..."), une ligne par perso. Rien a dedoublonner : on additionne tout.
    static readonly System.Text.RegularExpressions.Regex ChanRx = new System.Text.RegularExpressions.Regex(@"- \[([^\]]+)\] (.*)$");
    static readonly System.Text.RegularExpressions.Regex PrivRx = new System.Text.RegularExpressions.Regex(@"priv|chuchot|whisper", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly System.Text.RegularExpressions.Regex TradeRx = new System.Text.RegularExpressions.Regex(@"(propos|demande|souhaite)\w*.{0,40}\u00e9change|vous invite \u00e0|invitation", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    void Alert(string txt)
    {
        DateTime seen; if (alertSeen.TryGetValue(txt, out seen) && (DateTime.UtcNow - seen).TotalSeconds < 3) return;
        alertSeen[txt] = DateTime.UtcNow; if (alertSeen.Count > 200) alertSeen.Clear();
        alerts.Add(txt);
    }
    public volatile int RareMin = 4;
    public List<string> TakeAlerts() { lock (Lock) { List<string> r = alerts; alerts = new List<string>(); return r; } }

    void FeedJeu(string line)
    {
        System.Text.RegularExpressions.Match ch = ChanRx.Match(line);
        if (ch.Success)
        {
            string chan = ch.Groups[1].Value, txt = ch.Groups[2].Value.Trim();
            lock (Lock)
            {
                if (PrivRx.IsMatch(chan)) Alert("Message priv\u00e9 : " + txt);
                else if ((chan.StartsWith("Information (jeu)") || chan.StartsWith("Messages")) && !txt.StartsWith("Vous ") && TradeRx.IsMatch(txt)) Alert(txt);
            }
        }
        System.Text.RegularExpressions.Match j = JeuRx.Match(line);
        if (!j.Success) return;
        string msg = j.Groups[1].Value.TrimEnd();
        lock (Lock)
        {
            System.Text.RegularExpressions.Match k = KamasRx.Match(msg);
            long lt = T(line);
            if (k.Success)
            {
                long v = FightStats.Num(k.Groups[1].Value); kamasAll += v;
                // kamas de combat : pendant le combat, ou dans les 20 s qui suivent sa fin (ecran de victoire)
                bool fightK = raw.Active || (lastEndT >= 0 && lt >= 0 && lt >= lastEndT - 1000 && lt - lastEndT <= 20000);
                if (!fightK) return;
                kamas += v; lastGain = Clock();
                if (Trace != null) Trace.AppendLine("KAMAS " + TS(lt) + " +" + v + " late=" + LateForLast(lt) + " lastRec=" + (lastRec != null) + " pend=" + (pendingEnd != DateTime.MinValue) + " ls=" + TS(lastStartT) + " le=" + TS(lastEndT) + " active=" + raw.Active);
                if (LateForLast(lt)) { lastRec.Kamas += v; SaveHistory(); LastRecChanged = true; }
                return;
            }
            System.Text.RegularExpressions.Match kl = KamasLossRx.Match(msg);
            if (kl.Success) { kamasAll -= FightStats.Num(kl.Groups[1].Value); return; }
            System.Text.RegularExpressions.Match l = LootRx.Match(msg);
            if (l.Success)
            {
                string n = l.Groups[2].Value.Trim(); long c, q = long.Parse(l.Groups[1].Value); loot.TryGetValue(n, out c); loot[n] = c + q; lastGain = Clock();
                if (LateForLast(lt))
                {
                    lastRec.Items += q; int ix = lastRec.Loot.FindIndex(e => e.Key == n);
                    if (ix >= 0) lastRec.Loot[ix] = new KeyValuePair<string, long>(n, lastRec.Loot[ix].Value + q); else lastRec.Loot.Add(new KeyValuePair<string, long>(n, q));
                    lastRec.Loot.Sort((a, b2) => b2.Value.CompareTo(a.Value)); SaveHistory(); LastRecChanged = true;
                }
                GameData.Info gi = GameData.Get(n);
                if (gi != null && gi.Rarity >= RareMin && gi.Rarity <= 7) Alert("\u0001" + n + "\u0002" + GameData.RarityName[gi.Rarity] + (gi.Level > 0 ? ", niveau " + gi.Level : ""));
            }
        }
    }

    // Resume du combat : attendu 2,5 s apres la fin (l'XP, les kamas et le butin arrivent juste apres).
    // Resume du combat : on attend que les deux clients aient ecrit l'XP, les kamas et le butin
    // (plus rien de nouveau pendant 4 s), 30 s au maximum.
    public FightRecord TakeSummary()
    {
        lock (Lock)
        {
            FightRecord f = null;
            if (ready != null) { f = ready; ready = null; }
            else
            {
                if (pendingEnd == DateTime.MinValue || raw.Active) return null;
                double since = (Clock() - pendingEnd).TotalSeconds, quiet = (Clock() - (lastGain > pendingEnd ? lastGain : pendingEnd)).TotalSeconds;
                if (since < 30 && (since < 2.5 || quiet < 4)) return null;
                pendingEnd = DateTime.MinValue; f = Build();
            }
            if (f == null) return null;
            lastRec = f; if (Trace != null) Trace.AppendLine("SUMMARY kamas=" + f.Kamas + " xp=" + f.Xp);
            History.Insert(0, f); if (History.Count > 50) History.RemoveRange(50, History.Count - 50);
            SaveHistory();
            return f;
        }
    }

    FightRecord Build()
    {
        FightRecord f = new FightRecord(); f.When = DateTime.Now; f.Secs = (int)(LastEnd - fsTime).TotalSeconds;
        long xs = 0; foreach (XpRow q in xp.Values) xs += q.Gained; f.Xp = Math.Max(0, xs - fsXp);
        f.Kamas = Math.Max(0, kamas - fsKamas);
        foreach (KeyValuePair<string, long> kv in loot) { long b; fsLoot.TryGetValue(kv.Key, out b); if (kv.Value > b) { f.Loot.Add(new KeyValuePair<string, long>(kv.Key, kv.Value - b)); f.Items += kv.Value - b; } }
        f.Loot.Sort((a, b2) => b2.Value.CompareTo(a.Value));
        if (endRows != null) foreach (MeterRow r in endRows)
        {
            if (ally(r.Name))
            {
                if (r.Dmg > 0) { f.Team.Add(new KeyValuePair<string, long>(r.Name, r.Dmg)); f.TeamDmg += r.Dmg; }
                if (r.Dmg > 0 || r.Heal > 0 || r.Armor > 0 || r.Taken > 0)
                {
                    CharStat c = new CharStat(); c.Name = r.Name; c.Dmg = r.Dmg; c.Heal = r.Heal; c.Armor = r.Armor; c.Taken = r.Taken; c.Hits = r.Hits;
                    List<KeyValuePair<string, long>> sp = new List<KeyValuePair<string, long>>(r.Spells); sp.Sort((a, b2) => b2.Value.CompareTo(a.Value));
                    if (sp.Count > 12) sp.RemoveRange(12, sp.Count - 12); c.Spells = sp; f.Chars.Add(c);
                }
            }
            else if (r.Taken > 0) f.Foes.Add(new KeyValuePair<string, long>(r.Name, r.Taken));
        }
        f.Foes.Sort((a, b2) => b2.Value.CompareTo(a.Value));
        f.Chars.Sort((a, b2) => b2.Dmg.CompareTo(a.Dmg));
        f.Team.Sort((a, b2) => b2.Value.CompareTo(a.Value));
        if (f.Team.Count > 0) { f.Best = f.Team[0].Key; f.BestDmg = f.Team[0].Value; }
        if (f.TeamDmg == 0 && f.Xp == 0 && f.Kamas == 0 && f.Items == 0) return null;
        return f;
    }

    public void SaveHistory()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(HistPath)); List<string> l = new List<string>(); lock (Lock) foreach (FightRecord f in History) l.Add(f.Serialize()); File.WriteAllLines(HistPath, l.ToArray()); } catch { }
    }
    public void LoadHistory()
    {
        try { if (!File.Exists(HistPath)) return; lock (Lock) { History.Clear(); foreach (string l in File.ReadAllLines(HistPath)) { FightRecord f = FightRecord.Parse(l); if (f != null) History.Add(f); } } } catch { }
    }
    public List<FightRecord> HistorySnapshot() { lock (Lock) return new List<FightRecord>(History); }
    public void ClearHistory() { lock (Lock) History.Clear(); SaveHistory(); }

    public long KamasSnapshot(out double hours, out List<KeyValuePair<string, long>> top, out long items)
    {
        lock (Lock)
        {
            hours = baseHours + (DateTime.UtcNow - start).TotalHours - kOff; if (hours < 0) hours = 0;
            top = new List<KeyValuePair<string, long>>(loot);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));
            items = 0; foreach (long v in loot.Values) items += v;
            return KamasAll ? kamasAll : kamas;
        }
    }

    public bool FightActive { get { lock (Lock) return raw.Active; } }
    public bool Dual { get { if (total >= 6) lastDual = matched * 2 >= total * 0.7; return lastDual; } }

    public string SavePath = Path.Combine(Settings.Dir, "compteur.txt");
    public bool Persist; double baseHours;
    public double DemoHours { set { baseHours = value; start = DateTime.UtcNow; } }
    static string B64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }
    static string U64(string s) { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }

    // Sauvegarde du total de la session et de l'XP (a chaque fin de combat et a la fermeture).
    public void Save()
    {
        if (!Persist) return;
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SavePath));
                List<string> l = new List<string>();
                l.Add("h|" + (baseHours + (DateTime.UtcNow - start).TotalHours).ToString(CultureInfo.InvariantCulture));
                foreach (MeterRow r in session.Values)
                {
                    l.Add("d|" + B64(r.Name) + "|" + r.Dmg + "|" + r.Heal + "|" + r.Taken + "|" + r.Armor + "|" + r.Hits + "|" + (r.Cast ? 1 : 0) + "|" + r.SumDmg);
                    foreach (KeyValuePair<string, long> kv in r.Spells) l.Add("s|" + B64(r.Name) + "|" + B64(kv.Key) + "|" + kv.Value);
                }
                foreach (XpRow x in xp.Values) l.Add("x|" + B64(x.Name) + "|" + x.Gained + "|" + x.Remaining);
                l.Add("k|" + kamas); l.Add("ka|" + kamasAll); l.Add("ko|" + kOff.ToString(CultureInfo.InvariantCulture));
                foreach (KeyValuePair<string, long> kv in loot) l.Add("l|" + B64(kv.Key) + "|" + kv.Value);
                File.WriteAllLines(SavePath, l.ToArray());
            }
            catch { }
        }
    }

    public void Load()
    {
        lock (Lock)
        {
            try
            {
                if (!File.Exists(SavePath)) return;
                bool sawK = false;
                foreach (string line in File.ReadAllLines(SavePath))
                {
                    string[] p = line.Split('|');
                    try
                    {
                        if (p[0] == "h") baseHours = double.Parse(p[1], CultureInfo.InvariantCulture);
                        else if (p[0] == "d") { MeterRow r = new MeterRow(); r.Name = U64(p[1]); r.Dmg = long.Parse(p[2]); r.Heal = long.Parse(p[3]); r.Taken = long.Parse(p[4]); r.Armor = long.Parse(p[5]); r.Hits = int.Parse(p[6]); r.Cast = p[7] == "1"; if (p.Length > 8) r.SumDmg = long.Parse(p[8]); session[r.Name] = r; }
                        else if (p[0] == "s") { MeterRow r; if (session.TryGetValue(U64(p[1]), out r)) r.Spells[U64(p[2])] = long.Parse(p[3]); }
                        else if (p[0] == "x") { XpRow x = new XpRow(); x.Name = U64(p[1]); x.Gained = long.Parse(p[2]); x.Remaining = long.Parse(p[3]); xp[x.Name] = x; }
                        else if (p[0] == "k") { kamas = long.Parse(p[1]); sawK = true; }
                        else if (p[0] == "ka") kamasAll = long.Parse(p[1]);
                        else if (p[0] == "ko") kOff = double.Parse(p[1], CultureInfo.InvariantCulture);
                        else if (p[0] == "l") loot[U64(p[1])] = long.Parse(p[2]);
                    }
                    catch { }
                }
                if (!sawK) kOff = baseHours; // les kamas n'etaient pas encore comptes pendant ces heures
                if (kamasAll == 0) kamasAll = kamas;
                start = DateTime.UtcNow;
            }
            catch { }
        }
    }

    public void ResetSession() { lock (Lock) { session.Clear(); xp.Clear(); loot.Clear(); kamas = 0; kamasAll = 0; kOff = 0; start = DateTime.UtcNow; baseHours = 0; } Save(); }

    // Copie de l'etat pour l'affichage : combat en cours, ou total de la session.
    public List<MeterRow> Snapshot(bool sess, out bool active, out bool ended, out bool dual)
    {
        lock (Lock)
        {
            dual = Dual; FightStats f = dual ? dedup : raw;
            active = f.Active; ended = f.Ended;
            Dictionary<string, MeterRow> acc = new Dictionary<string, MeterRow>();
            if (sess) foreach (MeterRow x in session.Values) acc[x.Name] = x.Copy();
            if (!sess || f.Active)
                foreach (MeterRow x in f.Rows.Values) { MeterRow s; if (acc.TryGetValue(x.Name, out s)) s.Merge(x); else acc[x.Name] = x.Copy(); }
            List<MeterRow> r = new List<MeterRow>();
            foreach (MeterRow x in acc.Values) if (x.Cast || x.Dmg > 0 || x.Heal > 0 || x.Armor > 0) r.Add(x);
            r.Sort((a, b) => b.Dmg.CompareTo(a.Dmg));
            return r;
        }
    }

    public List<XpRow> XpSnapshot(out double hours)
    {
        lock (Lock)
        {
            hours = baseHours + (DateTime.UtcNow - start).TotalHours;
            List<XpRow> r = new List<XpRow>();
            foreach (XpRow x in xp.Values) if (x.Gained > 0) r.Add(x.Copy());
            r.Sort((a, b) => b.Gained.CompareTo(a.Gained));
            return r;
        }
    }

    public static string FindLog()
    {
        string ad = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string[] c = {
            Path.Combine(ad, @"zaap2\repositories\production\wakfu\main\windows\logs\logs\wakfu_chat.log"),
            Path.Combine(ad, @"zaap2\repositories\production\wakfu\beta\windows\logs\logs\wakfu_chat.log"),
            Path.Combine(ad, @"zaap\gamesLogs\wakfu\logs\wakfu_chat.log") };
        string best = null; DateTime bt = DateTime.MinValue;
        foreach (string p in c) try { if (File.Exists(p)) { DateTime w = File.GetLastWriteTimeUtc(p); if (w > bt) { bt = w; best = p; } } } catch { }
        return best;
    }

    // Les deux clients Wakfu ecrivent dans le MEME fichier, chacun a sa propre position :
    // ils s'ecrasent mutuellement des lignes. On relit donc regulierement la fin du fichier
    // et on traite toute ligne pas encore vue (meme si elle est apparue "au milieu").
    public void TailLoop()
    {
        string path = null; DateTime nextFind = DateTime.MinValue; bool first = true;
        Dictionary<string, int> seen = new Dictionary<string, int>(); Queue<KeyValuePair<long, string>> order = new Queue<KeyValuePair<long, string>>();
        const int Window = 384 * 1024;
        while (Run)
        {
            try
            {
                if (DateTime.UtcNow >= nextFind) { string p = FindLog(); nextFind = DateTime.UtcNow.AddSeconds(30); if (p != path) { path = p; LogPath = p; first = true; } }
                if (path != null)
                {
                    byte[] buf; long len;
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        len = fs.Length; long from = Math.Max(0, len - Window);
                        fs.Position = from; buf = new byte[len - from]; int n = 0, r; while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                        if (n < buf.Length) Array.Resize(ref buf, n);
                        if (from > 0) { int nl = Array.IndexOf(buf, (byte)10); if (nl >= 0) { byte[] b2 = new byte[buf.Length - nl - 1]; Array.Copy(buf, nl + 1, b2, 0, b2.Length); buf = b2; } }
                    }
                    string txt = Encoding.UTF8.GetString(buf); int last = txt.LastIndexOf('\n');
                    string[] lines = last >= 0 ? txt.Substring(0, last).Split('\n') : new string[0];
                    Dictionary<string, int> cnt = new Dictionary<string, int>();
                    foreach (string raw0 in lines)
                    {
                        string line = raw0.TrimEnd('\r'); long t = T(line); if (t < 0) continue; // ligne abimee par l'autre client
                        int c; cnt.TryGetValue(line, out c); c++; cnt[line] = c;
                        int sn; seen.TryGetValue(line, out sn);
                        if (c > sn)
                        {
                            seen[line] = c; if (sn == 0) order.Enqueue(new KeyValuePair<long, string>(t, line));
                            if (!first) FeedLine(line);
                        }
                    }
                    first = false;
                    // oubli des lignes tres anciennes (plus de 30 min) pour garder une memoire legere
                    while (order.Count > 20000 || (order.Count > 0 && lines.Length > 0 && Math.Abs(T(lines[lines.Length - 1].TrimEnd('\r')) - order.Peek().Key) > 1800000 && !cnt.ContainsKey(order.Peek().Value)))
                    { KeyValuePair<long, string> o = order.Dequeue(); seen.Remove(o.Value); }
                }
            }
            catch { }
            Thread.Sleep(250);
        }
    }

    // Test : rejoue la fin d'un journal et renvoie le dernier combat, la session et l'XP.
    public static string Replay(string path, int n)
    {
        string txt; using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (StreamReader sr = new StreamReader(fs, Encoding.UTF8)) txt = sr.ReadToEnd();
        string[] ls = txt.Split('\n'); Meter mt = new Meter();
        DateTime now = DateTime.Today; mt.Clock = delegate { return now; }; Meter.Trace = new StringBuilder(); mt.HistPath = Path.Combine(Path.GetTempPath(), "wf_hist_test.txt"); string ownE = Environment.GetEnvironmentVariable("WF_OWN"); if (!string.IsNullOrEmpty(ownE)) { List<string> own = new List<string>(ownE.Split(',')); mt.IsAlly = nm => own.Contains(nm); } StringBuilder sb = new StringBuilder();
        for (int i = Math.Max(0, ls.Length - n); i < ls.Length; i++)
        {
            System.Text.RegularExpressions.Match tm = System.Text.RegularExpressions.Regex.Match(ls[i], @"^(\d\d):(\d\d):(\d\d),(\d{3})");
            if (tm.Success) now = DateTime.Today.AddHours(int.Parse(tm.Groups[1].Value)).AddMinutes(int.Parse(tm.Groups[2].Value)).AddSeconds(int.Parse(tm.Groups[3].Value)).AddMilliseconds(int.Parse(tm.Groups[4].Value));
            FightRecord fr = mt.TakeSummary();
            if (fr != null) { sb.AppendLine("FIGHT " + now.ToString("HH:mm:ss") + " dur=" + fr.Secs + " team=" + fr.TeamDmg + " xp=" + fr.Xp + " kamas=" + fr.Kamas + " items=" + fr.Items); foreach (KeyValuePair<string, long> kv in fr.Team) sb.AppendLine("   " + kv.Key + " " + kv.Value); foreach (KeyValuePair<string, long> kv in fr.Loot) sb.AppendLine("   + " + kv.Key + " x" + kv.Value); }
            mt.FeedLine(ls[i].TrimEnd('\r'));
        }
        foreach (string al in mt.TakeAlerts()) sb.AppendLine("ALERT " + al);
        sb.AppendLine("TRACE"); sb.Append(Meter.Trace.ToString());
        { now = now.AddSeconds(60); FightRecord fr = mt.TakeSummary(); if (fr != null) sb.AppendLine("FIGHT(fin) team=" + fr.TeamDmg + " xp=" + fr.Xp + " kamas=" + fr.Kamas + " items=" + fr.Items); }
        if (mt.History.Count > 0) { FightRecord h0 = mt.History[0]; sb.AppendLine("LAST team=" + h0.TeamDmg + " xp=" + h0.Xp + " kamas=" + h0.Kamas + " items=" + h0.Items); foreach (KeyValuePair<string, long> kv in h0.Team) sb.AppendLine("   " + kv.Key + " " + kv.Value); foreach (KeyValuePair<string, long> kv in h0.Loot) sb.AppendLine("   + " + kv.Key + " x" + kv.Value); }
        bool a, e, d;
        foreach (MeterRow r in mt.Snapshot(false, out a, out e, out d))
        {
            sb.AppendLine(r.Name + " dmg=" + r.Dmg + " hits=" + r.Hits + " heal=" + r.Heal + " taken=" + r.Taken + " armor=" + r.Armor);
            foreach (KeyValuePair<string, long> kv in r.TopSpells()) sb.AppendLine("    " + kv.Key + " = " + kv.Value);
        }
        sb.AppendLine("--- session");
        foreach (MeterRow r in mt.Snapshot(true, out a, out e, out d)) sb.AppendLine(r.Name + " dmg=" + r.Dmg);
        sb.AppendLine("--- xp"); double h;
        foreach (XpRow x in mt.XpSnapshot(out h)) sb.AppendLine(x.Name + " +" + x.Gained + " reste " + x.Remaining); { double kh; List<KeyValuePair<string, long>> tl; long it; sb.AppendLine("kamas " + mt.KamasSnapshot(out kh, out tl, out it) + " objets " + it); foreach (KeyValuePair<string, long> kv in tl) sb.AppendLine("  " + kv.Key + " x" + kv.Value); }
        return "dual=" + d + "\r\n" + sb;
    }
}

// Style "HUD" du compteur, du resume et des notifications : fond ardoise, barres fines colorees par perso, animations fluides.
public static class Hud
{
    public static readonly Color Bg = Color.FromArgb(18, 21, 28), Line = Color.FromArgb(38, 43, 54), Track = Color.FromArgb(35, 40, 52), Chip = Color.FromArgb(27, 31, 41),
        Text = Color.FromArgb(232, 234, 240), Muted = Color.FromArgb(138, 144, 160), Gold = Color.FromArgb(255, 211, 107), Violet = Color.FromArgb(179, 156, 255),
        Mint = Color.FromArgb(127, 220, 178), MintBg = Color.FromArgb(22, 53, 43), Pink = Color.FromArgb(241, 154, 192), PinkBg = Color.FromArgb(58, 29, 44),
        Red = Color.FromArgb(255, 125, 125), RedBg = Color.FromArgb(60, 28, 30), Lilac = Color.FromArgb(200, 180, 255), LilacBg = Color.FromArgb(40, 33, 66);
    static readonly Color[] Pal = { Color.FromArgb(179, 156, 255), Color.FromArgb(255, 184, 107), Color.FromArgb(111, 211, 255), Color.FromArgb(255, 122, 168),
        Color.FromArgb(155, 227, 107), Color.FromArgb(255, 211, 107), Color.FromArgb(127, 220, 178), Color.FromArgb(240, 150, 110) };
    static readonly Dictionary<string, int> map = new Dictionary<string, int>();
    public static readonly Font Name = new Font("Segoe UI", 9f), Num = new Font("Segoe UI Semibold", 9f), Small = new Font("Segoe UI", 8f),
        Cap = new Font("Segoe UI Semibold", 7f), Big = new Font("Segoe UI Semibold", 16f), Mid = new Font("Segoe UI Semibold", 10f), Initial = new Font("Segoe UI Semibold", 7.5f);
    public static readonly TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding,
        R = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding,
        C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    public static readonly System.Globalization.NumberFormatInfo Nfi = new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " ", NumberDecimalSeparator = "," };

    // Couleur stable d'un perso : meme couleur dans le compteur, le resume et l'historique.
    public static Color CharColor(string n)
    {
        if (string.IsNullOrEmpty(n)) return Muted;
        lock (map)
        {
            int i;
            if (!map.TryGetValue(n, out i))
            {
                int h = 0; foreach (char ch in n) h = (h * 31 + ch) & 0x7fffffff;
                i = h % Pal.Length;
                for (int k = 0; k < Pal.Length && map.ContainsValue(i); k++) i = (i + 1) % Pal.Length;
                map[n] = i;
            }
            return Pal[i];
        }
    }
    public static Color Mix(Color a, Color b, double t) { if (t >= 1) return a; if (t <= 0) return b; return Color.FromArgb((int)(b.R + (a.R - b.R) * t), (int)(b.G + (a.G - b.G) * t), (int)(b.B + (a.B - b.B) * t)); }
    public static double Ease(double t) { if (t <= 0) return 0; if (t >= 1) return 1; t = 1 - t; return 1 - t * t * t; }
    public static string Caps(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s.ToUpper()) { if (b.Length > 0 && c != ' ') b.Append(' '); b.Append(c); } return b.ToString(); }
    public static string N(double v) { return Math.Round(v).ToString("#,0", Nfi); }
    public static string Short(double v) { return v >= 1e6 ? (v / 1e6).ToString("0.0", Nfi) + " M" : v >= 1e4 ? (v / 1e3).ToString("0", Nfi) + " k" : N(v); }
    public static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    public static void Fill(Graphics g, Color c, RectangleF r, float rad) { SmoothingMode m = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (GraphicsPath p = RoundRect(r, rad)) using (Brush b = new SolidBrush(c)) g.FillPath(b, p); g.SmoothingMode = m; }
    public static void Stroke(Graphics g, Color c, RectangleF r, float rad) { SmoothingMode m = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; using (GraphicsPath p = RoundRect(r, rad)) using (Pen pn = new Pen(c)) g.DrawPath(pn, p); g.SmoothingMode = m; }
    public static int W(string t, Font f) { return TextRenderer.MeasureText(t, f, new Size(2000, 40), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width; }
    // Pastille arrondie avec texte ; renvoie sa largeur.
    public static int Pill(Graphics g, string t, Font f, Color fg, Color bg, Color border, int x, int y, int h, double a)
    {
        int w = W(t, f) + 12;
        Fill(g, Mix(bg, Bg, a), new RectangleF(x, y, w, h), h / 2f);
        if (border != Color.Empty) Stroke(g, Mix(border, Bg, a), new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1), h / 2f);
        TextRenderer.DrawText(g, t, f, new Rectangle(x, y, w, h), Mix(fg, Bg, a), C);
        return w;
    }
    public static int PillWidth(string t, Font f) { return W(t, f) + 12; }
    // Pastille carree avec l'initiale du perso.
    public static void Dot(Graphics g, string name, int x, int y, double a)
    {
        Color c = CharColor(name); Fill(g, Mix(c, Bg, a), new RectangleF(x, y, 17, 17), 5);
        TextRenderer.DrawText(g, name.Length > 0 ? name.Substring(0, 1).ToUpper() : "?", Initial, new Rectangle(x, y, 17, 17), Bg, C);
    }
    public static void Frame(Graphics g, Control c)
    {
        g.Clear(Bg);
        using (Pen p = new Pen(Line)) g.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1);
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    public static void Rounded(IntPtr h) { try { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); } catch { } }
    public static Rectangle Str(Graphics g, string t, Font f, int x, int y, int w, int h, Color c, TextFormatFlags fl) { Rectangle r = new Rectangle(x, y, w, h); TextRenderer.DrawText(g, t, f, r, c, fl); return r; }
}

// Petite fenetre par-dessus le jeu : ne prend jamais le focus, se deplace a la souris.
public class MeterForm : Form
{
    Meter meter; WakfuFocusApp app; Settings s;
    List<MeterRow> rows = new List<MeterRow>(); List<XpRow> xps = new List<XpRow>(); double xpHours;
    List<KeyValuePair<int, string>> rowY = new List<KeyValuePair<int, string>>();
    string state = "", expanded = null;
    List<KeyValuePair<ToolStripMenuItem, Func<bool>>> opts = new List<KeyValuePair<ToolStripMenuItem, Func<bool>>>();
    bool drag, moved; Point dragFrom; System.Windows.Forms.Timer tm; Font small, bold, smallBold;
    static readonly System.Globalization.NumberFormatInfo Nfi = new System.Globalization.NumberFormatInfo { NumberGroupSeparator = " ", NumberDecimalSeparator = "," };
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x80000; return cp; } }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    public bool WantHidden;
    // Transparence et "clics traversants" (les clics passent au jeu en dessous).
    public void ApplyStyle()
    {
        Opacity = Math.Max(20, Math.Min(100, s.MOpacity)) / 100.0;
        if (!IsHandleCreated) return;
        int ex = GetWindowLong(Handle, -20);
        ex = s.MClick ? (ex | 0x20 | 0x80000) : (ex & ~0x20);
        SetWindowLong(Handle, -20, ex);
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyStyle(); Hud.Rounded(Handle); }

    public static Func<string, bool> OwnTest = n => false;
    // Apercu (onglet Compteur) : fige l'animation et affiche directement les valeurs finales.
    public void Freeze() { if (tm != null) tm.Stop(); if (at != null) at.Stop(); }
    public void Snap() { hV = -1; an.Clear(); Rebuild(); if (at != null) at.Stop(); Invalidate(); }
    public MeterForm(Meter m, Settings set, WakfuFocusApp owner)
    {
        meter = m; s = set; app = owner;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Hud.Bg; Opacity = s.MOpacity / 100.0; DoubleBuffered = true; Font = new Font("Segoe UI", 9f);
        small = new Font("Segoe UI", 8f); bold = new Font("Segoe UI", 9.5f, FontStyle.Bold); smallBold = new Font("Segoe UI", 8f, FontStyle.Bold);
        Size = new Size(340, 60);
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Point loc = new Point(s.MeterX, s.MeterY);
        bool ok = false; foreach (Screen sc in Screen.AllScreens) if (sc.WorkingArea.Contains(loc)) ok = true;
        Location = ok ? loc : new Point(wa.Right - 410, wa.Top + 140);
        ContextMenuStrip cm = new ContextMenuStrip();
        AddOpt(cm.Items, "Total de la session (au lieu du combat en cours)", delegate { return s.MSession; }, delegate (bool v) { s.MSession = v; });
        cm.Items.Add(new ToolStripMenuItem("Remettre la session \u00e0 z\u00e9ro", null, delegate { meter.ResetSession(); Rebuild(); }));
        cm.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem show = new ToolStripMenuItem("Afficher"); cm.Items.Add(show);
        AddOpt(show.DropDownItems, "D\u00e9g\u00e2ts par personnage", delegate { return s.MDmg; }, delegate (bool v) { s.MDmg = v; });
        AddOpt(show.DropDownItems, "XP par heure", delegate { return s.MXp; }, delegate (bool v) { s.MXp = v; });
        AddOpt(show.DropDownItems, "Kamas", delegate { return s.MKamas; }, delegate (bool v) { s.MKamas = v; });
        AddOpt(show.DropDownItems, "Butin", delegate { return s.MLoot; }, delegate (bool v) { s.MLoot = v; });
        AddOpt(show.DropDownItems, "Kamas : compter aussi ventes et achats (solde)", delegate { return s.MKamasAll; }, delegate (bool v) { s.MKamasAll = v; meter.KamasAll = v; });
        show.DropDownItems.Add(new ToolStripSeparator());
        AddOpt(show.DropDownItems, "D\u00e9g\u00e2ts re\u00e7us", delegate { return s.MTaken; }, delegate (bool v) { s.MTaken = v; });
        AddOpt(show.DropDownItems, "Soins donn\u00e9s", delegate { return s.MHeal; }, delegate (bool v) { s.MHeal = v; });
        AddOpt(show.DropDownItems, "Armure donn\u00e9e", delegate { return s.MArmor; }, delegate (bool v) { s.MArmor = v; });
        AddOpt(show.DropDownItems, "Part des invocations", delegate { return s.MSummon; }, delegate (bool v) { s.MSummon = v; });
        AddOpt(show.DropDownItems, "Ennemis", delegate { return s.MFoes; }, delegate (bool v) { s.MFoes = v; });
        cm.Items.Add(new ToolStripMenuItem("Historique des combats\u2026", null, delegate { app.OpenHistory(); }));
        cm.Items.Add(new ToolStripMenuItem("R\u00e9glages du compteur\u2026", null, delegate { app.OpenMeterSettings(); }));
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add(new ToolStripMenuItem("Masquer le compteur", null, delegate { app.SetMeter(false); }));
        cm.Opening += delegate { foreach (KeyValuePair<ToolStripMenuItem, Func<bool>> kv in opts) kv.Key.Checked = kv.Value(); };
        Theme.Menu(cm); ContextMenuStrip = cm;
        tm = new System.Windows.Forms.Timer(); tm.Interval = 500; tm.Tick += delegate { CheckSummary(); WantHidden = s.MHideOut && !s.MKamas && !s.MLoot && !meter.FightActive && (DateTime.UtcNow - meter.LastEnd).TotalSeconds > 20; Rebuild(); }; tm.Start();
        Rebuild();
    }

    SummaryForm sumForm;
    void CheckSummary()
    {
        if (meter.LastRecChanged) { meter.LastRecChanged = false; if (sumForm != null && !sumForm.IsDisposed) sumForm.Refit(); }
        FightRecord f = meter.TakeSummary();
        if (f == null || !s.MSummary) return;
        try
        {
            if (sumForm != null && !sumForm.IsDisposed) sumForm.Close();
            sumForm = new SummaryForm(f, s.MSumSecs);
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int x = Left, y = Bottom + 6;
            if (!Visible || y + sumForm.Height > wa.Bottom) y = Math.Max(wa.Top, (Visible ? Top : wa.Top + 140) - sumForm.Height - 6);
            if (!Visible) x = wa.Right - sumForm.Width - 20;
            sumForm.Location = new Point(Math.Min(Math.Max(wa.Left, x), wa.Right - sumForm.Width), y);
            sumForm.Show();
        }
        catch { }
    }

    void AddOpt(ToolStripItemCollection cm, string text, Func<bool> get, Action<bool> set)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text); it.Checked = get(); opts.Add(new KeyValuePair<ToolStripMenuItem, Func<bool>>(it, get));
        it.Click += delegate { set(!get()); it.Checked = get(); s.Save(); Rebuild(); };
        cm.Add(it);
    }

    // Valeurs affichees (animees) : chaque nombre glisse vers sa cible, chaque ligne vers sa place.
    class Anim { public double V, T, Y, TY, A; public bool Fresh = true; }
    Dictionary<string, Anim> an = new Dictionary<string, Anim>();
    double teamV, teamT, kamV, hV = -1; int hT = 60; System.Windows.Forms.Timer at; DateTime lastAnim = DateTime.UtcNow;
    long kam, lootTotal; double kamHours; bool showKam, showLoot, dmgOn = true, fightOn; string dur = "";
    List<KeyValuePair<string, long>> loots = new List<KeyValuePair<string, long>>();
    const int Pad = 12, RowH = 30, HeadH = 62;

    void Rebuild()
    {
        if (!Visible && IsHandleCreated) return;
        bool a, e, d; List<MeterRow> r = meter.Snapshot(s.MSession, out a, out e, out d);
        if (!s.MFoes) r.RemoveAll(x => !(app != null ? app.IsOwnChar(x.Name) : OwnTest(x.Name)));
        if (r.Count > 10) r.RemoveRange(10, r.Count - 10);
        bool outF = s.MHideOut && !a && (DateTime.UtcNow - meter.LastEnd).TotalSeconds > 20;
        rows = s.MDmg && !outF ? r : new List<MeterRow>();
        xps = s.MXp && !outF ? meter.XpSnapshot(out xpHours) : new List<XpRow>();
        dmgOn = s.MDmg && !outF; fightOn = a;
        long items = 0; kam = meter.KamasSnapshot(out kamHours, out loots, out items);
        if (!s.MLoot) loots = new List<KeyValuePair<string, long>>();
        if (!s.MLootCommon) loots.RemoveAll(x => { GameData.Info g = GameData.Get(x.Key); return g != null && g.Rarity <= 1 && !g.Equip; });
        loots.Sort((x, y) => { GameData.Info gx = GameData.Get(x.Key), gy = GameData.Get(y.Key); int rx = gx == null ? 0 : gx.Rarity, ry = gy == null ? 0 : gy.Rarity; if (rx >= 4 || ry >= 4) { int c = ry.CompareTo(rx); if (c != 0) return c; } return y.Value.CompareTo(x.Value); });
        if (loots.Count > 6) loots.RemoveRange(6, loots.Count - 6);
        showKam = s.MKamas; showLoot = s.MLoot; lootTotal = items;
        if (a) { TimeSpan ts = meter.Now - meter.FightStart; dur = ts.TotalSeconds > 0 && ts.TotalHours < 5 ? ((int)ts.TotalMinutes) + ":" + ts.Seconds.ToString("00") : ""; } else dur = "";
        state = s.MSession ? (a ? "Session \u00b7 en combat" : "Session") : a ? "Combat en cours" + (dur.Length > 0 ? " · " + dur : "") : e ? "Combat terminé" : meter.LogPath == null ? "Journal Wakfu introuvable" : "En attente";
        dual = d && (a || e);
        // cibles de l'animation
        int yy = dmgOn ? HeadH : 34; teamT = 0;
        HashSet<string> keep = new HashSet<string>();
        foreach (MeterRow x in rows)
        {
            Anim m; if (!an.TryGetValue(x.Name, out m)) { m = new Anim(); m.Y = yy; an[x.Name] = m; }
            m.T = x.Dmg; m.TY = yy; keep.Add(x.Name); if (app != null ? app.IsOwnChar(x.Name) : OwnTest(x.Name)) teamT += x.Dmg;
            yy += RowH + (x.Name == expanded ? x.TopSpells().Count * 16 + 4 : 0);
        }
        foreach (string k in new List<string>(an.Keys)) if (!keep.Contains(k)) an.Remove(k);
        if (dmgOn && rows.Count == 0) yy += 24;
        if (showKam || xps.Count > 0) yy += 4 + 42;
        if (showLoot) yy += 8 + 16 + LootHeight();
        if (!dmgOn && !showKam && xps.Count == 0 && !showLoot) yy = 40;
        hT = yy + Pad - 2;
        if (hV < 0) { hV = hT; Height = hT; teamV = teamT; kamV = kam; foreach (Anim m in an.Values) { m.V = m.T; m.Y = m.TY; m.A = 1; } }
        StartAnim();
    }
    bool dual; Rectangle tgCombat, tgSession;

    int LootHeight()
    {
        if (loots.Count == 0) return 18;
        int x = Pad, lines = 1;
        foreach (KeyValuePair<string, long> kv in loots) { int w = Hud.PillWidth(LootText(kv), Hud.Small); if (x + w > Width - Pad && x > Pad) { lines++; x = Pad; } x += w + 5; }
        return lines * 24 - 4;
    }
    string LootText(KeyValuePair<string, long> kv)
    {
        GameData.Info gi = GameData.Get(kv.Key);
        string extra = gi == null ? "" : gi.Equip && gi.Level > 0 ? " · niv " + gi.Level : (s.MLootUses && gi.Uses.Length > 0 ? " · " + gi.Uses.Split(',')[0].Split('×')[0].Trim() : "");
        return kv.Key + extra + "  ×" + kv.Value.ToString("#,0", Hud.Nfi);
    }

    void StartAnim()
    {
        if (at == null) { at = new System.Windows.Forms.Timer(); at.Interval = 15; at.Tick += delegate { Step(); }; }
        lastAnim = DateTime.UtcNow; if (!at.Enabled) at.Start();
        Invalidate();
    }
    // Une image de l'animation : rapprochement exponentiel (rapide au debut, doux a l'arrivee).
    public void Step()
    {
        double dt = Math.Min(0.1, Math.Max(0.001, (DateTime.UtcNow - lastAnim).TotalSeconds)); lastAnim = DateTime.UtcNow;
        double k = 1 - Math.Exp(-dt / 0.11), ka = dt / 0.25;
        bool busy = false;
        foreach (Anim m in an.Values)
        {
            m.V = Near(m.V, m.T, k, 0.5, ref busy); m.Y = Near(m.Y, m.TY, k * 1.2, 0.3, ref busy);
            if (m.A < 1) { m.A = Math.Min(1, m.A + ka); busy = true; }
        }
        teamV = Near(teamV, teamT, k, 0.5, ref busy); kamV = Near(kamV, kam, k, 0.5, ref busy);
        hV = Near(hV, hT, k * 1.4, 0.4, ref busy);
        int h = (int)Math.Round(hV); if (Height != h) Height = h;
        Invalidate();
        if (!busy && at != null) at.Stop();
    }
    static double Near(double v, double t, double k, double eps, ref bool busy) { if (Math.Abs(t - v) <= eps) return t; busy = true; return v + (t - v) * k; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Hud.Frame(g, this);
        int W = Width;
        if (!dmgOn && !showKam && xps.Count == 0 && !showLoot) { Hud.Str(g, "Rien à afficher : clic droit pour choisir", Hud.Small, Pad, 10, W - 2 * Pad, 20, Hud.Muted, Hud.L); return; }
        int y;
        // en-tete : etat + total de l'equipe en grand
        Color stc = fightOn ? Hud.Mint : Hud.Muted;
        string st = Hud.Caps(state); int sw = Hud.W(st, Hud.Cap);
        Hud.Str(g, st, Hud.Cap, Pad, 9, W - 2 * Pad - 120, 14, stc, Hud.L);
        if (dual) Hud.Str(g, Hud.Caps("\u00b7 2 clients"), Hud.Cap, Pad + Math.Min(sw, W - 2 * Pad - 120) + 6, 9, 90, 14, Hud.Muted, Hud.L);
        // bascule Combat / Session (clic)
        { string a1 = "Combat", a2 = "Session"; int w1 = Hud.W(a1, Hud.Small) + 14, w2 = Hud.W(a2, Hud.Small) + 14, x0 = W - Pad - w1 - w2 - 4, ty = 6;
          tgCombat = new Rectangle(x0 + 2, ty + 2, w1, 16); tgSession = new Rectangle(x0 + 2 + w1, ty + 2, w2, 16);
          Hud.Fill(g, Hud.Track, new RectangleF(x0, ty, w1 + w2 + 4, 20), 10);
          Rectangle on = s.MSession ? tgSession : tgCombat; Hud.Fill(g, Color.FromArgb(52, 59, 76), on, 8);
          Hud.Str(g, a1, Hud.Small, tgCombat.X, tgCombat.Y, tgCombat.Width, tgCombat.Height, s.MSession ? Hud.Muted : Hud.Text, Hud.C);
          Hud.Str(g, a2, Hud.Small, tgSession.X, tgSession.Y, tgSession.Width, tgSession.Height, s.MSession ? Hud.Text : Hud.Muted, Hud.C); }
        rowY.Clear();
        if (dmgOn)
        {
            Hud.Str(g, Hud.N(teamV), Hud.Big, Pad - 2, 22, 200, 32, Hud.Text, Hud.L);
            Hud.Str(g, Hud.Caps("dégâts équipe"), Hud.Cap, W - Pad - 120, 34, 120, 14, Hud.Muted, Hud.R);
            if (rows.Count == 0) Hud.Str(g, "Lance un combat…", Hud.Small, Pad, HeadH, W - 2 * Pad, 20, Hud.Muted, Hud.L);
            double max = 1; foreach (Anim m in an.Values) if (m.V > max) max = m.V;
            foreach (MeterRow r in rows)
            {
                Anim m; if (!an.TryGetValue(r.Name, out m)) continue;
                double a = Hud.Ease(m.A); int ry = (int)Math.Round(m.Y), dx = (int)((1 - a) * 14);
                rowY.Add(new KeyValuePair<int, string>(ry, r.Name));
                bool own = app != null ? app.IsOwnChar(r.Name) : OwnTest(r.Name);
                Color cc = own ? Hud.CharColor(r.Name) : Color.FromArgb(96, 102, 118);
                if (own) Hud.Dot(g, r.Name, Pad + dx, ry, a);
                else { Hud.Stroke(g, Hud.Mix(cc, Hud.Bg, a), new RectangleF(Pad + dx + 0.5f, ry + 0.5f, 16, 16), 5); Hud.Str(g, r.Name.Length > 0 ? r.Name.Substring(0, 1).ToUpper() : "?", Hud.Initial, Pad + dx, ry, 17, 17, Hud.Mix(Hud.Muted, Hud.Bg, a), Hud.C); }
                // valeur a droite, pastilles soins / armure / invocations / recus a sa gauche
                string val = Hud.N(m.V); int vw = Hud.W(val, Hud.Num);
                Hud.Str(g, val, Hud.Num, W - Pad - vw - 2, ry, vw + 2, 17, Hud.Mix(Hud.Text, Hud.Bg, a), Hud.R);
                int xr = W - Pad - vw - 8;
                List<KeyValuePair<string, Color[]>> pills = new List<KeyValuePair<string, Color[]>>();
                if (s.MHeal && r.Heal > 0) pills.Add(new KeyValuePair<string, Color[]>("♥ " + Hud.Short(r.Heal), new[] { Hud.Pink, Hud.PinkBg }));
                if (s.MArmor && r.Armor > 0) pills.Add(new KeyValuePair<string, Color[]>("⛨ " + Hud.Short(r.Armor), new[] { Hud.Mint, Hud.MintBg }));
                if (s.MSummon && r.SumDmg > 0) pills.Add(new KeyValuePair<string, Color[]>("✦ " + Hud.Short(r.SumDmg), new[] { Hud.Lilac, Hud.LilacBg }));
                if (s.MTaken && r.Taken > 0) pills.Add(new KeyValuePair<string, Color[]>("↓ " + Hud.Short(r.Taken), new[] { Hud.Red, Hud.RedBg }));
                int nameX = Pad + 24 + dx, nameW = NameW(r.Name);
                for (int i = pills.Count - 1; i >= 0; i--)
                {
                    int pw = Hud.PillWidth(pills[i].Key, Hud.Small);
                    if (xr - pw < nameX + Math.Min(nameW, 70) + 6) break;
                    xr -= pw; Hud.Pill(g, pills[i].Key, Hud.Small, pills[i].Value[0], pills[i].Value[1], Color.Empty, xr, ry + 1, 16, a); xr -= 4;
                }
                Hud.Str(g, r.Name, Hud.Name, nameX, ry, Math.Max(20, xr - nameX - 4), 17, Hud.Mix(own ? Hud.Text : Hud.Muted, Hud.Bg, a), Hud.L);
                // barre fine
                float bw = W - 2 * Pad, fw = (float)(bw * Math.Max(0, m.V) / max);
                Hud.Fill(g, Hud.Track, new RectangleF(Pad, ry + 21, bw, 4), 2);
                if (fw > 1) Hud.Fill(g, Hud.Mix(cc, Hud.Bg, a), new RectangleF(Pad, ry + 21, Math.Max(4, fw), 4), 2);
                if (r.Name == expanded)
                {
                    int sy = ry + RowH;
                    foreach (KeyValuePair<string, long> kv in r.TopSpells())
                    {
                        Hud.Str(g, kv.Key, Hud.Small, Pad + 24, sy, W - 2 * Pad - 120, 15, Hud.Muted, Hud.L);
                        Hud.Str(g, Hud.N(kv.Value) + "   " + (r.Dmg > 0 ? (100 * kv.Value / r.Dmg) : 0) + " %", Hud.Small, W - Pad - 110, sy, 110, 15, Hud.Muted, Hud.R);
                        sy += 16;
                    }
                }
            }
            y = HeadH; foreach (MeterRow r in rows) y += RowH + (r.Name == expanded ? r.TopSpells().Count * 16 + 4 : 0);
            if (rows.Count == 0) y += 24;
        }
        else y = 30;
        // cartes kamas / XP
        if (showKam || xps.Count > 0)
        {
            y += 4; int n = (showKam ? 1 : 0) + (xps.Count > 0 ? 1 : 0), cw = (W - 2 * Pad - (n - 1) * 6) / n, cx = Pad;
            if (showKam)
            {
                Card(g, cx, y, cw, s.MKamasAll ? "Kamas \u00b7 solde" : "Kamas \u00b7 combats");
                double kr = kamHours > 1.0 / 120 ? kam / kamHours : 0; string v = Hud.N(kamV);
                Hud.Str(g, v, Hud.Mid, cx + 8, y + 19, cw - 16, 18, Hud.Gold, Hud.L);
                if (kr > 0) Hud.Str(g, Hud.Short(kr) + "/h", Hud.Small, cx + 8, y + 19, cw - 16, 18, Hud.Muted, Hud.R);
                cx += cw + 6;
            }
            if (xps.Count > 0)
            {
                Card(g, cx, y, cw, "XP / heure");
                double tot = 0, best = double.MaxValue; foreach (XpRow x in xps) { double rate = xpHours > 1.0 / 120 ? x.Gained / xpHours : 0; tot += rate; if (rate > 0 && x.Remaining > 0) best = Math.Min(best, x.Remaining / rate); }
                Hud.Str(g, tot > 0 ? Hud.Short(tot) : "—", Hud.Mid, cx + 8, y + 19, cw - 16, 18, Hud.Violet, Hud.L);
                if (best < 1000) Hud.Str(g, "niv. dans " + Dur(best), Hud.Small, cx + 8, y + 19, cw - 16, 18, Hud.Muted, Hud.R);
            }
            y += 42;
        }
        // butin : pastilles colorees selon la rarete
        if (showLoot)
        {
            y += 8;
            Hud.Str(g, Hud.Caps("butin · " + lootTotal.ToString("#,0", Hud.Nfi)), Hud.Cap, Pad, y, W - 2 * Pad, 14, Hud.Muted, Hud.L); y += 16;
            if (loots.Count == 0) Hud.Str(g, "Rien ramassé pour l'instant", Hud.Small, Pad, y, W - 2 * Pad, 18, Hud.Muted, Hud.L);
            int x = Pad;
            foreach (KeyValuePair<string, long> kv in loots)
            {
                GameData.Info gi = GameData.Get(kv.Key); Color nc = gi != null ? GameData.RarityColor(gi.Rarity) : Hud.Text;
                string t = LootText(kv); int w = Hud.PillWidth(t, Hud.Small);
                if (x + w > W - Pad && x > Pad) { x = Pad; y += 24; }
                Hud.Pill(g, t, Hud.Small, nc, Hud.Chip, Hud.Mix(nc, Hud.Bg, 0.35), x, y, 20, 1); x += w + 5;
            }
        }
    }
    int NameW(string t) { return Hud.W(t, Hud.Name); }
    void Card(Graphics g, int x, int y, int w, string cap)
    {
        Hud.Fill(g, Hud.Chip, new RectangleF(x, y, w, 40), 7); Hud.Stroke(g, Hud.Line, new RectangleF(x + 0.5f, y + 0.5f, w - 1, 39), 7);
        Hud.Str(g, Hud.Caps(cap), Hud.Cap, x + 8, y + 5, w - 16, 13, Hud.Muted, Hud.L);
    }

    static string Dur(double hours) { if (hours >= 100) return "+100 h"; int m = (int)Math.Ceiling(hours * 60); return m >= 60 ? (m / 60) + " h " + (m % 60).ToString("00") : m + " min"; }

    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; moved = false; dragFrom = e.Location; } base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (drag)
        {
            if (!moved && (Math.Abs(e.X - dragFrom.X) > 3 || Math.Abs(e.Y - dragFrom.Y) > 3)) moved = true;
            if (moved) Location = new Point(Left + e.X - dragFrom.X, Top + e.Y - dragFrom.Y);
        }
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (drag)
        {
            drag = false;
            if (moved) { s.MeterX = Left; s.MeterY = Top; s.Save(); }
            else if (tgCombat.Contains(e.Location) || tgSession.Contains(e.Location))
            {
                bool ses = tgSession.Contains(e.Location);
                if (s.MSession != ses) { s.MSession = ses; s.Save(); an.Clear(); hV = Height; Rebuild(); }
            }
            else
            {   // clic sur un perso : ouvre ou ferme le detail par sort
                foreach (KeyValuePair<int, string> kv in rowY) if (e.Y >= kv.Key - 4 && e.Y < kv.Key + RowH - 4) { expanded = expanded == kv.Value ? null : kv.Value; Rebuild(); break; }
            }
        }
        base.OnMouseUp(e);
    }
}

// Notification maison : en haut au centre de l'ecran du jeu, ou a cote du compteur.
public class ToastForm : Form
{
    string title, text; Color tint; System.Windows.Forms.Timer t; int life, ms, baseTop = int.MinValue; DateTime born = DateTime.UtcNow; double fade = 1;
    public string Url;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }
    public ToastForm(string ti, string tx, Color c, int durMs)
    {
        title = ti; text = tx; tint = c; ms = Math.Max(1500, durMs);
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Hud.Bg; Opacity = 0; DoubleBuffered = true; Cursor = Cursors.Hand;
        int w = 360; Size sz = TextRenderer.MeasureText(text, Hud.Name, new Size(w - 52, 400), TextFormatFlags.WordBreak);
        Size = new Size(w, 38 + Math.Min(120, sz.Height) + 12);
        Click += delegate { if (Url != null) { try { Process.Start(Url); } catch { } } life = ms + 1; };
        t = new System.Windows.Forms.Timer(); t.Interval = 15;
        t.Tick += delegate
        {
            double a = Hud.Ease((DateTime.UtcNow - born).TotalMilliseconds / 240.0);
            if (baseTop != int.MinValue) { int top = baseTop - (int)Math.Round((1 - a) * 12); if (Top != top) Top = top; }
            if (Bounds.Contains(Cursor.Position) && life <= ms) { life = 0; fade = 1; }
            else life += t.Interval;
            if (life > ms) fade -= 0.06;
            Opacity = 0.97 * a * Math.Max(0, fade);
            if (fade <= 0.02) { t.Stop(); Close(); }
        };
        t.Start();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Hud.Rounded(Handle); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); baseTop = Top; Top = baseTop - 12; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Hud.Frame(g, this);
        Hud.Fill(g, tint, new RectangleF(14, 14, 10, 10), 5);
        Hud.Str(g, title, Hud.Mid, 34, 8, Width - 44, 22, Hud.Text, Hud.L | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, text, Hud.Name, new Rectangle(34, 32, Width - 46, Height - 38), Hud.Muted, TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

public class SummaryForm : Form
{
    FightRecord f; System.Windows.Forms.Timer t; int life = 0, baseTop = int.MinValue, secs; DateTime born; bool closing; double fade = 1;
    const int Pad = 12, RowH = 28;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }
    public static string Dur(int secs) { return secs >= 60 ? (secs / 60) + " min " + (secs % 60).ToString("00") : secs + " s"; }
    // Temps d'animation fige (pour les captures) ; -1 = temps reel.
    public double FixedMs = -1;
    public SummaryForm(FightRecord fr, int s)
    {
        f = fr; secs = s; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Hud.Bg; Opacity = 0; DoubleBuffered = true; Width = 340; Height = CalcHeight();
        Cursor = Cursors.Hand; Click += delegate { closing = true; };
        born = DateTime.UtcNow;
        t = new System.Windows.Forms.Timer(); t.Interval = 15; t.Tick += delegate { Tick(); }; t.Start();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Hud.Rounded(Handle); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); baseTop = Top; Top = baseTop + 14; }
    double Ms { get { return FixedMs >= 0 ? FixedMs : (DateTime.UtcNow - born).TotalMilliseconds; } }
    void Tick()
    {
        double ms = Ms, a = Hud.Ease(ms / 260.0);
        if (baseTop != int.MinValue) { int top = baseTop + (int)Math.Round((1 - a) * 14); if (Top != top) Top = top; }
        if (!closing && secs > 0)
        {
            if (Bounds.Contains(Cursor.Position)) { life = 0; fade = 1; }
            else if (ms > 1400) { life += t.Interval; if (life > secs * 1000) closing = true; }
        }
        if (closing) { fade -= 0.07; if (fade <= 0.02) { t.Stop(); Close(); return; } }
        Opacity = 0.96 * a * fade;
        if (ms < 1800) Invalidate();
    }
    int Rows { get { return Math.Min(6, f.Team.Count); } }
    int LootH(Graphics g)
    {
        int n = Math.Min(6, f.Loot.Count); if (n == 0) return 0;
        int x = Pad, lines = 1;
        for (int i = 0; i < n; i++) { int w = Hud.PillWidth(LootText(i), Hud.Small); if (x + w > Width - Pad && x > Pad) { lines++; x = Pad; } x += w + 5; }
        return 24 + lines * 24 - 4;
    }
    string LootText(int i) { return f.Loot[i].Key + "  ×" + f.Loot[i].Value.ToString("#,0", Hud.Nfi); }
    int CalcHeight() { return 74 + Rows * RowH + (f.Loot.Count > 0 ? 8 + LootH(null) : 0) + 8; }
    public void Refit() { Height = CalcHeight(); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Hud.Frame(g, this);
        double ms = Ms; int W = Width;
        bool win = f.Xp > 0;
        double cnt = Hud.Ease((ms - 120) / 900.0);
        Hud.Str(g, Hud.Caps((win ? "victoire" : "combat terminé") + " · " + Dur(f.Secs)), Hud.Cap, Pad, 9, W - 2 * Pad, 14, win ? Hud.Mint : Hud.Muted, Hud.L);
        Hud.Str(g, Hud.N(f.TeamDmg * cnt), Hud.Big, Pad - 2, 22, 200, 30, Hud.Text, Hud.L);
        Hud.Str(g, Hud.Caps("dégâts de l'équipe"), Hud.Cap, Pad, 52, 200, 14, Hud.Muted, Hud.L);
        if (f.Xp > 0) Hud.Str(g, "+" + Hud.Short(f.Xp * cnt) + " XP", Hud.Mid, W - Pad - 150, 22, 150, 18, Hud.Violet, Hud.R);
        Hud.Str(g, "+" + Hud.N(f.Kamas * cnt) + " kamas", Hud.Num, W - Pad - 150, 40, 150, 16, Hud.Gold, Hud.R);
        if (f.Items > 0) Hud.Str(g, f.Items + " objets", Hud.Small, W - Pad - 150, 56, 150, 14, Hud.Muted, Hud.R);
        int y = 76; long max = 1; for (int i = 0; i < Rows; i++) if (f.Team[i].Value > max) max = f.Team[i].Value;
        for (int i = 0; i < Rows; i++)
        {
            double p = Hud.Ease((ms - 180 - i * 70) / 650.0), a = Hud.Ease((ms - 120 - i * 70) / 260.0);
            string n = f.Team[i].Key; long v = f.Team[i].Value; int dx = (int)((1 - a) * 14);
            Hud.Dot(g, n, Pad + dx, y, a);
            string pc = (f.TeamDmg > 0 ? (100 * v / f.TeamDmg) : 0) + " %";
            Hud.Str(g, pc, Hud.Small, W - Pad - 34, y, 34, 17, Hud.Mix(Hud.Muted, Hud.Bg, a), Hud.R);
            Hud.Str(g, Hud.N(v * p), Hud.Num, W - Pad - 130, y, 92, 17, Hud.Mix(Hud.Text, Hud.Bg, a), Hud.R);
            int nw = Hud.W(n, Hud.Name);
            Hud.Str(g, n, Hud.Name, Pad + 24 + dx, y, Math.Min(nw + 4, W - Pad - 160 - 24), 17, Hud.Mix(Hud.Text, Hud.Bg, a), Hud.L);
            if (i == 0) Hud.Str(g, "♛", Hud.Num, Pad + 24 + dx + Math.Min(nw + 4, W - Pad - 160 - 24) + 2, y - 1, 16, 17, Hud.Mix(Hud.Gold, Hud.Bg, a), Hud.L);
            float bw = W - 2 * Pad, fw = (float)(bw * v / max * p);
            Hud.Fill(g, Hud.Mix(Hud.Track, Hud.Bg, a), new RectangleF(Pad, y + 21, bw, 4), 2);
            if (fw > 1) Hud.Fill(g, Hud.CharColor(n), new RectangleF(Pad, y + 21, Math.Max(4, fw), 4), 2);
            y += RowH;
        }
        int nl = Math.Min(6, f.Loot.Count);
        if (nl > 0)
        {
            y += 8; double la = Hud.Ease((ms - 400 - Rows * 70) / 300.0);
            Hud.Str(g, Hud.Caps("butin · " + f.Items + " objets"), Hud.Cap, Pad, y, W - 2 * Pad, 14, Hud.Mix(Hud.Muted, Hud.Bg, la), Hud.L); y += 18;
            int x = Pad;
            for (int i = 0; i < nl; i++)
            {
                GameData.Info gi = GameData.Get(f.Loot[i].Key); Color nc = gi != null ? GameData.RarityColor(gi.Rarity) : Hud.Text;
                string tx = LootText(i); int w = Hud.PillWidth(tx, Hud.Small);
                if (x + w > W - Pad && x > Pad) { x = Pad; y += 24; }
                double pa = Hud.Ease((ms - 430 - Rows * 70 - i * 60) / 260.0);
                Hud.Pill(g, tx, Hud.Small, nc, Hud.Chip, Hud.Mix(nc, Hud.Bg, 0.35), x, y, 20, pa); x += w + 5;
            }
        }
    }
}

// Historique des combats : liste a gauche, detail a droite (equipe par categorie, sorts, butin).
public class HistoryForm : Form
{
    Meter meter; List<FightRecord> h = new List<FightRecord>(); int sel = 0, hov = -1, cat = 0, scroll = 0, hovCat = -1, hovRow = -1, clrHov = 0; string open = null;
    const int ListW = 272, RowH = 58, Head = 64;
    static readonly string[] Cats = { "Dégâts", "Soins", "Armure", "Subis" };
    static readonly Color[] CatC = { Color.FromArgb(255, 184, 107), Color.FromArgb(241, 154, 192), Color.FromArgb(127, 220, 178), Color.FromArgb(255, 125, 125) };
    Rectangle[] catR = new Rectangle[4]; List<KeyValuePair<Rectangle, string>> rowR = new List<KeyValuePair<Rectangle, string>>(); Rectangle clrR;
    long recD, recX, recK;
    public HistoryForm(Meter m, Icon ic)
    {
        meter = m; Text = "WakfuFocus - Historique des combats"; Icon = ic; StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; ClientSize = new Size(920, 640);
        BackColor = Hud.Bg; DoubleBuffered = true; Font = new Font("Segoe UI", 9f);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Theme.DarkTitle(this);
        Fill();
    }
    void Fill()
    {
        h = meter.HistorySnapshot(); recD = recX = recK = 0;
        foreach (FightRecord f in h) { recD = Math.Max(recD, f.TeamDmg); recX = Math.Max(recX, f.Xp); recK = Math.Max(recK, f.Kamas); }
        if (sel >= h.Count) sel = Math.Max(0, h.Count - 1); Invalidate();
    }
    FightRecord Cur { get { return sel >= 0 && sel < h.Count ? h[sel] : null; } }
    int ListTop { get { return Head + 12; } }
    int ListBottom { get { return ClientSize.Height - 56; } }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.Clear(Hud.Bg);
        int W = ClientSize.Width, H = ClientSize.Height;
        using (LinearGradientBrush br = new LinearGradientBrush(new Rectangle(0, 0, W, 3), Theme.Gold, Theme.Accent, 0f)) g.FillRectangle(br, 0, 0, W, 3);
        // colonne de gauche : records + liste
        using (Brush b = new SolidBrush(Color.FromArgb(13, 15, 22))) g.FillRectangle(b, 0, 3, ListW, H);
        using (Pen pn = new Pen(Hud.Line)) g.DrawLine(pn, ListW, 3, ListW, H);
        Hud.Str(g, Hud.Caps("combats · " + h.Count), Hud.Cap, 16, 16, 200, 14, Hud.Muted, Hud.L);
        Hud.Str(g, "Records", Hud.Small, 16, 34, 60, 16, Hud.Muted, Hud.L);
        Hud.Str(g, Hud.Short(recD) + " dégâts · " + Hud.Short(recX) + " XP · " + Hud.N(recK) + " k", Hud.Small, 66, 34, ListW - 80, 16, Theme.Gold, Hud.L);
        Region old = g.Clip; g.SetClip(new Rectangle(0, ListTop, ListW, ListBottom - ListTop));
        for (int i = 0; i < h.Count; i++)
        {
            int ry = ListTop + i * RowH - scroll; if (ry + RowH < ListTop || ry > ListBottom) continue;
            FightRecord f = h[i]; Rectangle r = new Rectangle(10, ry + 3, ListW - 20, RowH - 6);
            if (i == sel)
            {
                Hud.Fill(g, Color.FromArgb(30, 34, 52), r, 10);
                using (GraphicsPath p = NiceButton.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 20f))
                using (LinearGradientBrush br = new LinearGradientBrush(r, Theme.Gold, Theme.Accent, 0f)) using (Pen pn = new Pen(br, 1.2f)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawPath(pn, p); g.SmoothingMode = SmoothingMode.Default; }
            }
            else if (i == hov) Hud.Fill(g, Color.FromArgb(24, 27, 40), r, 10);
            Color dot = f.Xp > 0 ? Hud.Mint : Hud.Muted;
            Hud.Fill(g, dot, new RectangleF(r.X + 10, r.Y + 14, 7, 7), 3.5f);
            Hud.Str(g, f.Title, Hud.Num, r.X + 24, r.Y + 6, r.Width - 34, 18, Hud.Text, Hud.L);
            Hud.Str(g, f.When.ToString("dd/MM HH:mm") + " · " + SummaryForm.Dur(f.Secs) + " · " + Hud.N(f.TeamDmg), Hud.Small, r.X + 24, r.Y + 26, r.Width - 34, 16, Hud.Muted, Hud.L);
        }
        g.Clip = old;
        if (h.Count == 0) Hud.Str(g, "Aucun combat enregistré pour l'instant.", Hud.Small, 16, ListTop + 8, ListW - 32, 20, Hud.Muted, Hud.L);
        clrR = new Rectangle(14, H - 46, ListW - 28, 32);
        Hud.Fill(g, clrHov == 1 ? Color.FromArgb(60, 30, 40) : Color.FromArgb(30, 34, 52), clrR, 9);
        Hud.Stroke(g, clrHov == 1 ? Hud.Red : Color.FromArgb(56, 62, 88), new RectangleF(clrR.X + 0.5f, clrR.Y + 0.5f, clrR.Width - 1, clrR.Height - 1), 9);
        Hud.Str(g, "Effacer l'historique", Hud.Small, clrR.X, clrR.Y, clrR.Width, clrR.Height, clrHov == 1 ? Hud.Red : Hud.Muted, Hud.C);

        // detail a droite
        FightRecord c = Cur; int x0 = ListW + 28, rw = W - x0 - 28;
        if (c == null) return;
        Hud.Str(g, c.Title.Replace(" + ", "  +"), new Font("Segoe UI Semibold", 17f), x0 - 2, 14, rw - 200, 34, Hud.Text, Hud.L);
        string sub = c.When.ToString("dddd d MMMM · HH:mm", new CultureInfo("fr-FR")) + " · " + SummaryForm.Dur(c.Secs);
        Hud.Str(g, sub, Hud.Name, x0, 50, rw - 200, 18, Hud.Muted, Hud.L);
        if (c.Xp > 0) Hud.Str(g, "Victoire", Hud.Num, x0 + Hud.W(sub, Hud.Name) + 10, 50, 80, 18, Hud.Mint, Hud.L);
        if (c.Foes.Count > 1) { List<string> fo = new List<string>(); foreach (KeyValuePair<string, long> kv in c.Foes) fo.Add(kv.Key); Hud.Str(g, "Contre : " + string.Join(", ", fo.ToArray()), Hud.Small, x0, 70, rw - 200, 16, Hud.Muted, Hud.L); }
        Hud.Str(g, Hud.Caps("dégâts de l'équipe"), Hud.Cap, W - 28 - 220, 16, 220, 14, Hud.Muted, Hud.R);
        Hud.Str(g, Hud.N(c.TeamDmg), new Font("Segoe UI Semibold", 22f), W - 28 - 240, 30, 240, 40, Hud.Text, Hud.R);
        // onglets de categorie
        int ty = 98, tx = x0;
        for (int i = 0; i < 4; i++)
        {
            int tw = Hud.W(Cats[i], Hud.Name) + 34; catR[i] = new Rectangle(tx, ty, tw, 30); tx += tw + 6;
            bool a = i == cat, hv = i == hovCat;
            if (a) using (GraphicsPath p = NiceButton.Round(new RectangleF(catR[i].X + 0.5f, catR[i].Y + 0.5f, catR[i].Width - 1, catR[i].Height - 1), 16f)) using (LinearGradientBrush br = new LinearGradientBrush(catR[i], Color.FromArgb(220, Theme.Gold), Color.FromArgb(220, Theme.Accent), 0f)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(br, p); g.SmoothingMode = SmoothingMode.Default; }
            else Hud.Fill(g, hv ? Color.FromArgb(44, 48, 72) : Color.FromArgb(28, 31, 46), catR[i], 8);
            Hud.Fill(g, CatC[i], new RectangleF(catR[i].X + 12, catR[i].Y + 12, 7, 7), 3.5f);
            Hud.Str(g, Cats[i], Hud.Name, catR[i].X + 24, catR[i].Y, catR[i].Width - 28, 30, a ? Color.White : hv ? Hud.Text : Hud.Muted, Hud.L);
        }
        // persos
        int y = ty + 46; rowR.Clear();
        List<CharStat> chars = new List<CharStat>(c.Chars);
        if (chars.Count == 0) foreach (KeyValuePair<string, long> kv in c.Team) { CharStat s = new CharStat(); s.Name = kv.Key; s.Dmg = kv.Value; chars.Add(s); }
        int k = cat; chars.Sort((a, b) => b.Get(k).CompareTo(a.Get(k)));
        long tot = 0, max = 1; foreach (CharStat s in chars) { tot += s.Get(cat); max = Math.Max(max, s.Get(cat)); }
        bool noData = c.Chars.Count == 0 && cat > 0;
        if (noData) { Hud.Str(g, "Pas de détail pour ce combat (enregistré avant la mise à jour).", Hud.Name, x0, y, rw, 20, Hud.Muted, Hud.L); y += 30; }
        else
        {
            int bottomMax = H - 120;
            for (int i = 0; i < chars.Count; i++)
            {
                CharStat s = chars[i]; long v = s.Get(cat); if (v <= 0 && cat > 0) continue;
                if (y > bottomMax) break;
                Rectangle rr = new Rectangle(x0 - 8, y - 6, rw + 16, 40); rowR.Add(new KeyValuePair<Rectangle, string>(rr, s.Name));
                bool isOpen = open == s.Name && cat == 0 && s.Spells.Count > 0;
                if (isOpen || hovRow == rowR.Count - 1) Hud.Fill(g, Color.FromArgb(24, 27, 40), new Rectangle(rr.X, rr.Y, rr.Width, isOpen ? 40 + Math.Min(s.Spells.Count, 8) * 22 + 6 : rr.Height), 10);
                if (i == 0 && v > 0) Hud.Str(g, "♛", Hud.Num, x0 - 2, y - 1, 16, 18, Hud.Gold, Hud.L);
                Hud.Dot(g, s.Name, x0 + 16, y, 1);
                Hud.Str(g, s.Name, Hud.Num, x0 + 42, y, 170, 17, Hud.Text, Hud.L);
                string sub2 = cat == 0 && s.Hits > 0 ? s.Hits + " coups" + (s.Spells.Count > 0 ? " · clic = sorts" : "") : "";
                Hud.Str(g, sub2, Hud.Small, x0 + 42, y + 17, 170, 14, Hud.Muted, Hud.L);
                int bx = x0 + 220, bw = rw - 220 - 150;
                Hud.Fill(g, Hud.Track, new RectangleF(bx, y + 7, bw, 5), 2.5f);
                Hud.Fill(g, Hud.CharColor(s.Name), new RectangleF(bx, y + 7, Math.Max(5, (float)(bw * v / max)), 5), 2.5f);
                Hud.Str(g, Hud.N(v), Hud.Num, x0 + rw - 140, y, 90, 18, Hud.Text, Hud.R);
                Hud.Str(g, (tot > 0 ? 100 * v / tot : 0) + " %", Hud.Small, x0 + rw - 44, y, 44, 18, Hud.Muted, Hud.R);
                y += 40;
                if (isOpen)
                {
                    long smax = 1; foreach (KeyValuePair<string, long> sp in s.Spells) smax = Math.Max(smax, sp.Value);
                    for (int j = 0; j < Math.Min(s.Spells.Count, 8); j++)
                    {
                        KeyValuePair<string, long> sp = s.Spells[j];
                        Hud.Str(g, sp.Key, Hud.Small, x0 + 42, y - 4, 170, 18, Hud.Text, Hud.L);
                        Hud.Fill(g, Hud.Track, new RectangleF(bx, y + 3, bw, 4), 2);
                        Hud.Fill(g, Hud.Mix(Hud.CharColor(s.Name), Hud.Bg, 0.7), new RectangleF(bx, y + 3, Math.Max(4, (float)(bw * sp.Value / smax)), 4), 2);
                        Hud.Str(g, Hud.N(sp.Value), Hud.Small, x0 + rw - 140, y - 4, 90, 18, Hud.Muted, Hud.R);
                        Hud.Str(g, (s.Dmg > 0 ? 100 * sp.Value / s.Dmg : 0) + " %", Hud.Small, x0 + rw - 44, y - 4, 44, 18, Hud.Muted, Hud.R);
                        y += 22;
                    }
                    y += 8;
                }
            }
        }
        // bas : XP, kamas, butin
        int by = H - 104;
        using (Pen pn = new Pen(Hud.Line)) g.DrawLine(pn, x0, by - 10, x0 + rw, by - 10);
        Hud.Str(g, "+" + Hud.Short(c.Xp) + " XP", Hud.Mid, x0, by, 140, 20, Hud.Violet, Hud.L);
        Hud.Str(g, "+" + Hud.N(c.Kamas) + " kamas", Hud.Mid, x0 + 150, by, 160, 20, Hud.Gold, Hud.L);
        Hud.Str(g, Hud.Caps("butin · " + c.Items + " objets"), Hud.Cap, x0 + 330, by + 4, 200, 14, Hud.Muted, Hud.L);
        int lx = x0, ly = by + 30;
        for (int i = 0; i < c.Loot.Count; i++)
        {
            KeyValuePair<string, long> kv = c.Loot[i]; string t = kv.Key + "  ×" + kv.Value; int w = Hud.PillWidth(t, Hud.Small);
            if (lx + w > x0 + rw && lx > x0) { lx = x0; ly += 24; }
            if (ly + 20 > H - 8) { Hud.Str(g, "+" + (c.Loot.Count - i), Hud.Small, x0 + rw - 40, H - 30, 40, 20, Hud.Muted, Hud.R); break; }
            GameData.Info gi = GameData.Get(kv.Key); Color nc = gi != null ? GameData.RarityColor(gi.Rarity) : Hud.Text;
            Hud.Pill(g, t, Hud.Small, nc, Hud.Chip, Hud.Mix(nc, Hud.Bg, 0.35), lx, ly, 20, 1); lx += w + 5;
        }
    }

    int ListHit(Point p) { if (p.X >= ListW || p.Y < ListTop || p.Y > ListBottom) return -1; int i = (p.Y - ListTop + scroll) / RowH; return i >= 0 && i < h.Count ? i : -1; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int a = ListHit(e.Location), b = -1, r = -1, c = clrR.Contains(e.Location) ? 1 : 0;
        for (int i = 0; i < 4; i++) if (catR[i].Contains(e.Location)) b = i;
        for (int i = 0; i < rowR.Count; i++) if (rowR[i].Key.Contains(e.Location)) r = i;
        if (a != hov || b != hovCat || r != hovRow || c != clrHov) { hov = a; hovCat = b; hovRow = r; clrHov = c; Invalidate(); }
        Cursor = a >= 0 || b >= 0 || r >= 0 || c == 1 ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hov = hovCat = hovRow = -1; clrHov = 0; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        int a = ListHit(e.Location); if (a >= 0) { sel = a; open = null; Invalidate(); return; }
        for (int i = 0; i < 4; i++) if (catR[i].Contains(e.Location)) { cat = i; open = null; Invalidate(); return; }
        for (int i = 0; i < rowR.Count; i++) if (rowR[i].Key.Contains(e.Location)) { open = open == rowR[i].Value ? null : rowR[i].Value; Invalidate(); return; }
        if (clrR.Contains(e.Location) && MessageBox.Show("Effacer tout l'historique des combats ?", "WakfuFocus", MessageBoxButtons.YesNo) == DialogResult.Yes) { meter.ClearHistory(); sel = 0; Fill(); }
        base.OnMouseDown(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (e.X < ListW) { int max = Math.Max(0, h.Count * RowH - (ListBottom - ListTop)); scroll = Math.Max(0, Math.Min(max, scroll - e.Delta / 2)); Invalidate(); }
        base.OnMouseWheel(e);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        if (k == Keys.Down && sel < h.Count - 1) { sel++; open = null; Invalidate(); return true; }
        if (k == Keys.Up && sel > 0) { sel--; open = null; Invalidate(); return true; }
        if (k == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, k);
    }
}

// Base des onglets : une fenetre sans bordure, posee dans la fenetre de reglages.
public class TabForm : Form
{
    public Action Relaid; public int WantH; public Rectangle[] CardsNow; public bool TwoCol;
    Dictionary<Control, int> tops; Dictionary<Control, int> lefts; Rectangle[] cards0; int h0;
    // Version aeree : tout est agrandi (positions, tailles, polices, cartes) a partir de la mise en page d'origine.
    public const float FX = 520f / 460f, FY = 1.10f, FF = 1.08f;
    Dictionary<Control, Size> sizes; Dictionary<Control, Font> fonts;
    public void Arrange(Rectangle[] cards)
    {
        if (cards == null) return;
        if (lefts == null) { lefts = new Dictionary<Control, int>(); foreach (Control c in Controls) lefts[c] = c.Left; }
        if (sizes == null) { sizes = new Dictionary<Control, Size>(); fonts = new Dictionary<Control, Font>(); foreach (Control c in Controls) { sizes[c] = c.Size; fonts[c] = c.Font; } }
        SuspendLayout();
        foreach (Control c in Controls)
        {
            Size sz; if (!sizes.TryGetValue(c, out sz)) { sz = c.Size; sizes[c] = sz; fonts[c] = c.Font; }
            Font f0 = fonts[c];
            if (c.Font == f0 || Math.Abs(c.Font.Size - f0.Size) < 0.01f) c.Font = new Font(f0.FontFamily, f0.Size * FF, f0.Style);
            c.SetBounds((int)Math.Round(c.Left * FX), (int)Math.Round(c.Top * FY), (int)Math.Round(sz.Width * FX), (int)Math.Round(sz.Height * FY));
        }
        Rectangle[] nr = new Rectangle[cards.Length];
        for (int i = 0; i < cards.Length; i++) nr[i] = new Rectangle((int)Math.Round(cards[i].X * FX), (int)Math.Round(cards[i].Y * FY), (int)Math.Round(cards[i].Width * FX), (int)Math.Round(cards[i].Height * FY));
        int hh = (int)Math.Round((h0 > 0 ? WantH : ClientSize.Height) * FY);
        ClientSize = new Size((int)Math.Round(460 * FX), hh); WantH = hh;
        lastCards = nr; Theme.CardsRaw(this, nr);
        ResumeLayout();
    }
    Rectangle[] lastCards;
    // Etire le fond jusqu'en bas de la fenetre (onglets plus courts que le plus grand).
    public void FillTo(int h)
    {
        if (h <= WantH) h = WantH;
        if (ClientSize.Height == h) return;
        ClientSize = new Size(ClientSize.Width, h);
        if (lastCards != null) Theme.CardsRaw(this, lastCards);
    }
    public virtual void Sync() { }
    public virtual void CancelCapture() { }
    protected void Snapshot(Rectangle[] cards)
    {
        tops = new Dictionary<Control, int>(); foreach (Control c in Controls) tops[c] = c.Top;
        lefts = new Dictionary<Control, int>(); foreach (Control c in Controls) lefts[c] = c.Left;
        cards0 = cards; h0 = ClientSize.Height; WantH = h0;
    }
    static int Sy(int y, int[] b) { int d = 0; for (int i = 0; i + 1 < b.Length; i += 2) if (b[i] < y) d += Math.Min(b[i + 1], y) - b[i]; return y - d; }
    // Cache des bandes horizontales (debut, fin, debut, fin...) et remonte ce qui est en dessous.
    protected void Collapse(params int[] b)
    {
        SuspendLayout();
        foreach (KeyValuePair<Control, int> kv in tops)
        {
            bool hid = false; for (int i = 0; i + 1 < b.Length; i += 2) if (kv.Value >= b[i] && kv.Value < b[i + 1]) hid = true;
            kv.Key.Visible = !hid; kv.Key.Top = Sy(kv.Value, b); int l0; if (lefts != null && lefts.TryGetValue(kv.Key, out l0)) kv.Key.Left = l0;
        }
        List<Rectangle> cs = new List<Rectangle>();
        foreach (Rectangle r in cards0) { int y0 = Sy(r.Y, b), y1 = Sy(r.Bottom, b); if (y1 - y0 >= 30) cs.Add(new Rectangle(r.X, y0, r.Width, y1 - y0)); }
        WantH = Sy(h0, b); ClientSize = new Size(TwoCol ? ClientSize.Width : ClientSize.Width, WantH);
        Theme.Cards(this, cs.ToArray());
        ResumeLayout();
        if (Relaid != null) Relaid();
    }
}

// Liste de choix dans le style du logiciel (remplace les listes deroulantes blanches de Windows).
public class Picker : NiceButton
{
    public string[] Items = new string[0]; int idx; public event EventHandler Changed; DateTime closedAt = DateTime.MinValue;
    public int Index { get { return idx; } set { idx = Math.Max(0, Math.Min(Items.Length - 1, value)); Text = Items.Length > 0 ? Items[idx] : ""; Invalidate(); } }
    public Picker()
    {
        Glyph = "";
        Click += delegate
        {
            // Un 2e clic sur la liste ouverte la ferme (au lieu de la rouvrir).
            if ((DateTime.UtcNow - closedAt).TotalMilliseconds < 300) return;
            ContextMenuStrip m = new ContextMenuStrip();
            m.Closed += delegate { closedAt = DateTime.UtcNow; };
            for (int i = 0; i < Items.Length; i++)
            {
                int k = i;
                ToolStripMenuItem it = new ToolStripMenuItem(Items[i], null, delegate { Index = k; if (Changed != null) Changed(this, EventArgs.Empty); });
                it.Checked = i == idx; m.Items.Add(it);
            }
            Theme.Menu(m); m.Show(this, new Point(0, Height));
        };
    }
}

public class TabBar : Control
{
    public string[] Items = new string[0], Glyphs = new string[0]; int sel, hov = -1; public event EventHandler Changed;
    Font f = new Font("Segoe UI", 9f), fb = new Font("Segoe UI Semibold", 9f);
    public int Selected { get { return sel; } set { sel = value; Invalidate(); } }
    public TabBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }
    // Onglets en forme de boutons : chacun a son fond, son contour et son icone.
    Rectangle[] Rects()
    {
        int n = Items.Length; Rectangle[] r = new Rectangle[n]; if (n == 0) return r;
        int gap = 6, x0 = 16, w = (Width - 2 * x0 - gap * (n - 1)) / n;
        for (int i = 0; i < n; i++) r[i] = new Rectangle(x0 + i * (w + gap), 4, w, Height - 8);
        return r;
    }
    int Hit(Point p) { Rectangle[] r = Rects(); for (int i = 0; i < r.Length; i++) if (r[i].Contains(p)) return i; return -1; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; Rectangle[] r = Rects();
        for (int i = 0; i < r.Length; i++)
        {
            bool a = i == sel, h = i == hov;
            using (GraphicsPath p = NiceButton.Round(new RectangleF(r[i].X + 0.5f, r[i].Y + 0.5f, r[i].Width - 1, r[i].Height - 1), 10f))
            {
                if (a) using (LinearGradientBrush br = new LinearGradientBrush(r[i], Color.FromArgb(220, Theme.Gold), Color.FromArgb(220, Theme.Accent), 0f)) g.FillPath(br, p);
                else using (Brush br = new SolidBrush(h ? Color.FromArgb(60, 64, 108) : Color.FromArgb(34, 36, 66))) g.FillPath(br, p);
                using (Pen pn = new Pen(a ? Color.FromArgb(200, 255, 255, 255) : h ? Theme.Accent : Color.FromArgb(90, 120, 150, 200))) g.DrawPath(pn, p);
            }
            Color fg = a ? Color.White : h ? Theme.Text : Theme.Muted;
            string gl = i < Glyphs.Length ? Glyphs[i] : null;
            Size ts = TextRenderer.MeasureText(Items[i], a ? fb : f);
            int gw = gl != null && Theme.SmallGlyph != null ? 18 : 0, tw = Math.Min(ts.Width, r[i].Width - gw - 8), x = r[i].X + (r[i].Width - gw - tw) / 2;
            if (gw > 0) TextRenderer.DrawText(g, gl, Theme.SmallGlyph, new Rectangle(x, r[i].Y, gw, r[i].Height), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Items[i], a ? fb : f, new Rectangle(x + gw, r[i].Y, tw + 4, r[i].Height), fg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hov) { hov = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hov = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { int h = Hit(e.Location); if (h >= 0 && h != sel) { sel = h; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); } base.OnMouseDown(e); }
}

// La fenetre de reglages : un seul endroit, quatre onglets, tout s'applique tout de suite.
public class HubForm : Form
{
    Settings s; WakfuFocusApp app; TabBar bar; Panel panel; TabForm[] tabs = new TabForm[4]; NiceButton helpB, closeB; int cur = -1;
    const int Top0 = 112, W = 520;
    public HubForm(Settings st, Icon icon, WakfuFocusApp owner)
    {
        s = st; app = owner; Text = "WakfuFocus - Réglages"; Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = true; ShowInTaskbar = true; StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f); BackColor = Theme.Bg; ForeColor = Theme.Text; ClientSize = new Size(W, 600);
        PictureBox logo = new PictureBox(); logo.SetBounds(20, 12, 40, 40); logo.SizeMode = PictureBoxSizeMode.Zoom; logo.Image = SettingsForm.LogoFromIco();
        Label title = new Label(); title.Text = "WakfuFocus"; title.SetBounds(66, 6, 260, 30); title.Font = new Font("Segoe UI Semibold", 15f); title.ForeColor = Theme.Text;
        Label sub = new Label(); sub.Text = "La bonne fenêtre, au bon moment."; sub.SetBounds(69, 35, 300, 18); sub.Font = new Font("Segoe UI", 8.25f); sub.ForeColor = Theme.Muted;
        Label ver = new Label(); ver.Text = "v" + WakfuFocusApp.AppVersion; ver.SetBounds(W - 90, 16, 74, 18); ver.TextAlign = ContentAlignment.MiddleRight; ver.ForeColor = Theme.Muted; ver.Font = sub.Font; ver.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        bar = new TabBar(); bar.Items = new string[] { "Bascule", "Persos", "Compteur", "Alertes" }; bar.Glyphs = new string[] { "\uE8AB", "\uE716", "\uE945", "\uEA8F" }; bar.SetBounds(0, 64, W, 44);
        bar.Changed += delegate { ShowTab(bar.Selected); };
        panel = new Panel(); panel.AutoScroll = true; panel.BackColor = Theme.Bg; panel.Location = new Point(0, Top0); panel.Size = new Size(W, 400);
        helpB = new NiceButton(); helpB.Kind = 2; helpB.Text = "Aide"; helpB.Glyph = ""; helpB.Click += delegate { using (Form h = SettingsForm.BuildHelp(Icon, Font)) h.ShowDialog(this); };
        closeB = new NiceButton(); closeB.Kind = 1; closeB.Text = "Fermer"; closeB.Glyph = ""; closeB.Click += delegate { Hide(); };
        Controls.AddRange(new Control[] { logo, title, sub, ver, bar, panel, helpB, closeB });
        Paint += delegate (object o, PaintEventArgs e) { using (LinearGradientBrush br = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, ClientSize.Width), 3), Theme.Gold, Theme.Accent, 0f)) e.Graphics.FillRectangle(br, 0, 0, ClientSize.Width, 3); };
        Deactivate += delegate { foreach (TabForm t in tabs) if (t != null) t.CancelCapture(); };
        Theme.DarkTitle(this);
        ShowTab(0);
        for (int k = 1; k < 4; k++) Ensure(k); // prets d'avance : le changement d'onglet est instantane
        DoLayout(); // hauteur fixe : celle du plus grand onglet
    }
    TabForm Make(int i)
    {
        if (i == 0) return new SettingsForm(s, Icon, app);
        if (i == 1) return new AdvancedForm(s, Icon, app);
        if (i == 2) return new MeterTab(s, app);
        return new MoreTab(s, app);
    }
    // Fenetre entierement double-tamponnee : plus de clignotement en changeant d'onglet.
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x02000000; return cp; } }
    TabForm Ensure(int i)
    {
        if (tabs[i] == null)
        {
            TabForm t = Make(i); t.TopLevel = false; t.FormBorderStyle = FormBorderStyle.None; t.Visible = false;
            t.TwoCol = true; t.Arrange(t.CardsNow);
            t.ClientSize = new Size(W, t.WantH); t.Location = new Point(0, 0);
            t.Relaid = delegate { DoLayout(); }; panel.Controls.Add(t); tabs[i] = t;
        }
        return tabs[i];
    }
    public void ShowTab(int i)
    {
        bool lk = IsHandleCreated && Visible;
        if (lk) { SendMessage(Handle, 0x000B, IntPtr.Zero, IntPtr.Zero); locked = true; }
        try
        {
        i = Math.Max(0, Math.Min(3, i));
        TabForm t = Ensure(i);
        SuspendLayout(); panel.SuspendLayout();
        for (int k = 0; k < 4; k++) if (tabs[k] != null && k != i) tabs[k].CancelCapture();
        cur = i; bar.Selected = i;
        t.Sync(); DoLayout(); panel.AutoScrollPosition = new Point(0, 0);
        t.Visible = true;
        for (int k = 0; k < 4; k++) if (tabs[k] != null && k != i && tabs[k].Visible) tabs[k].Visible = false;
        panel.ResumeLayout(true); ResumeLayout(true);
            }
        finally { if (lk) { locked = false; SendMessage(Handle, 0x000B, (IntPtr)1, IntPtr.Zero); RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100); } }
    }

    // Hauteur ajustee a chaque onglet, avec un glissement doux (pas de saut, pas de vide).
    int hTarget, wNow; double hNow; bool locked;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr r, IntPtr rgn, uint flags);
    void DoLayout()
    {
        if (cur < 0 || tabs[cur] == null) return; TabForm t = tabs[cur];
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        int maxP = Math.Max(200, wa.Height - Top0 - 56 - SystemInformation.CaptionHeight - 24);
        int ph = Math.Min(t.WantH, maxP); bool sc = t.WantH > ph;
        int w = W + (sc ? SystemInformation.VerticalScrollBarWidth : 0);
        if (t.ClientSize.Width != W) t.ClientSize = new Size(W, t.ClientSize.Height);
        t.FillTo(t.WantH);
        panel.AutoScroll = sc; wNow = w; bar.Width = w;
        hTarget = Top0 + ph + 56;
        hNow = hTarget;
        if (!IsHandleCreated || !Visible || locked) { ApplyH(); return; }
        // tout change d'un coup, sans redessiner entre deux : pas de clignotement
        SendMessage(Handle, 0x000B, IntPtr.Zero, IntPtr.Zero);
        try { ApplyH(); }
        finally { SendMessage(Handle, 0x000B, (IntPtr)1, IntPtr.Zero); RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100); }
    }
    void ApplyH()
    {
        int h = (int)Math.Round(hNow), ph = h - Top0 - 56;
        SuspendLayout();
        panel.Size = new Size(wNow, Math.Max(10, ph));
        ClientSize = new Size(wNow, h);
        helpB.SetBounds(16, Top0 + ph + 10, 96, 36); closeB.SetBounds(wNow - 16 - 110, Top0 + ph + 10, 110, 36);
        ResumeLayout();
        Rectangle wa = Screen.FromControl(this).WorkingArea;
        if (Visible && Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
    }
    // La croix cache la fenetre (le logiciel continue pres de l'horloge).
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; foreach (TabForm t in tabs) if (t != null) t.CancelCapture(); Hide(); }
        base.OnFormClosing(e);
    }
    public void RefreshState() { SettingsForm f = tabs[0] as SettingsForm; if (f != null) f.RefreshState(); }
    public void SyncAll() { foreach (TabForm t in tabs) if (t != null) t.Sync(); }
}

// Onglet Compteur : tout ce qui concerne la petite fenetre par-dessus le jeu.
public class MeterTab : TabForm
{
    Settings s; WakfuFocusApp app; bool loading = true;
    CheckBox cbMeter, cbHide, cbClick, cbKeep, cbSum, cbCommon, cbUses; CheckBox[] m = new CheckBox[10]; Picker op, dur;
    PictureBox pv; Meter dm; MeterForm pf;
    static readonly string[] Demo = { "Iopette", "Cr\u00e2line", "Sadidou" };
    static readonly int[] Durs = { 5, 10, 15, 30, 60, 0 }, Ops = { 100, 90, 75, 60, 45 };
    public MeterTab(Settings cur, WakfuFocusApp owner)
    {
        s = cur; app = owner; FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(460, 672); Font = new Font("Segoe UI", 9.5f);
        Font small = new Font("Segoe UI", 8.25f), secF = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        Func<string, int, Label> Sec = (t, y) => { Label l = new Label(); l.Text = t; l.SetBounds(28, y, 400, 18); return l; };
        Func<string, int, int, int, CheckBox> CB = (t, x, y, w) => { CheckBox c = new CheckBox(); c.Text = t; c.SetBounds(x, y, w, 24); c.CheckedChanged += delegate { Save(); }; return c; };
        Label s1 = Sec("CE QUE MONTRE LE COMPTEUR", 24);
        cbMeter = CB("Afficher le compteur par-dessus le jeu", 28, 46, 404);
        string[] nm = { "Dégâts par perso", "XP par heure", "Kamas gagnés", "Butin ramassé", "Soins donnés", "Armure donnée", "Dégâts reçus", "Part des invocations", "Ennemis", "Total de la session" };
        for (int i = 0; i < 10; i++) m[i] = CB(nm[i], i % 2 == 0 ? 28 : 236, 78 + (i / 2) * 24, 196);
        Label i1 = new Label(); i1.Text = "Glisser = déplacer · clic sur un perso = détail par sort · clic droit = menu."; i1.SetBounds(28, 202, 404, 18); i1.ForeColor = Color.DimGray;

        Label s2 = Sec("COMPORTEMENT", 248);
        cbHide = CB("Cacher hors combat (garde les kamas et le butin)", 28, 270, 404);
        cbClick = CB("Laisser passer les clics (ne bouge plus en jouant)", 28, 294, 404);
        cbKeep = CB("Garder les totaux quand je ferme WakfuFocus", 28, 318, 404);
        Label lo = new Label(); lo.Text = "Opacité :"; lo.SetBounds(28, 354, 120, 22);
        op = new Picker(); op.SetBounds(150, 349, 130, 30); string[] oi = new string[Ops.Length]; for (int i = 0; i < Ops.Length; i++) oi[i] = Ops[i] + " %"; op.Items = oi; op.Changed += delegate { Save(); };

        Label s3 = Sec("FIN DE COMBAT", 408);
        cbSum = CB("Afficher un résumé à la fin de chaque combat", 28, 430, 404);
        Label ld = new Label(); ld.Text = "Reste affiché :"; ld.SetBounds(28, 466, 120, 22);
        dur = new Picker(); dur.SetBounds(150, 461, 282, 30); string[] di = new string[Durs.Length]; for (int i = 0; i < Durs.Length; i++) di[i] = Durs[i] == 0 ? "jusqu'à ce que je clique dessus" : Durs[i] + " secondes"; dur.Items = di; dur.Changed += delegate { Save(); };
        NiceButton hist = new NiceButton(); hist.Text = "Historique des combats"; hist.Glyph = ""; hist.SetBounds(28, 502, 200, 34); hist.Click += delegate { app.OpenHistory(); };
        NiceButton reset = new NiceButton(); reset.Text = "Remettre à zéro"; reset.Glyph = ""; reset.SetBounds(236, 502, 196, 34);
        reset.Click += delegate { if (MessageBox.Show("Remettre à zéro les dégâts, l'XP, les kamas et le butin de la session ?", "WakfuFocus", MessageBoxButtons.YesNo) == DialogResult.Yes) app.ResetMeter(); };

        Label s4 = Sec("BUTIN", 564);
        cbCommon = CB("Montrer aussi les ressources communes", 28, 586, 404);
        cbUses = CB("Montrer \u00e0 quel m\u00e9tier sert chaque ressource", 28, 610, 404);
        Label i4 = new Label(); i4.Text = "Les couleurs suivent la raret\u00e9 (donn\u00e9es officielles d'Ankama)."; i4.SetBounds(28, 636, 404, 18); i4.ForeColor = Color.DimGray;
        Controls.AddRange(new Control[] { s1, cbMeter, i1, s2, cbHide, cbClick, cbKeep, lo, op, s3, cbSum, ld, dur, hist, reset, s4, cbCommon, cbUses, i4 }); Controls.AddRange(m);
        Theme.Apply(this, new Rectangle[] { new Rectangle(16, 12, 428, 216), new Rectangle(16, 236, 428, 152), new Rectangle(16, 396, 428, 150), new Rectangle(16, 552, 428, 110) });
        foreach (Label l in new Label[] { s1, s2, s3, s4 }) { l.ForeColor = Theme.Gold; l.Font = secF; }
        i1.Font = small; i4.Font = small;
        Theme.Header(this, s4, "\uE7B8"); Theme.Ico(this, cbCommon, "\uE7B8", Color.FromArgb(120, 230, 150)); Theme.Ico(this, cbUses, "\uE90F", Theme.Accent);
        Theme.Header(this, s1, ""); Theme.Header(this, s2, ""); Theme.Header(this, s3, "");
        Color or = Color.FromArgb(255, 190, 90), gr = Color.FromArgb(120, 230, 150), ye = Color.FromArgb(240, 200, 110), re = Color.FromArgb(255, 125, 125), vi = Color.FromArgb(190, 165, 255);
        string[] gl = { "", "", "", "", "", "", "", "", "", "" };
        Color[] gc = { or, Theme.Gold, ye, gr, gr, ye, re, vi, Theme.Accent, Theme.Accent };
        for (int i = 0; i < 10; i++) Theme.Ico(this, m[i], gl[i], gc[i]);
        Theme.Ico(this, cbMeter, "", or); Theme.Ico(this, cbHide, "", Theme.Accent); Theme.Ico(this, cbClick, "", Theme.Accent); Theme.Ico(this, cbKeep, "", Theme.Accent); Theme.Ico(this, cbSum, "", Theme.Accent);
        // Apercu en haut de l'onglet : un faux combat, dessine avec les reglages choisis
        const int PH = 328;
        foreach (Control c in Controls) c.Top += PH;
        ClientSize = new Size(ClientSize.Width, ClientSize.Height + PH);
        List<Rectangle> cs = new List<Rectangle>(); cs.Add(new Rectangle(16, 12, 428, PH - 8)); foreach (Rectangle r in CardsNow) cs.Add(new Rectangle(r.X, r.Y + PH, r.Width, r.Height));
        Label s0 = Sec("APERÇU", 24); s0.ForeColor = Theme.Gold; s0.Font = secF; s0.BackColor = Color.Transparent;
        Label i0 = new Label(); i0.Text = "Faux combat de démonstration : change un réglage, l'aperçu suit."; i0.SetBounds(28, PH - 34, 404, 18); i0.ForeColor = Theme.Muted; i0.Font = small; i0.BackColor = Color.Transparent;
        pv = new PictureBox(); pv.SetBounds(28, 46, 404, PH - 84); pv.SizeMode = PictureBoxSizeMode.Zoom; pv.BackColor = Color.Transparent;
        Controls.AddRange(new Control[] { s0, i0, pv }); Theme.Header(this, s0, "");
        Theme.Cards(this, cs.ToArray());
        WantH = ClientSize.Height;
        Sync();
    }
    public override void Sync()
    {
        loading = true;
        cbMeter.Checked = s.MeterOn;
        bool[] v = { s.MDmg, s.MXp, s.MKamas, s.MLoot, s.MHeal, s.MArmor, s.MTaken, s.MSummon, s.MFoes, s.MSession };
        for (int i = 0; i < 10; i++) m[i].Checked = v[i];
        cbHide.Checked = s.MHideOut; cbClick.Checked = s.MClick; cbKeep.Checked = s.MKeep; cbSum.Checked = s.MSummary; cbCommon.Checked = s.MLootCommon; cbUses.Checked = s.MLootUses;
        int oi = Array.IndexOf(Ops, s.MOpacity); op.Index = oi < 0 ? 1 : oi;
        dur.Index = Math.Max(0, Array.IndexOf(Durs, s.MSumSecs));
        loading = false;
        UpdatePreview();
    }
    static string L(int sec, string chan, string msg) { DateTime t = DateTime.Today.AddHours(12).AddSeconds(sec); return t.ToString("HH:mm:ss") + ",000 - [" + chan + "] " + msg; }
    void BuildDemo()
    {
        dm = new Meter(); DateTime now = DateTime.UtcNow; dm.Clock = delegate { return now; };
        dm.IsAlly = n => Array.IndexOf(Demo, n) >= 0;
        List<string> l = new List<string>(); string C = "Information (combat)", J = "Information (jeu)";
        string[] sp = { "Épée Céleste", "Flèche Explosive", "Ronce" }; int[] dmg = { 640, 520, 310 };
        int t = 0;
        for (int f = 0; f < 2; f++)
        {
            for (int turn = 0; turn < (f == 0 ? 5 : 3); turn++)
            {
                for (int c = 0; c < 3; c++) { l.Add(L(t++, C, Demo[c] + " lance le sort " + sp[c])); l.Add(L(t++, C, "Bouftou Royal: -" + (dmg[c] + 37 * turn) + " PV (Feu)")); }
                l.Add(L(t++, C, "Sadidou: +" + (180 + 20 * turn) + " PV (Eau)")); l.Add(L(t++, C, "Crâline: " + (150 + 30 * turn) + " Armure"));
                l.Add(L(t++, C, "Bouftou Royal lance le sort Morsure")); l.Add(L(t++, C, "Iopette: -" + (260 + 15 * turn) + " PV (Terre)"));
            }
            if (f == 0)
            {
                l.Add(L(t++, C, "Combat terminé, cliquez ici pour rouvrir l'écran de fin de combat."));
                l.Add(L(t, C, "Iopette : +1 250 000 points d'XP.  Prochain niveau dans : 40 000 000."));
                l.Add(L(t, C, "Crâline : +1 100 000 points d'XP.  Prochain niveau dans : 52 000 000."));
                l.Add(L(t++, J, "Vous avez gagné 418 kamas."));
                l.Add(L(t, J, "Vous avez ramassé 12x Jeton Solide.")); l.Add(L(t, J, "Vous avez ramassé 3x Gelée Fraise.")); l.Add(L(t++, J, "Vous avez ramassé 1x Bave de Mimic."));
                t += 40;
            }
        }
        foreach (string x in l) { now = DateTime.UtcNow; dm.FeedLine(x); dm.TakeSummary(); }
        dm.DemoHours = 0.5;
    }
    void UpdatePreview()
    {
        if (pv == null) return;
        try
        {
            if (dm == null) BuildDemo();
            if (pf == null) { pf = new MeterForm(dm, s, null); pf.Freeze(); pf.StartPosition = FormStartPosition.Manual; pf.Location = new Point(-6000, -6000); pf.Show(); pf.Location = new Point(-6000, -6000); }
            MeterForm.OwnTest = n => Array.IndexOf(Demo, n) >= 0; // seul l'apercu (sans app) s'en sert
            pf.Snap(); pf.Freeze();
            Bitmap b = new Bitmap(pf.Width, pf.Height); pf.DrawToBitmap(b, new Rectangle(0, 0, pf.Width, pf.Height));
            Image old = pv.Image; pv.Image = b; if (old != null) old.Dispose();
        }
        catch { }
    }
    void Save()
    {
        if (loading) return;
        s.MeterOn = cbMeter.Checked;
        s.MDmg = m[0].Checked; s.MXp = m[1].Checked; s.MKamas = m[2].Checked; s.MLoot = m[3].Checked; s.MHeal = m[4].Checked; s.MArmor = m[5].Checked; s.MTaken = m[6].Checked; s.MSummon = m[7].Checked; s.MFoes = m[8].Checked; s.MSession = m[9].Checked;
        s.MHideOut = cbHide.Checked; s.MClick = cbClick.Checked; s.MKeep = cbKeep.Checked; s.MSummary = cbSum.Checked; s.MLootCommon = cbCommon.Checked; s.MLootUses = cbUses.Checked;
        s.MOpacity = Ops[op.Index]; s.MSumSecs = Durs[dur.Index];
        s.Save();
        if (app != null) { app.ApplyMeter(); app.RefreshMeterStyle(); }
        UpdatePreview();
    }
}

// Onglet Alertes et equipes : alertes, equipes enregistrees, mises a jour, partage.
public class MoreTab : TabForm
{
    Settings s; WakfuFocusApp app; ListBox teams; CheckBox cbAlert, cbUpd, cbRare; Picker notif, rare; Label data; bool loading = true;
    public MoreTab(Settings cur, WakfuFocusApp owner)
    {
        s = cur; app = owner; FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(460, 584); Font = new Font("Segoe UI", 9.5f);
        Font small = new Font("Segoe UI", 8.25f), secF = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        Func<string, int, Label> Sec = (t, y) => { Label l = new Label(); l.Text = t; l.SetBounds(28, y, 400, 18); return l; };
        Label s1 = Sec("ALERTES", 24);
        cbAlert = new CheckBox(); cbAlert.Text = "Son + notification : message privé ou échange reçu"; cbAlert.SetBounds(28, 46, 404, 24); cbAlert.CheckedChanged += delegate { Save(); };
        Label ln = new Label(); ln.Text = "Notifications :"; ln.SetBounds(28, 116, 120, 22);
        notif = new Picker(); notif.SetBounds(150, 111, 282, 30); notif.Items = new string[] { "en haut au centre de l'écran du jeu", "à côté du compteur", "notifications Windows" }; notif.Changed += delegate { Save(); };

        Label s2 = Sec("ÉQUIPES", 170);
        teams = new ListBox(); teams.SetBounds(28, 194, 260, 100); teams.BorderStyle = BorderStyle.None; teams.IntegralHeight = false;
        NiceButton load = new NiceButton(); load.Kind = 1; load.Text = "Charger"; load.Glyph = ""; load.SetBounds(298, 194, 134, 30);
        NiceButton save = new NiceButton(); save.Text = "Enregistrer…"; save.Glyph = ""; save.SetBounds(298, 229, 134, 30);
        NiceButton del = new NiceButton(); del.Text = "Supprimer"; del.Glyph = ""; del.SetBounds(298, 264, 134, 30);
        load.Click += delegate { int i = teams.SelectedIndex; if (i >= 0 && i < s.Teams.Count) app.LoadTeam(s.Teams[i]); };
        save.Click += delegate { app.SaveTeam(); FillTeams(); };
        del.Click += delegate { int i = teams.SelectedIndex; if (i >= 0 && i < s.Teams.Count) { s.Teams.RemoveAt(i); s.Save(); FillTeams(); } };
        teams.DoubleClick += delegate { int i = teams.SelectedIndex; if (i >= 0 && i < s.Teams.Count) app.LoadTeam(s.Teams[i]); };
        Label i2 = new Label(); i2.Text = "Une équipe garde les noms des persos, leurs touches et le rangement."; i2.SetBounds(28, 302, 404, 18); i2.ForeColor = Color.DimGray;

        Label s3 = Sec("MISES À JOUR ET PARTAGE", 354);
        NiceButton upd = new NiceButton(); upd.Text = "Chercher une mise à jour"; upd.Glyph = ""; upd.SetBounds(28, 378, 200, 34); upd.Click += delegate { app.CheckUpdate(true); };
        NiceButton share = new NiceButton(); share.Text = "Partager le logiciel"; share.Glyph = ""; share.SetBounds(236, 378, 196, 34); share.Click += delegate { app.MakeShare(); };
        cbUpd = new CheckBox(); cbUpd.Text = "Me prévenir quand une nouvelle version sort"; cbUpd.SetBounds(28, 420, 404, 24); cbUpd.CheckedChanged += delegate { Save(); };

        Label s4 = Sec("DONN\u00c9ES DU JEU", 472);
        cbRare = new CheckBox(); cbRare.Text = "Alerte drop rare \u00e0 partir de :"; cbRare.SetBounds(28, 74, 230, 24); cbRare.CheckedChanged += delegate { Save(); };
        rare = new Picker(); rare.SetBounds(262, 70, 170, 30); rare.Items = new string[] { "Mythique", "L\u00e9gendaire", "Relique", "\u00c9pique" }; rare.Changed += delegate { Save(); };
        data = new Label(); data.SetBounds(28, 498, 260, 20); data.ForeColor = Color.DimGray;
        NiceButton dl = new NiceButton(); dl.Text = "Mettre \u00e0 jour"; dl.Glyph = "\uE896"; dl.SetBounds(298, 493, 134, 30);
        dl.Click += delegate { data.Text = "Donn\u00e9es : t\u00e9l\u00e9chargement\u2026"; Thread t = new Thread(delegate () { GameData.Update(true); try { BeginInvoke(new MethodInvoker(delegate { data.Text = "Donn\u00e9es : " + GameData.Status; })); } catch { } }); t.IsBackground = true; t.Start(); };
        Label cr = new Label(); cr.Text = "Raret\u00e9s, niveaux et recettes : donn\u00e9es officielles d'Ankama. " + GameData.Copyright; cr.SetBounds(28, 530, 404, 34); cr.ForeColor = Color.DimGray;
        Controls.AddRange(new Control[] { s1, cbAlert, ln, notif, s2, load, save, del, i2, s3, upd, share, cbUpd, s4, cbRare, rare, data, dl, cr });
        Theme.Apply(this, new Rectangle[] { new Rectangle(16, 12, 428, 140), new Rectangle(16, 158, 428, 176), new Rectangle(16, 340, 428, 112), new Rectangle(16, 458, 428, 116) });
        Controls.Add(teams); teams.BackColor = Theme.Panel; teams.ForeColor = Theme.Text;
        foreach (Label l in new Label[] { s1, s2, s3, s4 }) { l.ForeColor = Theme.Gold; l.Font = secF; }
        i2.Font = small; data.Font = small; cr.Font = small;
        Theme.Header(this, s4, "\uE7B8");
        Theme.Header(this, s1, ""); Theme.Header(this, s2, ""); Theme.Header(this, s3, "");
        Theme.Ico(this, cbRare, "\uE7B8", Color.FromArgb(255, 220, 80)); Theme.Ico(this, cbAlert, "", Theme.Accent); Theme.Ico(this, cbUpd, "", Theme.Accent);
        WantH = ClientSize.Height;
        Sync();
    }
    void FillTeams()
    {
        teams.Items.Clear();
        foreach (string t in s.Teams) { string nm; try { nm = Encoding.UTF8.GetString(Convert.FromBase64String(t.Split('|')[0])); } catch { nm = "?"; } teams.Items.Add(nm); }
        if (teams.Items.Count == 0) teams.Items.Add("(aucune : clique sur Enregistrer)");
    }
    public override void Sync()
    {
        loading = true;
        cbAlert.Checked = s.MAlert; cbUpd.Checked = s.MUpdate; notif.Index = Math.Max(0, Math.Min(2, s.MNotif));
        cbRare.Checked = s.MRare; rare.Index = s.MRareMin <= 3 ? 0 : s.MRareMin == 4 ? 1 : s.MRareMin == 5 ? 2 : 3;
        data.Text = "Donn\u00e9es : " + GameData.Status;
        FillTeams();
        loading = false;
    }
    void Save()
    {
        if (loading) return;
        s.MAlert = cbAlert.Checked; s.MUpdate = cbUpd.Checked; s.MNotif = notif.Index;
        s.MRare = cbRare.Checked; s.MRareMin = new int[] { 3, 4, 5, 6 }[rare.Index]; s.Save();
    }
}

public class AdvancedForm : TabForm
{
    Settings s; WakfuFocusApp app;
    ComboBox[] names = new ComboBox[6]; NiceButton[] kb = new NiceButton[6]; Shortcut[] keys = new Shortcut[6];
    CheckBox cbChar, cbAuto, cbMeter, mXp, mHeal, mArmor, mTaken, mFoes, mSession, mKeep, mKamas, mDmg, mLoot; NiceButton modeB; int mode; int cap = -1;
    static readonly string[] Modes = { "Empilées en plein écran", "Côte à côte", "Une par écran" };
    static string KeyText(Shortcut k) { return k == null ? "Aucune touche" : k.ToString(); }

    public AdvancedForm(Settings cur, Icon icon, WakfuFocusApp owner)
    {
        s = cur; app = owner; mode = Math.Max(0, Math.Min(2, s.ArrangeMode));
        Text = "WakfuFocus - Persos, fen\u00eatres, compteur"; Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(460, 848);
        Font = new Font("Segoe UI", 9.5f); ShowInTaskbar = false;
        List<Control> all = new List<Control>();

        Label s1 = new Label(); s1.Text = "TOUCHE PAR PERSO"; s1.SetBounds(28, 24, 400, 18);
        cbChar = new CheckBox(); cbChar.Text = "Activer les touches par perso"; cbChar.Checked = s.CharKeys; cbChar.SetBounds(28, 46, 404, 24);
        Label i1 = new Label(); i1.Text = "Mets le nom exact du perso (celui du titre de sa fenêtre). Les héros d'une même fenêtre sont reconnus après un premier combat."; i1.SetBounds(28, 72, 404, 34); i1.ForeColor = Color.DimGray;
        all.AddRange(new Control[] { s1, cbChar, i1 });
        List<string> known = app != null ? app.KnownChars() : new List<string>();
        for (int i = 0; i < 6; i++)
        {
            int y = 112 + i * 38;
            ComboBox cb = new ComboBox(); cb.DropDownStyle = ComboBoxStyle.DropDown; cb.SetBounds(28, y + 4, 230, 26);
            foreach (string k in known) cb.Items.Add(k);
            cb.Text = s.CharName[i] ?? "";
            keys[i] = s.CharKey[i] == null ? null : Shortcut.Parse(s.CharKey[i].Serialize());
            NiceButton b = new NiceButton(); b.Text = KeyText(keys[i]); b.SetBounds(266, y, 166, 32);
            int t = i; b.Click += delegate { StartCap(t); };
            names[i] = cb; kb[i] = b; all.Add(cb); all.Add(b);
        }
        Label h1 = new Label(); h1.Text = "Clique sur la touche puis appuie sur la nouvelle (clavier ou bouton latéral). Échap = aucune."; h1.SetBounds(28, 342, 404, 34); h1.ForeColor = Color.DimGray;

        Label s2 = new Label(); s2.Text = "RANGEMENT DES FENÊTRES"; s2.SetBounds(28, 400, 400, 18);
        modeB = new NiceButton(); modeB.SetBounds(28, 424, 214, 36); modeB.Text = Modes[mode];
        modeB.Click += delegate { mode = (mode + 1) % 3; modeB.Text = Modes[mode]; Apply(); };
        NiceButton now = new NiceButton(); now.Kind = 1; now.Text = "Ranger maintenant"; now.SetBounds(250, 424, 182, 36);
        now.Click += delegate { s.ArrangeMode = mode; app.ArrangeWindows(); };
        cbAuto = new CheckBox(); cbAuto.Text = "Ranger tout seul quand une fenêtre Wakfu s'ouvre"; cbAuto.Checked = s.ArrangeAuto; cbAuto.SetBounds(28, 468, 404, 24);
        Label i2 = new Label(); i2.Text = "Empilées : toutes en plein écran au même endroit (idéal avec la bascule). Côte à côte : écran partagé. Une par écran : avec plusieurs écrans."; i2.SetBounds(28, 494, 404, 34); i2.ForeColor = Color.DimGray;

        NiceButton ok = new NiceButton(); ok.Kind = 1; ok.Text = "Enregistrer"; ok.SetBounds(232, 798, 122, 38);
        ok.Click += delegate { Apply(); Close(); };
        NiceButton close = new NiceButton(); close.Text = "Fermer"; close.SetBounds(360, 798, 84, 38); close.Click += delegate { Close(); };
        Label s3m = new Label(); s3m.Text = "COMPTEUR (PAR-DESSUS LE JEU)"; s3m.SetBounds(28, 558, 400, 18);
        cbMeter = new CheckBox(); cbMeter.Text = "Afficher le compteur"; cbMeter.Checked = s.MeterOn; cbMeter.SetBounds(28, 580, 200, 24);
        Func<string, bool, int, int, CheckBox> CB = (txt, val, x, y) => { CheckBox c = new CheckBox(); c.Text = txt; c.Checked = val; c.SetBounds(x, y, 200, 24); return c; };
        mXp = CB("XP par heure", s.MXp, 28, 608); mHeal = CB("Soins donnés", s.MHeal, 236, 608);
        mArmor = CB("Armure donnée", s.MArmor, 28, 632); mTaken = CB("Dégâts reçus", s.MTaken, 236, 632);
        mFoes = CB("Ennemis", s.MFoes, 28, 656); mSession = CB("Total de la session", s.MSession, 236, 656);
        mKeep = CB("Garder après fermeture", s.MKeep, 28, 680); mKamas = CB("Kamas gagnés", s.MKamas, 236, 680); mLoot = CB("Butin ramassé", s.MLoot, 28, 704); mDmg = CB("Dégâts par perso", s.MDmg, 236, 580);
        NiceButton resetB = new NiceButton(); resetB.Text = "Remettre à zéro (dégâts, XP, kamas)"; resetB.SetBounds(28, 734, 262, 32); NiceButton extB = new NiceButton(); extB.Kind = 2; extB.Text = "Combats, \u00e9quipes\u2026"; extB.SetBounds(296, 734, 136, 32); extB.Click += delegate { app.OpenExtras(); }; resetB.Click += delegate { app.ResetMeter(); };
        Label i3 = new Label(); i3.Text = "Sur le compteur : glisser = déplacer · clic sur un perso = détail · clic droit = réglages."; i3.SetBounds(28, 770, 404, 20); i3.ForeColor = Color.DimGray;
        NiceButton shareB = new NiceButton(); shareB.Text = "Partager le logiciel"; shareB.SetBounds(16, 798, 170, 38); shareB.Click += delegate { app.MakeShare(); };
        all.AddRange(new Control[] { h1, s2, modeB, now, cbAuto, i2, s3m, cbMeter, mXp, mHeal, mArmor, mTaken, mFoes, mSession, mKeep, mKamas, mDmg, mLoot, resetB, extB, i3, shareB, ok, close });
        Controls.AddRange(all.ToArray());
        foreach (Control c in Controls) c.MouseDown += OnAnyMouseDown;
        MouseDown += OnAnyMouseDown;
        Theme.Apply(this, new Rectangle[] { new Rectangle(16, 12, 428, 372), new Rectangle(16, 390, 428, 150), new Rectangle(16, 546, 428, 244) });
        Font small = new Font("Segoe UI", 8.25f), secF = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        foreach (Label l in new Label[] { s1, s2, s3m }) { l.ForeColor = Theme.Gold; l.Font = secF; }
        Theme.Header(this, s1, ""); Theme.Header(this, s2, ""); Theme.Header(this, s3m, "");
        Theme.Ico(this, cbChar, "", Theme.Accent); Theme.Ico(this, cbAuto, "", Theme.Accent); Theme.Ico(this, cbMeter, "", Color.FromArgb(255, 190, 90));
        Theme.Ico(this, mXp, "", Theme.Gold); Theme.Ico(this, mHeal, "", Color.FromArgb(120, 230, 150)); Theme.Ico(this, mArmor, "", Color.FromArgb(240, 200, 110));
        Theme.Ico(this, mTaken, "", Color.FromArgb(255, 125, 125)); Theme.Ico(this, mFoes, "", Theme.Accent); Theme.Ico(this, mSession, "", Theme.Accent); Theme.Ico(this, mKeep, "", Theme.Accent); Theme.Ico(this, mKamas, "\uE8C7", Color.FromArgb(240, 200, 110)); Theme.Ico(this, mDmg, "\uE945", Color.FromArgb(255, 190, 90)); Theme.Ico(this, mLoot, "\uE7B8", Color.FromArgb(120, 230, 150));
        for (int i = 0; i < 6; i++) { Theme.Ico(this, names[i], "", Theme.Muted); kb[i].Glyph = ""; }
        modeB.Glyph = "\uE8AB"; now.Glyph = "\uE80A"; resetB.Glyph = "\uE72C"; shareB.Glyph = "\uE72D"; ok.Glyph = "\uE74E"; close.Glyph = "\uE711";
        foreach (Label l in new Label[] { i1, h1, i2, i3 }) l.Font = small;
        cbChar.CheckedChanged += delegate { Apply(); }; cbAuto.CheckedChanged += delegate { Apply(); };
        for (int i = 0; i < 6; i++) { names[i].Leave += delegate { Apply(); }; names[i].SelectedIndexChanged += delegate { BeginInvoke(new MethodInvoker(Apply)); }; }
        Snapshot(new Rectangle[] { new Rectangle(16, 12, 428, 372), new Rectangle(16, 390, 428, 150) });
        Collapse(552, 848);
        loading = false;
    }
    bool loading = true;
    public override void CancelCapture() { EndCap(); Apply(); }
    public override void Sync()
    {
        loading = true;
        cbChar.Checked = s.CharKeys; cbAuto.Checked = s.ArrangeAuto; mode = Math.Max(0, Math.Min(2, s.ArrangeMode)); modeB.Text = Modes[mode];
        for (int i = 0; i < 6; i++) { names[i].Text = s.CharName[i] ?? ""; keys[i] = s.CharKey[i] == null ? null : Shortcut.Parse(s.CharKey[i].Serialize()); kb[i].Text = KeyText(keys[i]); }
        loading = false;
    }

    void StartCap(int i) { EndCap(); cap = i; kb[i].Text = "Appuie…"; app.SetCapture(true, b => OnAnyMouseDown(this, new MouseEventArgs(b == 1 ? MouseButtons.XButton1 : MouseButtons.XButton2, 1, 0, 0, 0))); ActiveControl = null; Focus(); }
    void EndCap() { if (cap < 0) return; int c = cap; cap = -1; kb[c].Text = KeyText(keys[c]); app.SetCapture(false); Apply(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); EndCap(); }
    protected override void OnFormClosing(FormClosingEventArgs e) { EndCap(); base.OnFormClosing(e); }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (cap >= 0)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.ShiftKey || code == Keys.ControlKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin) return true;
            if (code == Keys.Escape) keys[cap] = null;
            else { Shortcut sc = new Shortcut(); sc.KeyData = keyData; keys[cap] = sc; }
            EndCap(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void OnAnyMouseDown(object sender, MouseEventArgs e)
    {
        if (cap < 0) return;
        if (e.Button == MouseButtons.XButton1 || e.Button == MouseButtons.XButton2)
        {
            Shortcut sc = new Shortcut(); sc.IsMouse = true; sc.MouseButton = e.Button == MouseButtons.XButton1 ? 1 : 2;
            keys[cap] = sc; EndCap();
        }
    }

    void Apply()
    {
        if (loading) return;
        bool same = s.CharKeys == cbChar.Checked && s.ArrangeMode == mode && s.ArrangeAuto == cbAuto.Checked;
        for (int i = 0; i < 6; i++) if ((s.CharName[i] ?? "") != names[i].Text.Trim() || (s.CharKey[i] == null ? "" : s.CharKey[i].Serialize()) != (keys[i] == null ? "" : keys[i].Serialize())) same = false;
        if (same) return;
        s.CharKeys = cbChar.Checked;
        for (int i = 0; i < 6; i++) { s.CharName[i] = names[i].Text.Trim(); s.CharKey[i] = keys[i]; }
        s.ArrangeMode = mode; s.ArrangeAuto = cbAuto.Checked;
        s.Save(); if (app != null) app.AfterApply();
    }
}

// Carte de l'aide : icone, titre et lignes, dessinee a la main.
public class HelpCard : Control
{
    public string Glyph, Title; public Color Tint; public string[] Lines;
    Font tf, bf;
    public HelpCard(string glyph, Color tint, string title, params string[] lines)
    {
        Glyph = glyph; Tint = tint; Title = title; Lines = lines;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        tf = new Font("Segoe UI Semibold", 11f); bf = new Font("Segoe UI", 9.5f);
        Margin = new Padding(0, 0, 0, 12); BackColor = Theme.Bg;
    }
    const TextFormatFlags WF = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;
    int TextW { get { return Width - 64; } }
    public void Fit(int w)
    {
        Width = w; int h = 50;
        foreach (string l in Lines) h += TextRenderer.MeasureText(l, bf, new Size(TextW, 0), WF).Height + 6;
        Height = h + 10;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Bg);
        RectangleF r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
        using (GraphicsPath p = NiceButton.Round(r, 16f))
        {
            using (Brush br = new SolidBrush(Color.FromArgb(24, 28, 37))) g.FillPath(br, p);
            using (Pen pn = new Pen(Color.FromArgb(70, Tint))) g.DrawPath(pn, p);
        }
        using (Brush b = new SolidBrush(Tint)) g.FillRectangle(b, 0, 14, 4, 22);
        using (Brush b = new SolidBrush(Color.FromArgb(45, Tint))) g.FillEllipse(b, 16, 10, 30, 30);
        if (Theme.GlyphFont != null) TextRenderer.DrawText(g, Glyph, Theme.GlyphFont, new Rectangle(16, 10, 30, 30), Tint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, Title, tf, new Rectangle(54, 13, Width - 64, 24), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        int y = 48;
        foreach (string l in Lines)
        {
            int hh = TextRenderer.MeasureText(l, bf, new Size(TextW, 0), WF).Height;
            using (Brush b = new SolidBrush(Tint)) g.FillEllipse(b, 40, y + 7, 5, 5);
            TextRenderer.DrawText(g, l, bf, new Rectangle(54, y, TextW, hh), Theme.Muted, WF);
            y += hh + 6;
        }
    }
}

public class SettingsForm : TabForm
{
    Settings s;
    Shortcut pending;
    Shortcut[] keys = new Shortcut[4];
    Button[] keyBtns = new Button[4];
    int cap = -1; bool changed = false;
    TextBox keyBox;
    Button changeBtn;
    CheckBox cbDirect, cbOnly, cbStartup;
    Label hint;
    public bool WantCalib = false;
    WakfuFocusApp app;
    NiceButton detB, modeB; Label modeInfo;
    PictureBox pbTour, pbPret;
    const string HintText = "Clavier (avec Ctrl / Maj / Alt si tu veux) ou boutons latéraux de la souris.";

    public SettingsForm(Settings current, Icon icon, WakfuFocusApp owner)
    {
        s = current; app = owner;
        pending = Shortcut.Parse(s.Next.Serialize());
        keys[1] = Shortcut.Parse(s.CalibKey.Serialize());
        keys[2] = Shortcut.Parse(s.PretKey.Serialize());
        keys[3] = Shortcut.Parse(s.DetectKey.Serialize());
        Text = "WakfuFocus - Réglages";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(440, 560); MinimizeBox = true; ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = true;

        ClientSize = new Size(460, 780);
        PictureBox logo = new PictureBox(); logo.SetBounds(20, 14, 40, 40); logo.SizeMode = PictureBoxSizeMode.Zoom; logo.Image = LogoFromIco();
        Label title = new Label(); title.Text = "WakfuFocus"; title.SetBounds(66, 8, 300, 30);
        Label sub = new Label(); sub.Text = "La bonne fen\u00eatre, au bon moment."; sub.SetBounds(69, 37, 360, 18); sub.ForeColor = Color.DimGray;

        Label s1 = new Label(); s1.Text = "FEN\u00caTRE SUIVANTE"; s1.SetBounds(28, 78, 400, 18);
        keyBox = new TextBox(); keyBox.ReadOnly = true; keyBox.SetBounds(28, 103, 250, 26); keyBox.Text = pending.ToString(); keyBox.TabStop = false;
        changeBtn = new NiceButton(); changeBtn.Text = "Changer\u2026"; changeBtn.SetBounds(288, 99, 144, 34);
        changeBtn.Click += delegate { StartCapture(0); };
        hint = new Label(); hint.SetBounds(28, 138, 404, 34); hint.ForeColor = Color.DimGray; hint.Text = HintText;

        Label s2 = new Label(); s2.Text = "D\u00c9TECTION AUTOMATIQUE DU TOUR"; s2.SetBounds(28, 196, 400, 18);
        detB = new NiceButton(); detB.Led = true; detB.SetBounds(28, 222, 198, 40); detB.Click += delegate { app.ToggleDetect(); };
        modeB = new NiceButton(); modeB.SetBounds(234, 222, 198, 40); modeB.Click += delegate { app.CycleMode(); };
        modeInfo = new Label(); modeInfo.SetBounds(28, 268, 404, 34); modeInfo.ForeColor = Color.DimGray;
        string[] names = { "", "Calibrer (pendant ton tour)", "\u00ab Pr\u00eat \u00bb (pendant le placement)", "D\u00e9tection ON / OFF" };
        List<Control> all = new List<Control>(new Control[] { logo, title, sub, s1, keyBox, changeBtn, hint, s2, detB, modeB, modeInfo });
        for (int i = 1; i <= 3; i++)
        {
            int y = 272 + i * 36;
            Label l = new Label(); l.Text = names[i]; l.SetBounds(28, y + 6, 212, 22);
            NiceButton b = new NiceButton(); b.Text = keys[i].ToString(); b.SetBounds(244, y, 188, 32);
            int t = i;
            b.Click += delegate { StartCapture(t); };
            keyBtns[i] = b; all.Add(l); all.Add(b);
        }
        NiceButton calib = new NiceButton(); calib.Text = "Calibrer l'image"; calib.SetBounds(28, 422, 198, 36); calib.Click += delegate { app.StartCalibration(); };
        NiceButton pretB = new NiceButton(); pretB.Text = "Enregistrer \u00ab Pr\u00eat \u00bb"; pretB.SetBounds(234, 422, 198, 36); pretB.Click += delegate { app.LearnPret(); };
        Label li = new Label(); li.Text = "Images enregistr\u00e9es :  \u00ab mon tour \u00bb \u00e0 gauche,  \u00ab Pr\u00eat \u00bb \u00e0 droite"; li.SetBounds(28, 464, 404, 18); li.ForeColor = Color.DimGray;
        pbTour = new PictureBox(); pbTour.SetBounds(28, 485, 198, 64); pbTour.SizeMode = PictureBoxSizeMode.Zoom; pbTour.BorderStyle = BorderStyle.FixedSingle;
        pbPret = new PictureBox(); pbPret.SetBounds(234, 485, 198, 64); pbPret.SizeMode = PictureBoxSizeMode.Zoom; pbPret.BorderStyle = BorderStyle.FixedSingle;

        Label s3 = new Label(); s3.Text = "OPTIONS"; s3.SetBounds(28, 576, 400, 18);
        cbDirect = new CheckBox(); cbDirect.Text = "Ctrl+F1 \u00e0 F6 : aller directement \u00e0 la fen\u00eatre 1 \u00e0 6"; cbDirect.Checked = s.DirectKeys; cbDirect.SetBounds(28, 598, 404, 24);
        cbOnly = new CheckBox(); cbOnly.Text = "Raccourcis actifs seulement quand Wakfu est au premier plan"; cbOnly.Checked = s.OnlyInWakfu; cbOnly.SetBounds(28, 622, 404, 24);
        cbStartup = new CheckBox(); cbStartup.Text = "Lancer WakfuFocus au d\u00e9marrage de Windows"; cbStartup.Checked = Settings.GetStartup(); cbStartup.SetBounds(28, 646, 404, 24);

        NiceButton advB = new NiceButton(); advB.Text = "Persos, fen\u00eatres, compteur"; advB.SetBounds(28, 676, 200, 34); advB.Click += delegate { app.OpenAdvanced(); };
        NiceButton extB2 = new NiceButton(); extB2.Text = "Combats, \u00e9quipes, alertes"; extB2.SetBounds(232, 676, 200, 34); extB2.Click += delegate { app.OpenExtras(); };
        NiceButton helpB = new NiceButton(); helpB.Kind = 2; helpB.Text = "?  Aide"; helpB.SetBounds(16, 732, 92, 38); helpB.Click += delegate { ShowHelp(); };
       
        NiceButton ok = new NiceButton(); ok.Kind = 1; ok.Text = "Enregistrer"; ok.SetBounds(220, 732, 122, 38); ok.Click += delegate { Apply(); app.AfterApply(); };
        NiceButton cancel = new NiceButton(); cancel.Text = "R\u00e9duire"; cancel.SetBounds(348, 732, 96, 38); cancel.Click += delegate { WindowState = FormWindowState.Minimized; };
        all.AddRange(new Control[] { calib, pretB, li, pbTour, pbPret, s3, cbDirect, cbOnly, cbStartup, advB, extB2, helpB, ok, cancel });
        Controls.AddRange(all.ToArray());

        foreach (Control c in Controls) c.MouseDown += OnAnyMouseDown;
        MouseDown += OnAnyMouseDown;
        Theme.Apply(this, new Rectangle[] { new Rectangle(16, 68, 428, 112), new Rectangle(16, 186, 428, 374), new Rectangle(16, 566, 428, 156) });
        Font small = new Font("Segoe UI", 8.25f), secF = new Font("Segoe UI", 8.25f, FontStyle.Bold);
        foreach (Label sl in new Label[] { s1, s2, s3 }) { sl.ForeColor = Theme.Gold; sl.Font = secF; }
        Theme.Header(this, s1, ""); Theme.Header(this, s2, ""); Theme.Header(this, s3, "");
        List<Control> cl = new List<Control>(); foreach (Control c in Controls) cl.Add(c);
        string[] lg = { "", "", "", "" };
        foreach (Control c in cl) for (int i = 1; i <= 3; i++) if (c is Label && c.Text == names[i]) Theme.Ico(this, c, lg[i], Theme.Accent);
        Theme.Ico(this, cbDirect, "", Theme.Accent); Theme.Ico(this, cbOnly, "", Theme.Accent); Theme.Ico(this, cbStartup, "", Theme.Accent);
        for (int i = 1; i <= 3; i++) keyBtns[i].Text = keyBtns[i].Text;
        ((NiceButton)changeBtn).Glyph = "\uE765"; modeB.Glyph = "\uE8AB"; calib.Glyph = "\uE7A8"; pretB.Glyph = "\uE73E"; advB.Glyph = "\uE713"; extB2.Glyph = "\uE9D9"; helpB.Glyph = "\uE897"; helpB.Text = "Aide"; ok.Glyph = "\uE74E"; cancel.Glyph = "\uE921";
        title.Font = new Font("Segoe UI Semibold", 15f); sub.Font = small; hint.Font = small; modeInfo.Font = small; li.Font = small;
        TopMost = false;
        EventHandler chg = delegate { if (ready) { Apply(); if (app != null) app.AfterApply(); } };
        cbDirect.CheckedChanged += chg; cbOnly.CheckedChanged += chg; cbStartup.CheckedChanged += chg;
        Snapshot(new Rectangle[] { new Rectangle(16, 68, 428, 112), new Rectangle(16, 186, 428, 374), new Rectangle(16, 566, 428, 156) });
        RefreshState();
        ready = true;
    }
    bool ready; int shownMode = -2;
    // En mode "titre", tout ce qui sert a calibrer l'image est inutile : on le cache.
    void Relayout()
    {
        int m = s.DetectMode == 0 ? 0 : 1; if (m == shownMode) return; shownMode = m;
        if (m == 0) Collapse(0, 56, 300, 376, 420, 562, 672, 716, 726, 780); else Collapse(0, 56, 672, 716, 726, 780);
    }
    public override void Sync() { RefreshState(); }
    public override void CancelCapture() { if (cap >= 0) EndCapture(); }

    // Les images de l'icone sont en PNG : on lit directement la plus grande.
    public static Image LogoFromIco()
    {
        try
        {
            byte[] b;
            using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            using (MemoryStream ms = new MemoryStream()) { st.CopyTo(ms); b = ms.ToArray(); }
            int n = BitConverter.ToUInt16(b, 4), best = -1, bw = 0;
            for (int i = 0; i < n; i++) { int w = b[6 + 16 * i]; if (w == 0) w = 256; if (w > bw) { bw = w; best = i; } }
            int size = BitConverter.ToInt32(b, 6 + 16 * best + 8), off = BitConverter.ToInt32(b, 6 + 16 * best + 12);
            using (MemoryStream ps = new MemoryStream(b, off, size)) using (Image im = Image.FromStream(ps)) return new Bitmap(im);
        }
        catch { return null; }
    }

    const string HelpText =
        "À QUOI ÇA SERT\nWakfuFocus met au premier plan la fenêtre Wakfu du perso qui doit jouer. Il ne joue jamais à ta place : il change seulement de fenêtre.\n\n" +
        "DÉTECTION DU TOUR : 3 MODES (bouton « Mode »)\n•  Titre de fenêtre : aucun réglage. Quand un perso commence son tour, sa fenêtre prend son nom : le logiciel bascule dessus.\n•  Image : compare l'image du bouton « Fin du tour ». À calibrer une fois.\n•  Titre + image : les deux ensemble (utile si une fenêtre n'a qu'un seul perso en combat).\n\n" +
        "PLUS D'OPTIONS (bouton en bas des options)\n•  Touche par perso : une touche ou un bouton de souris qui ouvre directement la fenêtre d'un perso choisi.\n•  Rangement des fenêtres : empilées en plein écran, côte à côte, ou une par écran. Bouton « Ranger maintenant » ou rangement automatique.\nTout est désactivé par défaut.\n\n" +
        "MODE MANUEL\n•  Touche « fenêtre suivante » : passe à la fenêtre Wakfu suivante. Clique sur Changer… pour choisir une touche du clavier ou un bouton latéral de la souris.\n•  Ctrl+F1 à F6 : va directement à la fenêtre 1 à 6.\n\n" +
        "MODE AUTOMATIQUE (détection du tour)\n1.  Calibrer : pendant TON tour, clique sur Calibrer, puis entoure à la souris le bouton jaune « Fin du tour » sur l'image. Une zone petite est plus fiable.\n2.  Enregistrer « Prêt » : à faire pendant le placement, quand le bouton « Prêt » est affiché. Ça empêche le logiciel de sauter d'une fenêtre à l'autre avant le combat.\n3.  Détection ON / OFF : active ou coupe le mode automatique. Sur OFF, tu restes en manuel.\nLe calibrage est gardé même après avoir quitté le logiciel.\n\n" +
        "LES TROIS TOUCHES\nChaque action a son raccourci clavier. Pour le changer : clique sur la touche (ex. Ctrl + Alt + C), puis appuie sur la nouvelle. Échap annule. Clique ensuite sur Enregistrer.\n\n" +
        "LES CASES\n•  Raccourcis actifs seulement quand Wakfu est au premier plan : décoche-la pour que les touches marchent partout.\n•  Lancer au démarrage de Windows : le logiciel se lance tout seul.\n\n" +
        "LA FENÊTRE\n•  Réduire : range la fenêtre dans la barre des tâches.\n•  La croix : cache la fenêtre. Le logiciel continue de tourner près de l'horloge : double-clic sur son icône pour rouvrir, clic droit puis Quitter pour l'arrêter.";

    static void LoadPic(PictureBox pb, string name)
    {
        try
        {
            string p = Path.Combine(Settings.Dir, name);
            if (!File.Exists(p)) p = Path.Combine(Settings.ExeDir, "WakfuFocus-" + name);
            Image old = pb.Image; pb.Image = null; if (old != null) old.Dispose();
            if (File.Exists(p)) { using (FileStream fs = File.OpenRead(p)) using (Image im = Image.FromStream(fs)) pb.Image = new Bitmap(im); }
        }
        catch { }
    }

    void ShowHelp() { using (Form h = BuildHelp(Icon, Font)) h.ShowDialog(FindForm()); }
    public static Form BuildHelp(Icon ic, Font fnt)
    {
        {
            Form h = new Form();
            h.Text = "WakfuFocus - Aide"; h.Icon = ic; h.FormBorderStyle = FormBorderStyle.FixedDialog; h.MaximizeBox = false; h.MinimizeBox = false;
            h.StartPosition = FormStartPosition.CenterParent; h.ClientSize = new Size(620, 780); h.Font = fnt;
            PictureBox lg = new PictureBox(); lg.SetBounds(22, 16, 44, 44); lg.SizeMode = PictureBoxSizeMode.Zoom; lg.Image = LogoFromIco();
            Label tt = new Label(); tt.Text = "Guide de WakfuFocus"; tt.SetBounds(76, 14, 500, 30); tt.Font = new Font("Segoe UI Semibold", 16f);
            Label st = new Label(); st.Text = "Tout ce qu'il faut savoir en 2 minutes."; st.SetBounds(78, 44, 500, 20); st.ForeColor = Color.DimGray;
            NiceButton ok = new NiceButton(); ok.Kind = 1; ok.Glyph = ""; ok.Text = "Compris"; ok.SetBounds(484, 730, 120, 38); ok.DialogResult = DialogResult.OK;
            h.Controls.AddRange(new Control[] { lg, tt, st, ok }); h.AcceptButton = ok; h.CancelButton = ok;
            Theme.Apply(h);
            st.ForeColor = Theme.Muted;
            FlowLayoutPanel fl = new FlowLayoutPanel(); fl.SetBounds(16, 76, 594, 644); fl.FlowDirection = FlowDirection.TopDown; fl.WrapContents = false; fl.AutoScroll = true; fl.BackColor = Theme.Bg;
            Color cy = Theme.Accent, pk = Theme.Gold, gr = Color.FromArgb(120, 230, 150), or = Color.FromArgb(255, 190, 90), vi = Color.FromArgb(190, 165, 255);
            HelpCard[] cards = {
                new HelpCard("\uE8A5", pk, "Où trouver quoi",
                    "Tout est dans la fenêtre Réglages, en 4 onglets. Chaque changement s'applique tout de suite : il n'y a rien à enregistrer.",
                    "Bascule : la touche « fenêtre suivante », la détection du tour et les options générales.",
                    "Persos et fenêtres : une touche par perso et le rangement des fenêtres.",
                    "Compteur : ce qu'il affiche (dégâts, XP, kamas, butin…), son comportement et le résumé de fin de combat.",
                    "Alertes et équipes : les alertes, les équipes enregistrées, les mises à jour et le partage.",
                    "Clic droit sur l'icône près de l'horloge ou sur le compteur : les raccourcis rapides."),
                new HelpCard("", cy, "À quoi ça sert",
                    "WakfuFocus met au premier plan la fenêtre Wakfu du perso qui doit jouer.",
                    "Il ne joue jamais à ta place : il n'envoie aucun clic ni aucune touche au jeu, il change seulement la fenêtre active, comme Alt+Tab."),
                new HelpCard("", pk, "La bascule automatique",
                    "Détection ON / OFF : active ou coupe la bascule. Elle a aussi sa propre touche.",
                    "Mode « titre de fenêtre » (conseillé) : aucun réglage. Quand un perso commence son tour, sa fenêtre prend son nom et WakfuFocus bascule dessus.",
                    "Mode « image » : compare le bouton « Fin du tour ». À calibrer une fois.",
                    "Mode « titre + image » : les deux ensemble, l'image sert de secours."),
                new HelpCard("", cy, "Changer de fenêtre à la main",
                    "Ta touche « fenêtre suivante » passe d'une fenêtre Wakfu à l'autre. Clique sur Changer… pour choisir une touche ou un bouton latéral de souris.",
                    "Ctrl+F1 à F6 : va directement à la fenêtre 1 à 6."),
                new HelpCard("", pk, "Calibrer l'image (mode image seulement)",
                    "Pendant TON tour : clique sur « Calibrer l'image » et entoure le bouton jaune « Fin du tour ». Une petite zone est plus fiable.",
                    "Pendant le placement, quand le bouton « Prêt » est affiché : clique sur « Enregistrer « Prêt » ». Le logiciel ne sautera plus d'une fenêtre à l'autre avant le combat.",
                    "Le calibrage est gardé après fermeture."),
                new HelpCard("", or, "Le compteur de dégâts",
                    "Une petite fenêtre par-dessus le jeu. Elle lit le journal de combat du jeu (client en français) et compte juste même avec deux clients ouverts.",
                    "Glisser = déplacer  ·  clic sur un perso = détail par sort  ·  clic droit = réglages.",
                    "Couleurs : orange = dégâts, violet = part des invocations, vert = soins, jaune = armure, rouge = dégâts reçus, doré = XP par heure.",
                    "Il compte aussi les kamas gagnés (et par heure) et le butin ramassé.",
                    "Le jeu n'écrit pas qui frappe : l'auteur est déduit (dernier sort lancé, poisons, invocations). C'est très fiable pour les sorts directs, approximatif pour certains effets."),
                new HelpCard("", vi, "Persos et fenêtres",
                    "Touche par perso : une touche qui ouvre directement la fenêtre d'un perso choisi (jusqu'à 6).",
                    "Rangement des fenêtres : empilées en plein écran, côte à côte, ou une par écran.",
                    "Tout est désactivé par défaut."),
                new HelpCard("\uE9D9", gr, "Combats, alertes et équipes",
                    "Résumé de fin de combat : dégâts de l'équipe, XP, kamas et butin du combat. Tu choisis combien de temps il reste affiché.",
                    "Équipes : enregistre tes noms de persos, leurs touches et le rangement sous un nom, puis recharge-les en un clic.",
                    "Alertes : un son quand un message privé ou une proposition d'échange arrive.",
                    "Historique : les 50 derniers combats et tes records.",
                    "Partager le logiciel : crée WakfuFocus-partage.zip sur ton Bureau, à envoyer à un ami."),
                new HelpCard("", gr, "Les cases à cocher",
                    "Raccourcis actifs seulement quand Wakfu est au premier plan : décoche-la pour que tes touches marchent partout.",
                    "Lancer au démarrage de Windows : le logiciel démarre tout seul."),
                new HelpCard("", cy, "La fenêtre",
                    "Fermer ou la croix : la cache. WakfuFocus continue près de l'horloge : double-clic sur son icône pour rouvrir, clic droit puis Quitter pour l'arrêter.")
            };
            foreach (HelpCard c in cards) { c.Fit(fl.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4); fl.Controls.Add(c); }
            h.Controls.Add(fl);
            h.Shown += delegate { fl.Focus(); };
            return h;
        }
    }

    public void RefreshState()
    {
        int m = Math.Max(0, Math.Min(2, s.DetectMode));
        bool need = m == 1 && s.Calibs.Count == 0;
        bool on = s.ScreenDetect && !need;
        detB.Text = need ? "Détection : à calibrer" : (on ? "Détection : ON" : "Détection : OFF");
        detB.On = on; detB.Invalidate();
        string[] mn = { "Mode : titre de fenêtre", "Mode : image", "Mode : titre + image" };
        string[] md = { "Sans réglage : bascule quand le titre d'une fenêtre Wakfu passe au nom d'un autre perso.", "Compare l'image du bouton « Fin du tour ». À calibrer une fois, pendant ton tour.", "Les deux ensemble : le titre d'abord, l'image calibrée en secours." };
        modeB.Text = mn[m]; modeInfo.Text = md[m];
LoadPic(pbTour, "tour.png"); LoadPic(pbPret, "pret.png");
        Relayout();
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (cap >= 0) EndCapture(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible && cap >= 0) EndCapture(); }

    void StartCapture(int target)
    {
        EndCapture();
        cap = target; app.SetCapture(true, b => OnAnyMouseDown(this, new MouseEventArgs(b == 1 ? MouseButtons.XButton1 : MouseButtons.XButton2, 1, 0, 0, 0)));
        if (target == 0) { keyBox.Text = "Appuie sur une touche ou un bouton de souris…"; changeBtn.Enabled = false; }
        else keyBtns[target].Text = "Appuie…";
        hint.Text = "Échap pour annuler.";
        ActiveControl = null;
        Focus();
    }

    void EndCapture()
    {
        cap = -1; app.SetCapture(false);
        keyBox.Text = pending.ToString();
        for (int i = 1; i <= 3; i++) keyBtns[i].Text = keys[i].ToString();
        hint.Text = HintText;
        changeBtn.Enabled = true;
        if (changed) { changed = false; Apply(); app.AfterApply(); string[] k = { pending.Serialize(), keys[1].Serialize(), keys[2].Serialize(), keys[3].Serialize() }; for (int i = 0; i < 4; i++) for (int j = i + 1; j < 4; j++) if (k[i] == k[j]) hint.Text = "Attention : la même touche sert à deux actions, une seule marchera. Choisis-en une autre."; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (cap >= 0)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.ShiftKey || code == Keys.ControlKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin)
                return true;
            if (code != Keys.Escape)
            {
                Shortcut sc = new Shortcut(); sc.KeyData = keyData;
                if (cap == 0) pending = sc; else keys[cap] = sc; changed = true;
            }
            EndCapture();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void OnAnyMouseDown(object sender, MouseEventArgs e)
    {
        if (cap < 0) return;
        if (e.Button == MouseButtons.XButton1 || e.Button == MouseButtons.XButton2)
        {
            Shortcut sc = new Shortcut(); sc.IsMouse = true; sc.MouseButton = e.Button == MouseButtons.XButton1 ? 1 : 2; changed = true; if (cap > 0) { keys[cap] = sc; EndCapture(); return; }
            pending = sc;
            EndCapture();
        }
    }

    void Apply()
    {
        s.Next = pending;
        s.CalibKey = keys[1]; s.PretKey = keys[2]; s.DetectKey = keys[3];
        s.DirectKeys = cbDirect.Checked;
        s.OnlyInWakfu = cbOnly.Checked;
        s.Save();
        Settings.SetStartup(cbStartup.Checked);
    }
}

// Fenetre de calibrage : on entoure a la souris la zone qui n'existe que pendant son tour.
public class CalibForm : Form
{
    Bitmap shot;
    Bitmap view;
    float scale;
    const int Top0 = 58;
    Point a, b;
    bool dragging, has;
    Button ok;
    public Rectangle Zone;

    public CalibForm(Bitmap capture, string title, Icon icon)
    {
        shot = capture;
        Text = "WakfuFocus - Calibrage de la détection du tour (" + title + ")";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        DoubleBuffered = true;
        Font = new Font("Segoe UI", 9.5f);
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        scale = Math.Min(1f, Math.Min((wa.Width - 80) / (float)shot.Width, (wa.Height - 190) / (float)shot.Height));
        int w = (int)(shot.Width * scale), h = (int)(shot.Height * scale);
        ClientSize = new Size(Math.Max(w, 640), h + Top0 + 50); view = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppPArgb); using (Graphics vg = Graphics.FromImage(view)) { vg.InterpolationMode = InterpolationMode.HighQualityBilinear; vg.DrawImage(shot, 0, 0, view.Width, view.Height); }

        Label l = new Label();
        l.SetBounds(10, 6, ClientSize.Width - 20, 48);
        l.Text = "Cette image doit avoir été prise PENDANT TON TOUR. Entoure à la souris un élément visible seulement pendant ton tour"
               + " (ex. le bouton de fin de tour allumé). Zone petite et précise = détection fiable.";
        ok = new Button(); ok.Text = "Valider"; ok.Enabled = false; ok.SetBounds(ClientSize.Width - 230, h + Top0 + 10, 104, 32); ok.DialogResult = DialogResult.OK;
        Button cancel = new Button(); cancel.Text = "Annuler"; cancel.SetBounds(ClientSize.Width - 116, h + Top0 + 10, 104, 32); cancel.DialogResult = DialogResult.Cancel;
        Controls.AddRange(new Control[] { l, ok, cancel });
        AcceptButton = ok; CancelButton = cancel;
        Cursor = Cursors.Cross;
        Theme.Apply(this);
        BackgroundImage = null;
    }

    Rectangle Sel()
    {
        return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }

    Point Clamp(Point p)
    {
        int w = (int)(shot.Width * scale), h = (int)(shot.Height * scale);
        return new Point(Math.Max(0, Math.Min(w - 1, p.X)), Math.Max(Top0, Math.Min(Top0 + h - 1, p.Y)));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || e.Y < Top0 || e.Y >= Top0 + (int)(shot.Height * scale)) return;
        a = b = Clamp(e.Location); dragging = true; has = true; Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging) { Rectangle o = Sel(); b = Clamp(e.Location); Rectangle n = Rectangle.Union(o, Sel()); n.Inflate(4, 4); Invalidate(n); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false; b = Clamp(e.Location);
        Rectangle s = Sel();
        Zone = new Rectangle((int)(s.X / scale), (int)((s.Y - Top0) / scale), (int)(s.Width / scale), (int)(s.Height / scale));
        Zone.Intersect(new Rectangle(0, 0, shot.Width, shot.Height));
        ok.Enabled = Zone.Width >= 6 && Zone.Height >= 6;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        e.Graphics.CompositingMode = CompositingMode.SourceCopy; e.Graphics.DrawImageUnscaled(view, 0, Top0); e.Graphics.CompositingMode = CompositingMode.SourceOver;
        if (has)
        {
            Rectangle s = Sel();
            
            using (Pen p = new Pen(Color.Orange, 2)) e.Graphics.DrawRectangle(p, s);
        }
    }
}

public class WakfuFocusApp : Form
{
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    // hook souris bas niveau (boutons lateraux)
    delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }

    const int WM_HOTKEY = 0x0312, HSHELL_FLASH = 0x8006, WH_MOUSE_LL = 14;
    const int WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    const int ID_TOGGLE = 100, ID_NEXT = 101, ID_CALIB = 102, ID_PRET = 103, ID_DETECT = 104, ID_IDX_BASE = 110;

    Settings settings;
    uint shellMsg;
    bool hotkeysOn = false, paused = false;
    NotifyIcon tray;
    ToolStripMenuItem toggleItem;
    ToolStripMenuItem detectItem;
    HubForm hub;
    IntPtr lastWakfu = IntPtr.Zero;
    Thread detectThread;
    volatile bool running = true;
    DateTime lastSwitch = DateTime.MinValue;
    System.Windows.Forms.Timer timer;
    Icon appIcon;
    IntPtr mouseHook = IntPtr.Zero;
    LowLevelProc mouseProc; // garde une reference (sinon le GC le supprime)

    public WakfuFocusApp()
    {
        settings = Settings.Load(); if (settings.Calibs.Count == 0) settings.LoadPreset(); if (settings.DetectMode < 0) settings.DetectMode = settings.Calibs.Count > 0 ? 2 : 0;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        Opacity = 0;

        try { using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) appIcon = new Icon(st, 32, 32); } catch { } if (appIcon == null) { try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } }
        if (appIcon == null) appIcon = SystemIcons.Application;

        tray = new NotifyIcon();
        tray.Icon = appIcon;
        tray.Visible = true;
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Ouvrir les r\u00e9glages\u2026", null, delegate { OpenSettings(); }));
        toggleItem = new ToolStripMenuItem("", null, delegate { ToggleAuto(); });
        menu.Items.Add(toggleItem); toggleItem.Visible = false;
        detectItem = new ToolStripMenuItem("", null, delegate { ToggleDetect(); });
        menu.Items.Add(detectItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Afficher / masquer le compteur", null, delegate { SetMeter(!settings.MeterOn); }));
        menu.Items.Add(new ToolStripMenuItem("Historique des combats\u2026", null, delegate { OpenHistory(); }));
        menu.Items.Add(new ToolStripMenuItem("Ranger les fen\u00eatres Wakfu", null, delegate { ArrangeWindows(); }));
        ToolStripMenuItem clickIt = new ToolStripMenuItem("R\u00e9activer les clics sur le compteur", null, delegate { settings.MClick = false; settings.Save(); RefreshMeterStyle(); });
        menu.Items.Add(clickIt);
        updItem = new ToolStripMenuItem("Mise \u00e0 jour disponible", null, delegate { try { Process.Start(RepoUrl + "/releases/latest"); } catch { } }); updItem.Visible = false; menu.Items.Add(updItem);
        teamsItem = new ToolStripMenuItem("\u00c9quipes");
        menu.Opening += delegate { clickIt.Visible = settings.MClick; };
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quitter", null, delegate { Quit(); }));
        Theme.Menu(menu); tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { OpenSettings(); };
        tray.BalloonTipClicked += delegate { if (balloonUrl != null) { try { Process.Start(balloonUrl); } catch { } balloonUrl = null; } };
        Thread ut = new Thread(delegate () { GameData.LoadLocal(); Thread.Sleep(8000); CheckUpdate(false); GameData.Update(false); }); ut.IsBackground = true; ut.Start();
        UpdateTray();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        shellMsg = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(Handle);
        RegisterHotKey(Handle, ID_TOGGLE, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.F);
        
        detectThread = new Thread(DetectLoop);
        detectThread.IsBackground = true;
        detectThread.Start();

        Thread ht = new Thread(HookThread); ht.IsBackground = true; ht.Start();


        timer = new System.Windows.Forms.Timer();
        timer.Interval = 200;
        timer.Tick += delegate { UpdateHotkeys(); };
        timer.Start();
        // Lance par Windows au demarrage : reste discret pres de l'horloge jusqu'a ce que Wakfu s'ouvre.
        bool startup = Array.IndexOf(Environment.GetCommandLineArgs(), "--startup") >= 0;
        if (Settings.GetStartup()) Settings.SetStartup(true);
        if (!startup) BeginInvoke(new MethodInvoker(OpenSettings));
        BeginInvoke(new MethodInvoker(ApplyMeter));

        if (!settings.SeenIntro) { settings.SeenIntro = true; settings.Save(); Notify(4000, "WakfuFocus",
            "Actif. " + settings.Next + " = fenêtre suivante. Double-clic sur l'icône pour les réglages.",
            ToolTipIcon.Info); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == ID_TOGGLE) ToggleAuto();
            else if (id == ID_CALIB) StartCalibration(); else if (id == ID_PRET) LearnPret(); else if (id == ID_DETECT) ToggleDetect();
            else if (id == ID_NEXT) FocusNext();
            else if (id > ID_IDX_BASE && id <= ID_IDX_BASE + 6) FocusIndex(id - ID_IDX_BASE);
            else if (id >= ID_CHAR_BASE && id < ID_CHAR_BASE + 6) FocusChar(id - ID_CHAR_BASE);
        }
        else if (shellMsg != 0 && m.Msg == (int)shellMsg)
        {
            // (L'ancien "auto-focus sur clignotement" a ete retire : Wakfu ne clignote pas en debut de tour.)
        }
        base.WndProc(ref m);
    }

    bool ShortcutsShouldBeActive()
    {
        if (paused) return false;
        return !settings.OnlyInWakfu || IsWakfu(GetForegroundWindow());
    }

    // ---- Touches par perso et rangement des fenetres (options, desactivees par defaut)
    const int ID_CHAR_BASE = 120;
    Dictionary<string, IntPtr> charWin = new Dictionary<string, IntPtr>();
    List<IntPtr> knownWins = new List<IntPtr>();
    DateTime arrangeAt = DateTime.MaxValue;
    [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);

    static string CharOf(IntPtr h)
    {
        string t = GetTitle(h); int i = t.LastIndexOf(" - WAKFU", StringComparison.Ordinal);
        return i > 0 ? t.Substring(0, i).Trim() : t.Trim();
    }

    // Retient quelle fenetre a deja affiche quel perso (un perso reste toujours dans la meme fenetre).
    void TrackWindows()
    {
        List<IntPtr> wins = GetWakfuWindows();
        foreach (IntPtr h in wins)
        {
            string n = CharOf(h); if (n.Length > 0) lock (charWin) charWin[n] = h;
            if (!knownWins.Contains(h)) { knownWins.Add(h); if (settings.ArrangeAuto) arrangeAt = DateTime.UtcNow.AddSeconds(4); }
        }
        knownWins.RemoveAll(delegate (IntPtr x) { return !wins.Contains(x); });
        // Le compteur n'apparait que quand Wakfu est ouvert.
        if (settings.MeterOn && meterForm != null && !meterForm.IsDisposed) { bool any = wins.Count > 0 && !meterForm.WantHidden; if (any && !meterForm.Visible) meterForm.Show(); else if (!any && meterForm.Visible) meterForm.Hide(); }
        if (DateTime.UtcNow >= arrangeAt) { arrangeAt = DateTime.MaxValue; ArrangeWindows(); }
    }

    public List<string> KnownChars()
    {
        List<string> r = new List<string>();
        foreach (IntPtr h in GetWakfuWindows()) { string n = CharOf(h); if (n.Length > 0 && !r.Contains(n)) r.Add(n); }
        foreach (KeyValuePair<string, IntPtr> kv in charWin) if (!r.Contains(kv.Key) && IsWakfu(kv.Value)) r.Add(kv.Key);
        return r;
    }

    void FocusChar(int i)
    {
        string nm = settings.CharName[i];
        if (string.IsNullOrEmpty(nm)) return;
        IntPtr target = IntPtr.Zero;
        foreach (IntPtr h in GetWakfuWindows()) if (string.Equals(CharOf(h), nm, StringComparison.CurrentCultureIgnoreCase)) target = h;
        if (target == IntPtr.Zero)
            foreach (KeyValuePair<string, IntPtr> kv in charWin)
                if (string.Equals(kv.Key, nm, StringComparison.CurrentCultureIgnoreCase) && IsWakfu(kv.Value)) target = kv.Value;
        if (target != IntPtr.Zero) ActivateWindow(target);
        else Notify(2000, "WakfuFocus", "Fenêtre de « " + nm + " » pas encore trouvée.", ToolTipIcon.Info);
    }

    public void ArrangeWindows()
    {
        List<IntPtr> wins = GetWakfuWindows();
        if (wins.Count == 0) return;
        wins.Sort(delegate (IntPtr a, IntPtr b) { return a.ToInt64().CompareTo(b.ToInt64()); });
        Screen[] scr = Screen.AllScreens;
        Screen main = Screen.FromHandle(wins[0]);
        for (int i = 0; i < wins.Count; i++)
        {
            IntPtr h = wins[i]; Rectangle r; bool max = false;
            if (settings.ArrangeMode == 2) { r = scr[i % scr.Length].WorkingArea; max = true; }
            else if (settings.ArrangeMode == 1)
            {
                Rectangle wa = main.WorkingArea; int n = wins.Count;
                int cols = n <= 2 ? n : 2, rows = (n + cols - 1) / cols, cw = wa.Width / cols, ch = wa.Height / rows;
                r = new Rectangle(wa.X + (i % cols) * cw, wa.Y + (i / cols) * ch, cw, ch);
            }
            else { r = main.WorkingArea; max = true; }
            try { ShowWindow(h, 9); MoveWindow(h, r.X, r.Y, r.Width, r.Height, true); if (max) ShowWindow(h, 3); } catch { }
        }
    }

    // ---- Compteur de degats (option, desactive par defaut)
    Meter meter = new Meter(); MeterForm meterForm; Thread meterThread;
    public bool IsOwnChar(string n) { try { lock (charWin) return charWin.ContainsKey(n); } catch { return false; } }
    public void SetMeter(bool on) { settings.MeterOn = on; settings.Save(); ApplyMeter(); }
    bool meterLoaded;
    public void ResetMeter() { meter.ResetSession(); }
    public void ApplyMeter()
    {
        meter.Persist = settings.MKeep; meter.IsAlly = IsOwnChar;
        if (!meterLoaded) { meterLoaded = true; if (settings.MKeep) meter.Load(); meter.LoadHistory(); }
        if (settings.MeterOn)
        {
            if (!meter.Run) { meter.Run = true; meterThread = new Thread(meter.TailLoop); meterThread.IsBackground = true; meterThread.Start(); }
            if (meterForm == null || meterForm.IsDisposed) meterForm = new MeterForm(meter, settings, this);
            meterForm.Show();
        }
        else
        {
            meter.Run = false;
            if (meterForm != null && !meterForm.IsDisposed) meterForm.Hide();
        }
    }

    // ---- Version, mises a jour, historique, equipes, alertes
    public const string AppVersion = "1.3";
    const string RepoUrl = "https://github.com/Dix-pneu/WakfuFocus";
    ToolStripMenuItem updItem, teamsItem; string balloonUrl; HistoryForm histForm;

    public void OpenHub(int tab)
    {
        if (hub == null || hub.IsDisposed) hub = new HubForm(settings, appIcon, this);
        hub.ShowTab(tab); hub.Show();
        if (hub.WindowState == FormWindowState.Minimized) hub.WindowState = FormWindowState.Normal;
        hub.Activate();
    }
    public void OpenMeterSettings() { OpenHub(2); }
    public void OpenExtras()
    {
        OpenHub(3);
    }
    public void OpenSettingsPublic() { OpenSettings(); }
    public void RefreshMeterStyle() { if (meterForm != null && !meterForm.IsDisposed) meterForm.ApplyStyle(); }

    public void OpenHistory()
    {
        if (histForm == null || histForm.IsDisposed) histForm = new HistoryForm(meter, appIcon);
        histForm.Show(); histForm.Activate();
    }

    static int[] Ver(string v) { List<int> r = new List<int>(); foreach (string x in v.Split('.')) { int n; int.TryParse(x, out n); r.Add(n); } while (r.Count < 3) r.Add(0); return r.ToArray(); }
    static bool Newer(string a, string b) { int[] x = Ver(a), y = Ver(b); for (int i = 0; i < 3; i++) if (x[i] != y[i]) return x[i] > y[i]; return false; }

    // Demande a GitHub la derniere version publiee (une fois par jour au maximum, sauf demande manuelle).
    public void CheckUpdate(bool manual)
    {
        if (!manual && (!settings.MUpdate || settings.UpdLast == DateTime.Now.ToString("yyyy-MM-dd"))) return;
        Thread th = new Thread(delegate ()
        {
            string tag = null;
            try
            {
                System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;
                using (System.Net.WebClient wc = new System.Net.WebClient())
                {
                    wc.Headers.Add("User-Agent", "WakfuFocus/" + AppVersion); wc.Encoding = Encoding.UTF8;
                    string js = wc.DownloadString("https://api.github.com/repos/Dix-pneu/WakfuFocus/releases/latest");
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(js, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"");
                    if (m.Success) tag = m.Groups[1].Value;
                }
            }
            catch { }
            BeginInvoke(new MethodInvoker(delegate
            {
                settings.UpdLast = DateTime.Now.ToString("yyyy-MM-dd"); settings.Save();
                if (tag != null && Newer(tag, AppVersion))
                {
                    updItem.Text = "Mettre \u00e0 jour : version " + tag + " disponible"; updItem.Visible = true; balloonUrl = RepoUrl + "/releases/latest";
                    Notify(8000, "WakfuFocus " + tag + " disponible", "Clique ici pour t\u00e9l\u00e9charger la nouvelle version.", ToolTipIcon.Info);
                }
                else if (manual) Notify(3000, "WakfuFocus", tag == null ? "Impossible de joindre GitHub pour le moment." : "Tu as d\u00e9j\u00e0 la derni\u00e8re version (" + AppVersion + ").", ToolTipIcon.Info);
            }));
        });
        th.IsBackground = true; th.Start();
    }

    // Equipes : noms, touches et rangement enregistres sous un nom. Format : b64(nom)|mode|b64(perso)~touche;...
    void BuildTeams()
    {
        teamsItem.DropDownItems.Clear();
        foreach (string t in settings.Teams)
        {
            string raw = t; string nm; try { nm = Encoding.UTF8.GetString(Convert.FromBase64String(t.Split('|')[0])); } catch { continue; }
            teamsItem.DropDownItems.Add(new ToolStripMenuItem("Charger : " + nm, null, delegate { LoadTeam(raw); }));
        }
        if (settings.Teams.Count > 0) teamsItem.DropDownItems.Add(new ToolStripSeparator());
        teamsItem.DropDownItems.Add(new ToolStripMenuItem("Enregistrer l'\u00e9quipe actuelle\u2026", null, delegate { SaveTeam(); }));
        if (settings.Teams.Count > 0)
        {
            ToolStripMenuItem del = new ToolStripMenuItem("Supprimer"); teamsItem.DropDownItems.Add(del);
            foreach (string t in settings.Teams) { string raw = t; string nm; try { nm = Encoding.UTF8.GetString(Convert.FromBase64String(t.Split('|')[0])); } catch { continue; } del.DropDownItems.Add(new ToolStripMenuItem(nm, null, delegate { settings.Teams.Remove(raw); settings.Save(); })); }
        }
    }

    public void SaveTeam()
    {
        string nm = Prompt("Nom de l'\u00e9quipe (ex. : Donjons, Farm, Team 2) :", "\u00c9quipe " + (settings.Teams.Count + 1));
        if (string.IsNullOrEmpty(nm)) return;
        StringBuilder b = new StringBuilder(Convert.ToBase64String(Encoding.UTF8.GetBytes(nm)) + "|" + settings.ArrangeMode + "|");
        for (int i = 0; i < 6; i++) b.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(settings.CharName[i] ?? ""))).Append('~').Append(settings.CharKey[i] == null ? "" : settings.CharKey[i].Serialize()).Append(';');
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(nm));
        settings.Teams.RemoveAll(delegate (string t) { return t.StartsWith(b64 + "|"); });
        settings.Teams.Add(b.ToString()); settings.Save();
        Notify(2000, "WakfuFocus", "\u00c9quipe \u00ab " + nm + " \u00bb enregistr\u00e9e.", ToolTipIcon.Info);
    }

    public void LoadTeam(string t)
    {
        try
        {
            string[] p = t.Split('|'); string nm = Encoding.UTF8.GetString(Convert.FromBase64String(p[0]));
            int am; if (int.TryParse(p[1], out am) && am >= 0 && am <= 2) settings.ArrangeMode = am;
            string[] cs = p[2].Split(';');
            for (int i = 0; i < 6; i++)
            {
                string[] q = i < cs.Length ? cs[i].Split('~') : new string[] { "", "" };
                settings.CharName[i] = q[0].Length > 0 ? Encoding.UTF8.GetString(Convert.FromBase64String(q[0])) : "";
                settings.CharKey[i] = q.Length > 1 && q[1].Length > 0 ? Shortcut.Parse(q[1]) : null;
            }
            settings.CharKeys = true; settings.Save();
            UnregisterGameHotkeys(); hotkeysOn = false; if (hub != null && !hub.IsDisposed) hub.SyncAll();
            Notify(2000, "WakfuFocus", "\u00c9quipe \u00ab " + nm + " \u00bb charg\u00e9e.", ToolTipIcon.Info);
        }
        catch { Notify(2000, "WakfuFocus", "Impossible de charger cette \u00e9quipe.", ToolTipIcon.Warning); }
    }

    static string Prompt(string label, string def)
    {
        Form f = new Form(); f.Text = "WakfuFocus"; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.StartPosition = FormStartPosition.CenterScreen; f.ClientSize = new Size(360, 120); f.MaximizeBox = false; f.MinimizeBox = false; f.TopMost = true;
        f.BackColor = Theme.Bg; f.ForeColor = Theme.Text; f.Font = new Font("Segoe UI", 9f);
        Label l = new Label(); l.Text = label; l.SetBounds(12, 12, 336, 20);
        TextBox tb = new TextBox(); tb.Text = def; tb.SetBounds(12, 36, 336, 24);
        NiceButton ok = new NiceButton(); ok.Kind = 1; ok.Text = "OK"; ok.SetBounds(178, 74, 82, 34); ok.DialogResult = DialogResult.OK;
        NiceButton ca = new NiceButton(); ca.Text = "Annuler"; ca.SetBounds(266, 74, 82, 34); ca.DialogResult = DialogResult.Cancel;
        f.Controls.AddRange(new Control[] { l, tb, ok, ca }); f.AcceptButton = ok; f.CancelButton = ca;
        return f.ShowDialog() == DialogResult.OK ? tb.Text.Trim() : null;
    }

    ToastForm toast;
    public void Notify(int ms, string title, string text, ToolTipIcon icon)
    {
        if (settings == null || settings.MNotif == 2 || tray == null) { if (tray != null) tray.ShowBalloonTip(ms, title, text, icon); return; }
        try
        {
            if (toast != null && !toast.IsDisposed) toast.Close();
            Color c = icon == ToolTipIcon.Warning ? Color.FromArgb(255, 125, 125) : title.Contains("disponible") ? Color.FromArgb(120, 230, 150) : Theme.Gold;
            toast = new ToastForm(title, text, c, Math.Max(ms, 3000)); toast.Url = balloonUrl; balloonUrl = null;
            Rectangle wa; Point pos;
            if (settings.MNotif == 1 && meterForm != null && !meterForm.IsDisposed && meterForm.Visible)
            {
                wa = Screen.FromControl(meterForm).WorkingArea;
                int y = meterForm.Top - toast.Height - 6; if (y < wa.Top) y = meterForm.Bottom + 6;
                pos = new Point(Math.Min(Math.Max(wa.Left, meterForm.Left), wa.Right - toast.Width), y);
            }
            else
            {
                IntPtr h = GetForegroundWindow(); if (!IsWakfu(h)) h = lastWakfu;
                Screen sc = h != IntPtr.Zero ? Screen.FromHandle(h) : Screen.PrimaryScreen; wa = sc.WorkingArea;
                pos = new Point(wa.Left + (wa.Width - toast.Width) / 2, wa.Top + 60);
            }
            toast.Location = pos; toast.Show();
        }
        catch { try { tray.ShowBalloonTip(ms, title, text, icon); } catch { } }
    }

    void PumpAlerts()
    {
        if (meter == null) return;
        List<string> a = meter.TakeAlerts();
        meter.RareMin = settings.MRareMin; meter.KamasAll = settings.MKamasAll;
        List<string> rare = a.FindAll(x => x.StartsWith("\u0001")); a.RemoveAll(x => x.StartsWith("\u0001"));
        if (rare.Count > 0 && settings.MRare)
        {
            System.Media.SystemSounds.Exclamation.Play();
            string[] q = rare[rare.Count - 1].Substring(1).Split('\u0002');
            Notify(8000, "Drop rare : " + q[0], q.Length > 1 ? q[1] : "", ToolTipIcon.Info);
        }
        if (a.Count == 0 || !settings.MAlert) return;
        System.Media.SystemSounds.Asterisk.Play();
        string t = a[a.Count - 1]; if (t.Length > 200) t = t.Substring(0, 200) + "\u2026";
        Notify(5000, "WakfuFocus", t, ToolTipIcon.Info);
    }

    public void OpenAdvanced()
    {
        OpenHub(1);
    }

    void UpdateHotkeys()
    {
        try { TrackWindows(); } catch { }
        if (paused && (DateTime.UtcNow - captureAt).TotalSeconds > 15) { paused = false; captureMouse = null; } // securite : jamais bloque
        try { PumpAlerts(); } catch { }
        IntPtr fgw = GetForegroundWindow();
        if (IsWakfu(fgw)) lastWakfu = fgw;
        bool want = ShortcutsShouldBeActive();
        if (want && !hotkeysOn) { RegisterGameHotkeys(); hotkeysOn = true; }
        else if (!want && hotkeysOn) { UnregisterGameHotkeys(); hotkeysOn = false; }
    }

    void RegKey(int id, Shortcut sc)
    {
        if (sc.IsMouse) return;
        Keys kd = sc.KeyData; uint mods = MOD_NOREPEAT;
        if ((kd & Keys.Control) != 0) mods |= MOD_CONTROL;
        if ((kd & Keys.Shift) != 0) mods |= MOD_SHIFT;
        if ((kd & Keys.Alt) != 0) mods |= MOD_ALT;
        RegisterHotKey(Handle, id, mods, (uint)(kd & Keys.KeyCode));
    }

    void RegisterGameHotkeys()
    {
        RegKey(ID_CALIB, settings.CalibKey); RegKey(ID_PRET, settings.PretKey); RegKey(ID_DETECT, settings.DetectKey);
        RegisterGameHotkeys2();
    }

    void RegisterGameHotkeys2()
    {
        if (!settings.Next.IsMouse)
        {
            Keys kd = settings.Next.KeyData;
            uint mods = MOD_NOREPEAT;
            if ((kd & Keys.Control) != 0) mods |= MOD_CONTROL;
            if ((kd & Keys.Shift) != 0) mods |= MOD_SHIFT;
            if ((kd & Keys.Alt) != 0) mods |= MOD_ALT;
            RegisterHotKey(Handle, ID_NEXT, mods, (uint)(kd & Keys.KeyCode));
        }
        if (settings.DirectKeys)
            for (int i = 1; i <= 6; i++)
                RegisterHotKey(Handle, ID_IDX_BASE + i, MOD_CONTROL | MOD_NOREPEAT, (uint)Keys.F1 + (uint)(i - 1));
        if (settings.CharKeys) for (int i = 0; i < 6; i++) if (settings.CharKey[i] != null && !string.IsNullOrEmpty(settings.CharName[i])) RegKey(ID_CHAR_BASE + i, settings.CharKey[i]);
    }

    void UnregisterGameHotkeys()
    {
        UnregisterHotKey(Handle, ID_NEXT); UnregisterHotKey(Handle, ID_CALIB); UnregisterHotKey(Handle, ID_PRET); UnregisterHotKey(Handle, ID_DETECT);
        for (int i = 1; i <= 6; i++) UnregisterHotKey(Handle, ID_IDX_BASE + i);
        for (int i = 0; i < 6; i++) UnregisterHotKey(Handle, ID_CHAR_BASE + i);
    }

    static bool IsBtn(Shortcut sc, int button) { return sc.IsMouse && sc.MouseButton == button; }

    // Capture faite sur un fil a part, avec delai maximum : l'interface ne peut pas se bloquer.
    static Bitmap CaptureSafe(IntPtr h)
    {
        Bitmap r = null;
        Thread t = new Thread(delegate() { r = Vision.Capture(h, null); });
        t.IsBackground = true; t.Start();
        return t.Join(2500) ? r : null;
    }

    // Tourne sur son propre fil : la souris n'est jamais ralentie par l'interface.
    IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
                {
                    MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    int button = (int)((info.mouseData >> 16) & 0xFFFF);
                    Action<int> cm = captureMouse;
                    if (paused && cm != null) { if (msg == WM_XBUTTONDOWN) BeginInvoke(new MethodInvoker(delegate { cm(button); })); return (IntPtr)1; }
                    MethodInvoker act = null;
                    if (IsBtn(settings.Next, button)) act = FocusNext;
                    else if (IsBtn(settings.DetectKey, button)) act = ToggleDetect;
                    else if (IsBtn(settings.CalibKey, button)) act = StartCalibration;
                    else if (IsBtn(settings.PretKey, button)) act = LearnPret;
                    else if (settings.CharKeys) { for (int ci = 0; ci < 6; ci++) if (settings.CharKey[ci] != null && !string.IsNullOrEmpty(settings.CharName[ci]) && IsBtn(settings.CharKey[ci], button)) { int cc = ci; act = delegate { FocusChar(cc); }; break; } }
                    if (act != null && ShortcutsShouldBeActive())
                    {
                        if (msg == WM_XBUTTONDOWN) BeginInvoke(act);
                        return (IntPtr)1;
                    }
                }
            }
        }
        catch { }
        return CallNextHookEx(mouseHook, nCode, wParam, lParam);
    }

    void HookThread()
    {
        mouseProc = MouseHookProc;
        mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, GetModuleHandle(null), 0);
        Application.Run();
    }

    static string GetTitle(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(256);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    static bool IsWakfu(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        if (GetTitle(h).IndexOf("WAKFU", StringComparison.Ordinal) < 0) return false;
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName.Equals("javaw", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    static List<IntPtr> GetWakfuWindows()
    {
        List<IntPtr> list = new List<IntPtr>();
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            if (IsWindowVisible(h) && IsWakfu(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        list.Sort(delegate (IntPtr a, IntPtr b) { return string.Compare(GetTitle(a), GetTitle(b), StringComparison.CurrentCulture); });
        return list;
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    // Passe au premier plan sans "taper" de touche dans le jeu quand c'est possible :
    // l'ancienne astuce (appui sur Alt) faisait parfois clignoter la fenetre Wakfu.
    static void ActivateWindow(IntPtr h)
    {
        try
        {
            if (GetForegroundWindow() == h) return;
            if (IsIconic(h)) ShowWindow(h, 9);
            if (SetForegroundWindow(h) && GetForegroundWindow() == h) return;
            SwitchToThisWindow(h, true);
            if (GetForegroundWindow() == h) return;
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(h);
            BringWindowToTop(h);
        }
        catch { }
    }

    Calib FindCalib(List<Calib> list, string title)
    {
        foreach (Calib c in list) if (c.Title == title) return c;
        return list.Count > 0 ? list[0] : null;
    }

    // Tourne en arriere-plan : regarde la zone calibree dans chaque fenetre Wakfu
    // et met au premier plan celle dont la zone vient de passer a "c'est mon tour".
    void DetectLoop()
    {
        Bitmap buf = null;
        Dictionary<IntPtr, int> streak = new Dictionary<IntPtr, int>();
        Dictionary<IntPtr, bool> matched = new Dictionary<IntPtr, bool>();
        int tick = 0;
        while (running)
        {
            Thread.Sleep(80);
            try
            {
                List<Calib> calibs = settings.Calibs;
                if (!settings.ScreenDetect || paused) { streak.Clear(); matched.Clear(); titles.Clear(); pendT = IntPtr.Zero; continue; }
                if (settings.DetectMode != 1) TitleStep(); else { titles.Clear(); pendT = IntPtr.Zero; }
                if (settings.DetectMode == 0 || calibs.Count == 0) { streak.Clear(); matched.Clear(); continue; }
                tick++;
                IntPtr fg = GetForegroundWindow();
                StringBuilder log = settings.Debug ? new StringBuilder() : null;
                bool switched = false, fgMatch = false; IntPtr cand = IntPtr.Zero;
                foreach (IntPtr h in GetWakfuWindows())
                {
                    Bitmap b = Vision.Capture(h, buf);
                    if (b == null) continue;
                    if (b != buf) { if (buf != null) buf.Dispose(); buf = b; }
                    string title = GetTitle(h);
                    Calib c = FindCalib(calibs, title);
                    Rectangle z = c.ZoneFor(b.Width, b.Height);
                    if (z.Width < 2 || z.Height < 2) continue;
                    byte[] sg = Vision.Signature(b, z); int d = Vision.Diff(sg, c.Sig); int dn = Vision.NormDiff(sg, c.Sig);
                    int st; streak.TryGetValue(h, out st);
                    bool pret = false; if (c.Not.Count > 0) { Rectangle pz = c.PretFor(b.Width, b.Height); byte[] sp = pz == z ? sg : (pz.Width > 1 && pz.Height > 1 ? Vision.Signature(b, pz) : null); if (sp != null) foreach (byte[] nb in c.Not) if (Vision.NormDiff(sp, nb) < dn) pret = true; } st = (!pret && (d <= settings.Threshold || dn <= 14)) ? st + 1 : 0;
                    streak[h] = st;
                    bool now = st >= 2, was;
                    matched.TryGetValue(h, out was);
                    matched[h] = now;
                    if (log != null) log.Append(" [" + title + " #" + h + " ecart=" + d + "/" + dn + (pret ? " PRET" : "") + (now ? " TOUR" : "") + (h == fg ? " fg" : "") + "]");
                    if (h == fg && st >= 1) fgMatch = true;
                    if (now && !was && h != fg) cand = h;
                }
                // On ne bascule pas si la fenetre active affiche elle aussi "mon tour"
                // (phase de placement : les deux fenetres ont le bouton allume).
                if (cand != IntPtr.Zero)
                {
                    if (!fgMatch && (DateTime.UtcNow - lastSwitch).TotalMilliseconds > 700)
                    {
                        lastSwitch = DateTime.UtcNow;
                        IntPtr target = cand;
                        switched = true;
                        if (log != null) log.Append(" => SWITCH");
                        BeginInvoke(new MethodInvoker(delegate { ActivateWindow(target); }));
                    }
                    else matched[cand] = false;
                }
                if (log != null && (switched || tick % 12 == 0)) WriteLog(log.ToString());
            }
            catch { }
        }
    }

    // Detection par le titre : quand un perso commence son tour, sa fenetre prend son nom.
    // Si deux fenetres changent en meme temps (debut / fin de combat), on ne bascule pas.
    Dictionary<IntPtr, string> titles = new Dictionary<IntPtr, string>();
    IntPtr pendT = IntPtr.Zero; DateTime pendAt;
    void TitleStep()
    {
        IntPtr fg = GetForegroundWindow();
        List<IntPtr> wins = GetWakfuWindows();
        int nb = 0; IntPtr cand = IntPtr.Zero;
        foreach (IntPtr h in wins)
        {
            string t = GetTitle(h), old;
            if (titles.TryGetValue(h, out old) && old != t)
            {
                nb++; if (h != fg) cand = h;
                if (settings.Debug) WriteLog(" TITRE #" + h + " " + old + " -> " + t + (h == fg ? " fg" : ""));
            }
            titles[h] = t;
        }
        if (titles.Count > wins.Count)
        {
            List<IntPtr> dead = new List<IntPtr>();
            foreach (IntPtr k in titles.Keys) if (!wins.Contains(k)) dead.Add(k);
            foreach (IntPtr k in dead) titles.Remove(k);
        }
        if (pendT != IntPtr.Zero)
        {
            if (nb > 0) { pendT = IntPtr.Zero; if (settings.Debug) WriteLog(" TITRE annule (plusieurs changements)"); }
            else if ((DateTime.UtcNow - pendAt).TotalMilliseconds >= 200)
            {
                IntPtr target = pendT; pendT = IntPtr.Zero;
                if (target != fg && IsWakfu(target) && (DateTime.UtcNow - lastSwitch).TotalMilliseconds > 700)
                {
                    lastSwitch = DateTime.UtcNow;
                    if (settings.Debug) WriteLog(" TITRE => SWITCH #" + target);
                    BeginInvoke(new MethodInvoker(delegate { ActivateWindow(target); }));
                }
            }
        }
        else if (nb == 1 && cand != IntPtr.Zero) { pendT = cand; pendAt = DateTime.UtcNow; }
    }

    static void WriteLog(string line)
    {
        try
        {
            string p = Path.Combine(Settings.Dir, "detect.log");
            if (File.Exists(p) && new FileInfo(p).Length > 300000) File.Delete(p);
            File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.f", CultureInfo.InvariantCulture) + line + Environment.NewLine);
        }
        catch { }
    }

    public void StartCalibration()
    {
        if (paused) return;
        IntPtr h = IsWakfu(lastWakfu) ? lastWakfu : IntPtr.Zero;
        if (h == IntPtr.Zero) { List<IntPtr> w = GetWakfuWindows(); if (w.Count > 0) h = w[0]; }
        if (h == IntPtr.Zero) { Notify(3000, "WakfuFocus", "Aucune fenêtre Wakfu trouvée.", ToolTipIcon.Warning); return; }
        Bitmap shot = CaptureSafe(h);
        if (shot == null) { Notify(3000, "WakfuFocus", "Impossible de lire l'image de la fenêtre (réduite ?).", ToolTipIcon.Warning); return; }
        string title = GetTitle(h);
        paused = true;
        UnregisterGameHotkeys(); hotkeysOn = false;
        try
        {
            using (CalibForm f = new CalibForm(shot, title, appIcon))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    Rectangle zone = f.Zone;
                    Calib c = new Calib();
                    c.Title = title;
                    c.X = zone.X; c.Y = zone.Y; c.W = zone.Width; c.H = zone.Height;
                    c.CW = shot.Width; c.CH = shot.Height;
                    c.Sig = Vision.Signature(shot, zone); SaveCrop(shot, zone, "tour.png");
                    Calib old = FindCalib(settings.Calibs, title);
                    if (old != null && old.Not.Count > 0)
                    {
                        // Le « Prêt » est garde tel quel, avec sa propre zone.
                        c.Not = old.Not;
                        if (old.POX > 0) { c.POX = old.POX; c.POY = old.POY; c.PW = old.PW; c.PH = old.PH; }
                        else { c.POX = old.CW - old.X; c.POY = old.CH - old.Y; c.PW = old.W; c.PH = old.H; }
                    }
                    List<Calib> list = new List<Calib>();
                    list.Add(c);
                    
                    settings.Calibs = list;
                    settings.ScreenDetect = true;
                    settings.Save();
                    Notify(3000, "WakfuFocus", "Détection du tour calibrée et activée.", ToolTipIcon.Info);
                }
            }
        }
        finally { shot.Dispose(); paused = false; UpdateTray(); }
    }

    // Enregistre l'aspect de la zone pendant le placement (bouton "Pret") :
    // une fenetre qui ressemble plus a "Pret" qu'a "mon tour" ne declenche rien.
    static void SaveCrop(Bitmap shot, Rectangle z, string name)
    {
        try
        {
            using (Bitmap b = shot.Clone(z, PixelFormat.Format24bppRgb))
            {
                b.Save(Path.Combine(Settings.Dir, name), ImageFormat.Png);
                b.Save(Path.Combine(Settings.ExeDir, "WakfuFocus-" + name), ImageFormat.Png);
            }
        }
        catch { }
    }

    // Cree WakfuFocus-partage.zip sur le Bureau : l'exe + le calibrage + les deux images.
    public void MakeShare()
    {
        try
        {
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string zip = Path.Combine(desk, "WakfuFocus-partage.zip");
            if (File.Exists(zip)) File.Delete(zip);
            using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (string n in new string[] { Path.GetFileName(Application.ExecutablePath), "WakfuFocus-calibrage.txt", "WakfuFocus-tour.png", "WakfuFocus-pret.png" })
                {
                    string p = Path.Combine(Settings.ExeDir, n);
                    if (File.Exists(p)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, p, "WakfuFocus/" + n);
                }
            }
            Notify(4000, "WakfuFocus", "WakfuFocus-partage.zip créé sur ton Bureau : envoie ce fichier.", ToolTipIcon.Info);
        }
        catch (Exception ex) { Notify(4000, "WakfuFocus", "Impossible de créer le paquet : " + ex.Message, ToolTipIcon.Warning); }
    }

    public void LearnPret()
    {
        IntPtr h = IsWakfu(lastWakfu) ? lastWakfu : IntPtr.Zero;
        if (h == IntPtr.Zero) { Notify(3000, "WakfuFocus", "Aucune fenêtre Wakfu active.", ToolTipIcon.Warning); return; }
        Calib c = FindCalib(settings.Calibs, GetTitle(h));
        if (c == null) { Notify(3000, "WakfuFocus", "Calibre d'abord la détection du tour (Ctrl+Alt+C).", ToolTipIcon.Warning); return; }
        Bitmap shot = CaptureSafe(h);
        if (shot == null) return;
        try
        {
            Rectangle tz = c.ZoneFor(shot.Width, shot.Height);
            int pox = shot.Width - tz.X, poy = shot.Height - tz.Y;
            if (pox != c.POX || poy != c.POY || tz.Width != c.PW || tz.Height != c.PH) c.Not = new List<byte[]>();
            c.POX = pox; c.POY = poy; c.PW = tz.Width; c.PH = tz.Height;
            List<byte[]> n = new List<byte[]>(c.Not);
            n.Add(Vision.Signature(shot, tz)); SaveCrop(shot, tz, "pret.png");
            if (n.Count > 6) n.RemoveAt(0);
            c.Not = n;
            settings.Save();
            UpdateTray(); Notify(3000, "WakfuFocus", "État « Prêt » enregistré : plus de bascule pendant le placement.", ToolTipIcon.Info);
        }
        finally { shot.Dispose(); }
    }

    public void CycleMode() { settings.DetectMode = (settings.DetectMode + 1) % 3; settings.Save(); UpdateTray(); }

    public void ToggleDetect()
    {
        if (settings.DetectMode == 1 && settings.Calibs.Count == 0) { StartCalibration(); return; }
        settings.ScreenDetect = !settings.ScreenDetect;
        Notify(1500, "WakfuFocus", settings.ScreenDetect ? "Détection du tour ACTIVÉE" : "Détection du tour DÉSACTIVÉE (mode manuel)", ToolTipIcon.Info);
        settings.Save();
        UpdateTray();
    }

    void FocusNext()
    {
        List<IntPtr> wins = GetWakfuWindows();
        if (wins.Count == 0) return;
        int idx = wins.IndexOf(GetForegroundWindow());
        ActivateWindow(wins[(idx + 1) % wins.Count]);
    }

    void FocusIndex(int n)
    {
        List<IntPtr> wins = GetWakfuWindows();
        if (n <= wins.Count) ActivateWindow(wins[n - 1]);
    }

    void OpenSettings()
    {
        OpenHub(0);
    }

    // Pendant qu'on choisit une touche dans les reglages, on libere les raccourcis.
    // Pendant le choix d'une touche : les raccourcis sont coupes et les boutons lateraux arrivent ici.
    volatile Action<int> captureMouse; DateTime captureAt;
    public void SetCapture(bool on) { SetCapture(on, null); }
    public void SetCapture(bool on, Action<int> mouse)
    {
        paused = on; captureMouse = on ? mouse : null; captureAt = DateTime.UtcNow;
        if (on) { UnregisterGameHotkeys(); hotkeysOn = false; }
    }

    public void AfterApply()
    {
        UnregisterGameHotkeys(); hotkeysOn = false;
        UpdateTray();
    }

    void ToggleAuto()
    {
        settings.AutoFocus = !settings.AutoFocus;
        settings.Save();
        UpdateTray();
        Notify(2000, "WakfuFocus", "Auto-focus " + (settings.AutoFocus ? "activé" : "désactivé"), ToolTipIcon.Info);
    }

    void UpdateTray()
    {
        string t = "WakfuFocus - " + settings.Next + (settings.ScreenDetect ? " - bascule ON" : " - bascule OFF");
        tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        if (hub != null && !hub.IsDisposed) hub.RefreshState();
        detectItem.Text = "Détection du tour : " + (settings.DetectMode == 1 && settings.Calibs.Count == 0 ? "à calibrer" : (settings.ScreenDetect ? "ON" : "OFF"));
        toggleItem.Text = "Auto-focus : " + (settings.AutoFocus ? "ON" : "OFF") + "   (Ctrl+Alt+F)";
    }

    void Quit()
    {
        running = false; meter.Run = false; meter.Save();
        timer.Stop();
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
        DeregisterShellHookWindow(Handle);
        tray.Visible = false;
        Application.Exit();
    }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    public static void Main()
    {
        string[] av = Environment.GetCommandLineArgs();
        if (av.Length >= 3 && av[1] == "--meter-replay") { string o = Path.Combine(Path.GetTempPath(), "wf_meter.txt"); try { File.WriteAllText(o, Meter.Replay(av[2], 6000)); } catch (Exception ex) { File.WriteAllText(o, ex.ToString()); } return; }
        if (av.Length >= 3 && av[1] == "--render-help") { Application.EnableVisualStyles(); SetProcessDPIAware(); Form h = SettingsForm.BuildHelp(SystemIcons.Application, new Font("Segoe UI", 9.5f)); h.StartPosition = FormStartPosition.Manual; h.Location = new Point(-4000, -4000); h.Show(); Application.DoEvents(); using (Bitmap b = new Bitmap(h.Width, h.Height)) { h.DrawToBitmap(b, new Rectangle(0, 0, h.Width, h.Height)); b.Save(av[2]); } return; }
        if (av.Length >= 3 && av[1] == "--gamedata-test") { StringBuilder sb = new StringBuilder(); DateTime t0 = DateTime.Now; GameData.LoadLocal(); GameData.Update(false); sb.AppendLine(GameData.Status + "  " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s"); foreach (string n in new string[] { "Branche de Houx", "Graine de Sapin Magique", "Gelano", "Dragolyre", "Tissu de Plage", "Biome Ébène", "Bois de Pommier" }) { GameData.Info i = GameData.Get(n); sb.AppendLine(n + " -> " + (i == null ? "?" : GameData.RarityName[Math.Min(7, i.Rarity)] + " niv " + i.Level + " equip=" + i.Equip + " uses=" + i.Uses)); } File.WriteAllText(av[2], sb.ToString()); return; }
        if (av.Length >= 4 && av[1] == "--tail-test")
        {
            Meter mt = new Meter(); Meter.Trace = new StringBuilder(); mt.HistPath = Path.Combine(Path.GetTempPath(), "wf_hist_test.txt");
            string ownT = Environment.GetEnvironmentVariable("WF_OWN") ?? ""; mt.IsAlly = nm => ownT.Split(',').Contains(nm);
            mt.Run = true; Thread th = new Thread(mt.TailLoop); th.IsBackground = true; th.Start();
            DateTime end = DateTime.UtcNow.AddSeconds(int.Parse(av[2]));
            while (DateTime.UtcNow < end)
            {
                Thread.Sleep(500); FightRecord fr = mt.TakeSummary();
                if (fr != null) lock (Meter.Trace) Meter.Trace.AppendLine(DateTime.Now.ToString("HH:mm:ss") + " RESUME kamas=" + fr.Kamas + " xp=" + fr.Xp + " items=" + fr.Items + " equipe=" + fr.Team.Count);
                if (mt.LastRecChanged) { mt.LastRecChanged = false; FightRecord h = mt.History[0]; lock (Meter.Trace) Meter.Trace.AppendLine(DateTime.Now.ToString("HH:mm:ss") + " MAJ kamas=" + h.Kamas + " xp=" + h.Xp + " items=" + h.Items); }
                File.WriteAllText(av[3], Meter.Trace.ToString());
            }
            return;
        }
        if (av.Length >= 4 && av[1] == "--render-hub") try { Application.EnableVisualStyles(); SetProcessDPIAware(); HubForm h = new HubForm(Settings.Load(), SystemIcons.Application, null); h.StartPosition = FormStartPosition.Manual; h.Location = new Point(-4000, -4000); h.Show(); h.ShowTab(int.Parse(av[2])); Application.DoEvents(); using (Bitmap b = new Bitmap(h.Width, h.Height)) { h.DrawToBitmap(b, new Rectangle(0, 0, h.Width, h.Height)); b.Save(av[3]); } return; } catch (Exception ex) { File.WriteAllText(av[3] + ".txt", ex.ToString()); return; }
        bool created;
        using (Mutex mutex = new Mutex(true, "WakfuFocus_SingleInstance", out created))
        {
            if (!created)
            {
                MessageBox.Show("WakfuFocus tourne déjà (icône près de l'horloge).", "WakfuFocus");
                return;
            }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            WakfuFocusApp app = new WakfuFocusApp();
            IntPtr h = app.Handle; // cree la fenetre cachee sans l'afficher
            GC.KeepAlive(h);
            Application.Run();
        }
    }
}
