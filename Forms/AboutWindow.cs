using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Who made this program, what it runs, and where both are at home.
sealed class AboutWindow : Form
{
    public const string Basalt = "https://github.com/jesdga95/basalt";
    // This program's own repository, as RepositoryUrl in the project file names it. Empty while that names none.
    public static readonly string Home = typeof(AboutWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(m => m.Key == "RepositoryUrl" && m.Value != null && m.Value.StartsWith("https://", StringComparison.Ordinal)).Select(m => m.Value).FirstOrDefault() ?? "";

    const int Edge = 18, Square = 250, Wide = 330;

    readonly CombRain rain = new CombRain();
    readonly Label title = new Label { Text = "BasaltTray" };
    readonly LinkLabel basalt = new LinkLabel(), home = new LinkLabel();
    readonly Button close = new Button { FlatStyle = FlatStyle.System };
    readonly List<KeyValuePair<Control, Rectangle>> places = new List<KeyValuePair<Control, Rectangle>>();
    readonly List<Font> fonts = new List<Font>();
    readonly ToolTip tips = new ToolTip();
    float scale = 1;

    // installed: Basalt's version, or null when it is not installed.
    public AboutWindow(string installed)
    {
        Text = Lang.T("About BasaltTray");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;
        bool dark = Application.IsDarkModeEnabled;
        Color dim = dark ? Color.FromArgb(160, 165, 175) : Color.FromArgb(95, 100, 110), link = dark ? Color.FromArgb(110, 165, 255) : Color.FromArgb(0, 102, 204);

        int x = Edge + Square + 24, y = Edge - 4;
        Put(rain, Edge, Edge, Square, Square);
        Put(title, x, y, Wide, 36); y += 38;
        Version v = typeof(AboutWindow).Assembly.GetName().Version;
        Words(Lang.T("Version {0}", v), x, y, 20, dim); y += 20;
        Words(installed == null ? Lang.T("Basalt is not installed") : "Basalt " + installed, x, y, 20, dim); y += 34;
        Words(Lang.T("Made by {0}", "Andriopoulos Nikolaos"), x, y, 20, ForeColor); y += 20;
        Words(Lang.T("Free software under the MIT License"), x, y, 20, dim); y += 34;
        Words(Lang.T("BasaltTray installs and runs Basalt, a local LLM server. Basalt is a project of its own, by jesdga95."), x, y, 56, ForeColor); y += 60;
        Link(basalt, Lang.T("Basalt on GitHub"), Basalt, x, y, link); y += 22;
        if (Home.Length > 0) Link(home, Lang.T("BasaltTray on GitHub"), Home, x, y, link);
        close.Text = Lang.T("Close");
        Put(close, x + Wide - 90, Edge + Square - 27, 90, 27);
        close.Click += (s, e) => Close();
        CancelButton = AcceptButton = close;
        ActiveControl = close;

        Screen screen = Screen.FromPoint(Cursor.Position);
        Location = screen.WorkingArea.Location;
        Arrange(Native.Scale(screen.Bounds));
    }

    void Put(Control c, int x, int y, int w, int h) { places.Add(new KeyValuePair<Control, Rectangle>(c, new Rectangle(x, y, w, h))); Controls.Add(c); }
    void Words(string t, int x, int y, int h, Color c) { Put(new Label { Text = t, ForeColor = c, UseMnemonic = false }, x, y, Wide, h); }

    void Link(LinkLabel l, string t, string target, int x, int y, Color c)
    {
        l.Text = t;
        l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = c;
        l.LinkBehavior = LinkBehavior.HoverUnderline;
        tips.SetToolTip(l, target);
        l.LinkClicked += (s, e) =>
        {
            try { using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { } }
            catch (System.ComponentModel.Win32Exception x2) { MessageBox.Show(this, x2.Message, "Basalt"); }
        };
        Put(l, x, y, Wide - 100, 20);
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    void Arrange(float to)
    {
        scale = to;
        Font plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel), big = new Font("Segoe UI Semibold", 24 * scale, GraphicsUnit.Pixel);
        fonts.Add(plain); fonts.Add(big);
        SuspendLayout();
        Font = plain;
        foreach (var p in places) { p.Key.Font = p.Key == title ? big : plain; p.Key.SetBounds(S(p.Value.X), S(p.Value.Y), S(p.Value.Width), S(p.Value.Height)); }
        ResumeLayout();
        var want = new Size(S(Edge + Square + 24 + Wide + Edge), S(Square + 2 * Edge));
        ClientSize = want;
        if (IsHandleCreated && ClientSize != want) Size = new Size(Width + want.Width - ClientSize.Width, Height + want.Height - ClientSize.Height);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + Math.Max(0, (a.Width - Width) / 2), a.Y + Math.Max(0, (a.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Native.SetForegroundWindow(Handle); }

    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize) { return false; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        var at = new Point(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4));
        base.WndProc(ref m);
        Arrange(to);
        Location = at;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { tips.Dispose(); foreach (Font f in fonts) f.Dispose(); }
    }
}
