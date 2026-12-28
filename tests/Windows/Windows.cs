using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms;
class Fake : Service
{
    public int state = 1, code = 0;
    public Fake(string root) : base(root) { }
    public override bool Here { get { return true; } }
    protected override int State { get { return state; } }
    protected override int Code { get { return code; } }
    public override string Start() { state = 4; return null; }
    public override void Stop() { state = 1; code = 0; }
    public override string LastLine { get { return "last words"; } }
}
static class T
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each f, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetDlgItemText(IntPtr h, int id, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, int m, IntPtr w, IntPtr l);
    static readonly List<string> asked = new List<string>(); static IntPtr answered;
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, F).SetValue(o, v); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static int bad;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } }
    static bool Wait(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); if (done()) return true; System.Threading.Thread.Sleep(30); } return done(); }
    static int Grey(int x, int y) { IntPtr dc = GetDC(IntPtr.Zero); uint c = GetPixel(dc, x, y); ReleaseDC(IntPtr.Zero, dc); return (int)((c & 255) + ((c >> 8) & 255) + ((c >> 16) & 255)) / 3; }

    [STAThread] static int Main(string[] a)
    {
        string W = a[0], B = a[1], installed = a[2]; Directory.CreateDirectory(W);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(150000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();

        // ---- the expert map in a space it does not fit ----
        var map = new ExpertMap(); var sample = new ExpertMap.Sample { Tier = new int[576], Rate = Enumerable.Range(0, 576).Select(i => (double)i).ToArray(), Recent = new double[576] };
        map.Show(sample); bool fits = map.Place(new RectangleF(0, 0, 40, 50), 1f); string threw = null;
        try { map.Show(sample); map.Show(sample); } catch (Exception e) { threw = e.GetType().Name; }
        Check("a map that has no room: the next figures are taken without a fault", !fits && threw == null, threw);
        Check("        and with room it is laid out again", map.Place(new RectangleF(0, 0, 900, 50), 1f), "");

        // ---- settings.json ----
        string r = Path.Combine(W, "s1"); Directory.CreateDirectory(r);
        File.WriteAllText(Path.Combine(r, "settings.json"), "{\"model\":{\"repo\":\"a/b\",\"file\":\"x.basalt\\n\",\"folder\":\"\\\\models\"},\"overlay\":{\"monitor\":\"a\\tb\\u0001\\\\c\\\"d\"}}");
        var s = new Settings(r); string monitor = s.Monitor; s.Save(); var again = new Settings(r);
        Check("a tab, a control character, a backslash and a quote in a value come back the same after a save", !again.Broken && !again.Unread && again.Monitor == monitor && monitor == "a\tb\u0001\\c\"d", again.Broken + " " + again.Monitor);
        Check("a file name with a line break at its end, and a folder without a drive, are not taken", s.ModelFile == "Qwen4-35B-A3B-NVFP4.basalt" && s.ModelFolder == "" && !Settings.Rooted("D:models") && !Settings.Rooted(@"\models") && Settings.Rooted(@"D:\m") && Settings.Rooted(@"\\pc\share\m"), s.ModelFile + "|" + s.ModelFolder);
        string locked = Path.Combine(W, "s2"); Directory.CreateDirectory(locked); File.WriteAllText(Path.Combine(locked, "settings.json"), "{\"network\":{\"share\":false}}");
        using (new FileStream(Path.Combine(locked, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var p = Settings.Peek(locked);
            Check("a settings file that cannot be read is said to be unread, so the service does not start on defaults", p.Unread && !p.Broken, p.Unread);
        }
        Check("        and read once it can be", !Settings.Peek(locked).Unread, "");

        // ---- the service was stopped by someone, or went away ----
        string sv = Path.Combine(W, "v1"); Directory.CreateDirectory(sv); File.WriteAllText(Path.Combine(sv, "basalt-args.txt"), "--port 18797\r\n");
        var fake = new Fake(sv); var server = new Server(sv, new Settings(sv), fake); var said = new List<string>();
        server.Exited += line => said.Add(line ?? "(stopped)");
        fake.state = 4; server.Refresh(); server.Watch();
        fake.state = 0; server.Refresh(); server.Watch();
        Check("Windows does not say how the service is: nothing is reported", said.Count == 0, string.Join(",", said));
        fake.state = 3; server.Refresh(); server.Watch();
        Check("it is stopping: nothing is reported yet", said.Count == 0, string.Join(",", said));
        fake.state = 1; fake.code = 0; server.Refresh(); server.Watch();
        Check("stopped by someone, as asked: reported as a stop, not as a fault", said.Count == 1 && said[0] == "(stopped)", string.Join(",", said));
        server.Refresh(); server.Watch(); Check("        and once only", said.Count == 1, "");
        fake.state = 4; server.Refresh(); server.Watch(); fake.state = 1; fake.code = 1067; server.Refresh(); server.Watch();
        Check("went away by itself: reported with Basalt's last line", said.Count == 2 && said[1] == "last words", string.Join(",", said));

        // ---- the settings window on a screen that is not high enough ----
        Screen small = Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).First(); float scale = Native.Scale(small.Bounds);
        var w = new SettingsWindow(sv, new Settings(sv), server, false, () => false); w.Show(); Pump(400); Wpf.Move(w, small.WorkingArea.X, small.WorkingArea.Y); Pump(300);
        var scroll = Wpf.All<System.Windows.Controls.ScrollViewer>((System.Windows.DependencyObject)w.Content).First(); double normal = w.ActualHeight;
        Check("the settings window on a monitor with room: no scrolling", scroll.ScrollableHeight == 0 && Wpf.Bounds(w).Bottom <= small.WorkingArea.Bottom && w.MaxHeight <= small.WorkingArea.Height / scale, Wpf.Bounds(w));
        var filler = new System.Windows.Controls.Border { Height = 4000 }; var inside = (System.Windows.Controls.Panel)scroll.Content; inside.Children.Add(filler); Pump(300);
        Check("        higher than the screen: it ends at the screen and scrolls, and OK stays in sight", scroll.ScrollableHeight > 1000 && Wpf.Bounds(w).Height <= small.WorkingArea.Height && Get<System.Windows.Controls.Button>(w, "ok").TranslatePoint(new System.Windows.Point(0, 30), w).Y < w.ActualHeight, Wpf.Bounds(w) + " in " + small.WorkingArea);
        inside.Children.Remove(filler); Pump(300);
        Check("        and back to its own size when it fits again", scroll.ScrollableHeight == 0 && Math.Abs(w.ActualHeight - normal) < 1, w.ActualHeight);
        // ---- and on one that is not wide enough ----
        Check("the settings window knows how wide its screen is", w.MaxWidth <= small.WorkingArea.Width / scale && w.ActualWidth == 1000, w.MaxWidth + " " + w.ActualWidth);
        w.MaxWidth = w.Width = 900; Pump(400); var last = Get<System.Windows.Controls.Button>(w, "cancel");
        Check("        narrower, as on a small screen: OK and Cancel are in it, and no text is cut off", Math.Abs(w.ActualWidth - 900) < 1 && last.TranslatePoint(new System.Windows.Point(last.ActualWidth, 0), w).X <= w.ActualWidth && Wpf.Tight(w) == "", w.ActualWidth + " " + Wpf.Tight(w));
        w.Close();

        // ---- the tray menu, closed as a window ----
        // Alt+F4 does that: Alt closes the menu, and F4 closes the window under it while the menu still fades.
        {
            var menu = new Ui.TrayMenu(); menu.Items.Add(new Ui.Entry { Text = "One" }); menu.Items.Add(new Ui.Entry { Text = "Two" });
            var corner = new Point(small.WorkingArea.X + 60, small.WorkingArea.Y + 60); menu.Open(corner); Pump(500); bool shown = menu.IsOpen;
            var under = Get<System.Windows.Interop.HwndSource>(menu, "under"); SendMessageW(under.Handle, 0x112, new IntPtr(0xF060), IntPtr.Zero); Pump(700); bool closed = !menu.IsOpen;
            menu.Open(corner); Pump(500); bool anew = menu.IsOpen; menu.IsOpen = false; Pump(400);
            Check("the tray menu's own window is closed from the keyboard: the menu closes, and opens again the next time", shown && closed && anew && Get<System.Windows.Interop.HwndSource>(menu, "under") == null, "shown " + shown + ", closed " + closed + ", opens again " + anew);
            // Taken away altogether, by another program: no word of that reaches the menu.
            menu.Open(corner); Pump(500); SendMessageW(Get<System.Windows.Interop.HwndSource>(menu, "under").Handle, 0x10, IntPtr.Zero, IntPtr.Zero); Pump(500);
            menu.Open(corner); Pump(500); var live = Get<System.Windows.Interop.HwndSource>(menu, "under"); bool reopened = menu.IsOpen && live != null && !live.IsDisposed; menu.IsOpen = false; Pump(400);
            Check("        its window is taken away from outside: the menu opens again all the same", reopened, "open " + reopened);
        }

        // ---- the overlay: from 85% to 100% ----
        string ov = Path.Combine(W, "o1"); Directory.CreateDirectory(ov); File.WriteAllText(Path.Combine(ov, "basalt-args.txt"), "--port 18798\r\n");
        Func<int, string> json = level => "{\"overlay\": {\"show\": true, \"position\": \"top-right\", \"lines\": 2, \"monitor\": \"" + small.DeviceName.Replace("\\", "\\\\") + "\", \"opacity\": " + level + "}}";
        string file = Path.Combine(ov, "settings.json"); File.WriteAllText(file, json(85));
        var os = new Settings(ov); var o = new Overlay(new Server(ov, os), os); o.SetStatus("Ready, GPU free", Color.LimeGreen); Pump(800);
        var white = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = Rectangle.Inflate(o.Bounds, 40, 40), BackColor = Color.White, ShowInTaskbar = false, TopMost = true };
        white.Show(); Pump(200); Native.KeepOnTop(o.Handle); Pump(600);
        int px = o.Bounds.Right - 4, py = o.Bounds.Top + o.Bounds.Height / 2, at85 = Grey(px, py);
        File.WriteAllText(file, json(100)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5)); os.Reload(); o.Reload(); Pump(900); Native.KeepOnTop(o.Handle); Pump(500);
        int at100 = Grey(px, py);
        File.WriteAllText(file, json(40)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(10)); os.Reload(); o.Reload(); Pump(900); Native.KeepOnTop(o.Handle); Pump(500);
        int at40 = Grey(px, py);
        Check("the overlay over white: lighter at 40% than at 85%, and fully dark at 100%", at100 < 30 && at85 > at100 + 15 && at40 > at85 + 40, "grey at 85%: " + at85 + ", at 100%: " + at100 + ", at 40%: " + at40);
        white.Close(); o.Close(); Pump(200);

        // ---- the tray: Basalt that the user stopped stays stopped after "Check for updates" ----
        Updater.Releases = B + "/gh/releases/"; Tools.UvRelease = B + "/uv/latest"; ModelPack.Host = B + "/hf/";
        // Every question is answered with no, and noted.
        var no = new Timer { Interval = 100 };
        no.Tick += (x, e) => EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
        {
            var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64);
            if (c.ToString() != "#32770" || !IsWindowVisible(h) || h == answered) return true;
            var text = new System.Text.StringBuilder(2000); GetDlgItemText(h, 0xFFFF, text, 2000); asked.Add(text.ToString()); answered = h; PostMessage(h, 0x111, new IntPtr(7), IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        no.Tick += (x, e) => Answer.Questions(q => false, (q, y) => asked.Add(q));
        no.Start();
        var tray = new Tray(installed.TrimEnd('\\') + "\\"); var ts = Get<Server>(tray, "server");
        Func<string> status = () => Get<Ui.Entry>(tray, "status").Text;
        bool up = Wait(() => ts.Running && !Get<bool>(tray, "busy") && status().StartsWith("Ready"), 60000);
        Check("the tray starts the stand-in Basalt", up, status());
        var bots = Get<Ui.Entry>(tray, "botsItem"); Get<Ui.TrayMenu>(tray, "menu").Fill(); bots.Perform(); Pump(600); var shownBots = Shell.Open<BotsWindow>().ToList(); bots.Perform(); Pump(300);
        Check("Bots… in the tray menu opens the bots window, once", bots.Shown && bots.Text == Lang.T("Bots…") && shownBots.Count == 1 && Shell.Open<BotsWindow>().Count() == 1, bots.Text + " " + shownBots.Count);
        foreach (var b in Shell.Open<BotsWindow>().ToList()) b.Close(); Pump(300);
        Call(tray, "Stop"); Pump(500); bool down = !ts.Running;
        Call(tray, "Search"); bool began = Get<bool>(tray, "busy");
        Wait(() => !Get<bool>(tray, "busy"), 60000); Pump(1500);
        Check("stopped by hand, then Check for updates: it checks and Basalt stays stopped", down && began && !ts.Running && status() == "Stopped", status() + " | asked: " + string.Join(" / ", asked));
        Call(tray, "Start"); bool back = Wait(() => ts.Running && status().StartsWith("Ready"), 30000);
        Call(tray, "Search"); Wait(() => !Get<bool>(tray, "busy"), 60000); Pump(1500);
        Check("running, then Check for updates: Basalt keeps running", back && ts.Running, status());
        Call(tray, "Quit");
        Console.WriteLine(bad + " failed"); return bad;
    }
}
