using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Net; using System.Reflection;
using System.Runtime.InteropServices; using System.Text; using System.Windows.Forms;
static class Gui
{
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int rop);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each f, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetDlgItemText(IntPtr h, int id, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static int bad; static string B, here;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string Text(string name) { string f = Path.Combine(here, name); if (!File.Exists(f)) return ""; using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s)) return r.ReadToEnd(); }

    [STAThread] static int Main(string[] a)
    {
        string th = Environment.GetEnvironmentVariable("THEME"); if (th == "dark") Application.SetColorMode(SystemColorMode.Dark); else if (th == "light") Application.SetColorMode(SystemColorMode.Classic); else if (th == "system") Application.SetColorMode(SystemColorMode.System);
        if (Environment.GetEnvironmentVariable("LANGUAGE") != null) Lang.Use(Environment.GetEnvironmentVariable("LANGUAGE"));
        Console.WriteLine("colour mode " + Application.ColorMode + ", dark " + Application.IsDarkModeEnabled + ", window colour " + SystemColors.Window + ", control " + SystemColors.Control);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var main = System.Threading.Thread.CurrentThread;
        if (a[0] == "look" || a[0] == "move" || a[0] == "menu" || a[0] == "overlay") new System.Threading.Thread(() => { System.Threading.Thread.Sleep(20000);
            Console.WriteLine("STUCK");
            Environment.Exit(3); }) { IsBackground = true }.Start();
        if (a[0] == "look") return Look(a[1]); if (a[0] == "move") return Move(a[1]); if (a[0] == "menu") return Menu(a[1]); if (a[0] == "overlay") return Bar(a[1]);
        B = a[1]; Updater.Releases = B + "/gh/releases/"; Tools.UvRelease = B + "/uv/latest"; ModelPack.Host = B + "/hf/";
        string mode = a[0], from = a.Length > 3 ? a[3] : null; here = a[2].TrimEnd('\\') + "\\";
        bool hadSettings = File.Exists(Path.Combine(here, "settings.json"));
        var tray = new Tray(here); var clock = Stopwatch.StartNew();
        var questions = new List<string>(); var seen = new List<string>(); int phase = 0, served = 0, wait = 0; IntPtr answered = IntPtr.Zero; Job last = null;
        var t = new Timer { Interval = 200 };
        Action quit = () => { t.Stop(); Console.WriteLine(bad + " failed"); Call(tray, "Quit"); };
        Func<SettingsWindow> window = () => Get<SettingsWindow>(tray, "window");
        Func<string, Control> field = n => Get<Control>(window(), n);
        Action ok = () => ((Button)window().AcceptButton).PerformClick();
        t.Tick += (s, e) =>
        {
          try
          {
            EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
            {
                var c = new StringBuilder(64); GetClassName(h, c, 64);
                var title = new StringBuilder(64); GetWindowText(h, title, 64);
                if (c.ToString() != "#32770" || !IsWindowVisible(h) || h == answered || title.ToString() != "Basalt") return true;
                var text = new StringBuilder(2000); GetDlgItemText(h, 0xFFFF, text, 2000); string q = text.ToString();
                // Yes only to installing here and to restarting. Everything else, the firewall above all, gets a No.
                bool yes = mode == "first" && (q.Contains("and install it here?") || q.StartsWith("Restart Basalt now"));
                bool asks = GetDlgItem(h, 6) != IntPtr.Zero;      // a Yes button
                questions.Add((!asks ? "ok: " : yes ? "yes: " : "no: ") + q); answered = h; PostMessage(h, 0x111, new IntPtr(!asks ? 1 : yes ? 6 : 7), IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
            Answer.Questions(q => mode == "first" && (q.Contains("and install it here?") || q.StartsWith("Restart Basalt now")), (q, y) => questions.Add((y ? "yes: " : "no: ") + q));
            string status = Get<ToolStripMenuItem>(tray, "status").Text;
            bool busy = Get<bool>(tray, "busy"); var up = Get<Updater>(tray, "updater"); var server = Get<Server>(tray, "server"); var settings = Get<Settings>(tray, "settings");
            string step = System.Text.RegularExpressions.Regex.Replace(status, @"\d+%.*", "N%");
            if (seen.Count == 0 || seen.Last() != step) seen.Add(step);
            bool ready = status == "Ready, GPU free" && !busy;
            if (wait > 0) { wait--; return; }
            if (mode == "cancel" || mode == "second")
            {
                if (phase == 0)
                {
                    if (mode == "cancel") { Check("a folder without settings opens the window, and starts nothing yet", window() != null && window().Visible && !busy && Get<Job>(tray, "job") == null && questions.Count == 0, ""); window().Close(); }
                    else Check("the second start opens no window", window() == null && hadSettings, "");
                    phase = 1;
                }
                else if (phase == 1 && !busy && status == "Not set up")
                {
                    Check("it asked before installing, and a no installs nothing", questions.Count == 1 && questions[0].StartsWith("no: Basalt is not installed") && up.Installed == null && !Directory.Exists(Path.Combine(here, "versions")), questions.FirstOrDefault());
                    Check("the defaults are on disk", Text("basalt-args.txt").Contains("--port 11434") && Text("settings.json").Contains("\"share\": false") && !File.Exists(Path.Combine(here, "api-key.txt")), "");
                    quit();
                }
            }
            else if (phase == 0)
            {
                Check("a new folder opens the settings window first", window() != null && window().Visible && !busy && questions.Count == 0, "");
                Call(window(), "Take", from); phase = 1; ok();
            }
            else if (phase == 1 && ready)
            {
                string log = Text("basalt.log"); string models = Path.Combine(from, "models");
                Check("after OK: the firewall was asked about (no), Basalt installed (yes), the model not downloaded", questions.Count == 2 && questions[0].StartsWith("no: Windows Firewall does not let other devices reach port 18765") && questions[1].StartsWith("yes: Basalt is not installed")
                    && up.Installed == "v9.8.0" && !Directory.Exists(Path.Combine(here, "models")), string.Join(" > ", seen));
                Check("Basalt runs with the copied settings and the other folder's model", log.Contains("serve " + Path.Combine(models, "pack.basalt") + " --host 0.0.0.0 --api-key-file " + Path.Combine(here, "api-key.txt") + " --alias test --port 18765 --max-context 4096 --lazy --ple-io ram")
                    && settings.ModelFolder == models && !settings.Show && Text("api-key.txt") == "testkey-not-real", log.Trim());
                foreach (string q in questions) Console.WriteLine("        " + q.Replace("\n", " "));
                served = Get<Process>(server, "process").Id; questions.Clear(); seen.Clear();
                Get<ToolStripMenuItem>(tray, "configure").PerformClick();
                using (var b = new Bitmap(window().Width, window().Height)) { window().DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(Path.Combine(here, "window-live.png"), ImageFormat.Png); }
                field("port").Text = "18767"; ((CheckBox)field("share")).Checked = false; field("idle").Text = "600";
                phase = 2; wait = 2; ok();
            }
            else if (phase == 2 && ready)
            {
                string log = Text("basalt.log");
                Check("changed in the window: asks, restarts, this PC only on the new port", questions.Count == 1 && questions[0].StartsWith("yes: Restart Basalt now") && Get<Process>(server, "process").Id != served
                    && log.Contains("--host 127.0.0.1 --alias test --port 18767 --max-context 4096 --idle-unload 600 --lazy --ple-io ram") && server.Url.Contains(":18767") && window() == null, string.Join(" > ", seen) + " | " + log.Trim());
                served = Get<Process>(server, "process").Id; questions.Clear(); seen.Clear();
                Get<ToolStripMenuItem>(tray, "configure").PerformClick(); phase = 3; wait = 5; ok();
            }
            else if (phase == 3)
            {
                Check("OK with nothing changed: no question, no restart", questions.Count == 0 && server.Running && Get<Process>(server, "process").Id == served && window() == null, "");
                Get<ToolStripMenuItem>(tray, "configure").PerformClick(); field("port").Text = "99999"; phase = 4; wait = 2; ok();
            }
            else if (phase == 4)
            {
                Check("a wrong entry: said so, window stays, nothing saved", questions.Count == 1 && questions[0].StartsWith("ok: The port is a number") && window() != null && Text("basalt-args.txt").Contains("--port 18767"), questions.FirstOrDefault());
                window().Close(); questions.Clear(); phase = 5; wait = 2;
            }
            else if (phase == 5)
            {
                Check("Cancel changes nothing", window() == null && Get<Process>(server, "process").Id == served && Text("basalt-args.txt").Contains("--port 18767"), "");
                quit();
            }
            if (clock.Elapsed.TotalSeconds > 70) { Check("finished in time", false, "phase " + phase + ", " + string.Join(" > ", seen) + ", questions " + string.Join(" / ", questions)); quit(); }
          }
          catch (Exception x) { t.Stop(); bad++; Console.WriteLine("EXCEPTION in phase " + phase + ": " + x); Console.WriteLine("questions: " + string.Join(" / ", questions)); Call(tray, "Quit"); }
        };
        t.Start(); Application.Run(tray); return bad;
    }

    static bool Fonts(SettingsWindow w, float scale) { return w.Font.Size == 12 * scale && w.Controls.Cast<Control>().All(c => c.Font.Size == 12 * scale && c.Font.Unit == GraphicsUnit.Pixel); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } }
    static void Snap(Rectangle r, string file) { using (var b = new Bitmap(r.Width, r.Height)) { using (Graphics g = Graphics.FromImage(b)) { IntPtr to = g.GetHdc(), from = GetDC(IntPtr.Zero); BitBlt(to, 0, 0, r.Width, r.Height, from, r.X, r.Y, 0x00CC0020 | 0x40000000); ReleaseDC(IntPtr.Zero, from); g.ReleaseHdc(to); } b.Save(file, ImageFormat.Png); } }

    // The window is moved from monitor to monitor, as a drag does: Windows tells it the new scale each time.
    static int Move(string folder)
    {
        var s = new Settings(folder); var server = new Server(folder, s);
        Screen[] all = Screen.AllScreens; Screen first = all.OrderByDescending(x => Native.Scale(x.Bounds)).First();
        var w = new SettingsWindow(folder, s, server, false, () => false);
        w.Location = first.WorkingArea.Location; Call(w, "Arrange", Native.Scale(first.Bounds)); w.Show(); Pump(300);
        var route = all.Where(x => x != first).Concat(new[] { first }).Concat(all.Where(x => x != first).Take(1)).ToList(); int n = 0;
        foreach (Screen to in route)
        {
            float scale = Native.Scale(to.Bounds); Rectangle a = to.WorkingArea;
            w.Location = new Point(a.X + 200, a.Y + 200); Pump(400);
            int low = w.Controls.Cast<Control>().Max(c => c.Bottom), right = w.Controls.Cast<Control>().Max(c => c.Right);
            Check("moved to " + to.DeviceName.TrimStart('\\', '.') + " at " + scale * 100 + "%: laid out for it, text too, nothing cut off, still on it",
                w.ClientSize.Width == (int)Math.Round(516 * scale) && Fonts(w, scale) && low <= w.ClientSize.Height && right <= w.ClientSize.Width && a.IntersectsWith(w.Bounds) && Screen.FromControl(w).DeviceName == to.DeviceName,
                "inside " + w.ClientSize + ", window " + w.Bounds + ", text " + w.Font.Size + ", lowest " + low + ", rightmost " + right);
            Snap(w.Bounds, Path.Combine(folder, "moved-" + (++n) + ".png"));
        }
        w.Close(); w.Dispose(); Console.WriteLine(bad + " failed"); return bad;
    }

    // The overlay as a panel and as a docked bar, on a 100% monitor and on the 200% one. The bar is moved between them.
    static int Bar(string folder)
    {
        Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "basalt-args.txt"), "--port 18799\r\n");
        Screen big = Screen.AllScreens.OrderByDescending(x => Native.Scale(x.Bounds)).First(), small = Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).First();
        Func<Screen, string, string> json = (sc, pos) => "{\"overlay\": {\"show\": true, \"position\": \"" + pos + "\", \"lines\": 2, \"monitor\": \"" + sc.DeviceName.Replace("\\", "\\\\") + "\", \"opacity\": 100}}";
        string file = Path.Combine(folder, "settings.json"); File.WriteAllText(file, json(small, "top-right"));
        var s = new Settings(folder); var server = new Server(folder, s); var o = new Overlay(server, s); o.SetStatus("Ready, GPU free", Color.LimeGreen); int n = 0;
        Action<Screen, string> go = (sc, pos) =>
        {
            System.Threading.Thread.Sleep(30); File.WriteAllText(file, json(sc, pos)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(++n)); s.Reload(); o.Reload(); Pump(1500);
            float scale = Native.Scale(sc.Bounds); bool bar = pos.StartsWith("bar");
            Size want = bar ? new Size(sc.Bounds.Width, (int)Math.Round(56 * scale)) : new Size((int)Math.Round(212 * scale), (int)Math.Round(94 * scale));
            Check(pos + " on " + sc.DeviceName.TrimStart('\\', '.') + " at " + scale * 100 + "%: has the size for that monitor and is on it", o.Size == want && sc.Bounds.Contains(o.Bounds), "is " + o.Bounds + ", wanted " + want + " in " + sc.Bounds);
            using (var all = new Bitmap(o.Width, o.Height))
            {
                o.DrawToBitmap(all, new Rectangle(0, 0, o.Width, o.Height)); int lit = 0, wide = Math.Min(o.Width, (int)(700 * scale));
                for (int yy = 0; yy < all.Height; yy += 2) for (int xx = 0; xx < all.Width; xx += 2) { Color c = all.GetPixel(xx, yy); if (c.R + c.G + c.B > 300) lit++; }
                Check("        and its text is drawn", lit > 40 * scale * scale, lit + " bright points");
                using (var part = all.Clone(new Rectangle(0, 0, wide, o.Height), all.PixelFormat)) part.Save(Path.Combine(folder, "overlay-" + n + "-" + pos + ".png"), ImageFormat.Png);
            }
        };
        go(small, "top-right"); go(big, "top-right"); go(small, "bar-top"); go(big, "bar-top"); go(small, "bar-top"); go(small, "bottom-left");
        o.Close(); Pump(300); Console.WriteLine(bad + " failed"); return bad;
    }

    // The tray menu, opened on each monitor.
    static int Menu(string folder)
    {
        Updater.Releases = "http://127.0.0.1:9/"; here = folder.TrimEnd('\\') + "\\";
        var tray = new Tray(here); Pump(300); var menu = Get<NotifyIcon>(tray, "icon").ContextMenuStrip; int n = 0;
        foreach (Screen screen in Screen.AllScreens)
        {
            Rectangle a = screen.WorkingArea; float scale = Native.Scale(screen.Bounds);
            menu.Show(new Point(a.X + a.Width / 2, a.Y + a.Height / 2)); Pump(500);
            Console.WriteLine("menu on monitor " + (++n) + " at " + scale * 100 + "%: " + menu.Bounds + ", font " + menu.Font.Size + menu.Font.Unit + ", items " + string.Join(" ", menu.Items.Cast<ToolStripItem>().Select(i => i.Height).Distinct()) + ", dpi " + menu.DeviceDpi);
            Snap(menu.Bounds, Path.Combine(folder, "menu-" + n + ".png")); menu.Close(); Pump(200);
        }
        if (Environment.GetEnvironmentVariable("LIVE") != null)
        {
            // the settings file is edited while the tray runs
            File.WriteAllText(Path.Combine(folder, "settings.json"), File.ReadAllText(Path.Combine(folder, "settings.json")).Replace("\"language\": \"en\"", "\"language\": \"el\"").Replace("\"theme\": \"light\"", "\"theme\": \"dark\""));
            Pump(4500); Screen two = Screen.AllScreens[1]; Rectangle a2 = two.WorkingArea;
            Console.WriteLine("after the edit: colour mode " + Application.ColorMode + ", status \"" + Get<ToolStripMenuItem>(tray, "status").Text + "\", tooltip \"" + Get<NotifyIcon>(tray, "icon").Text + "\"");
            menu.Show(new Point(a2.X + a2.Width / 2, a2.Y + a2.Height / 2)); Pump(500); Snap(menu.Bounds, Path.Combine(folder, "menu-live.png"));
            var over = (ToolStripMenuItem)menu.Items.Cast<ToolStripItem>().First(i => i is ToolStripMenuItem m && m.HasDropDown || i.Text == Lang.T("Overlay")); over.ShowDropDown(); Pump(500);
            Console.WriteLine("overlay menu: " + string.Join(" | ", over.DropDownItems.Cast<ToolStripItem>().Select(i => i.Text)));
            Snap(Rectangle.Union(menu.Bounds, over.DropDown.Bounds), Path.Combine(folder, "menu-live-overlay.png")); menu.Close(); Pump(200);
            Cursor.Position = new Point(a2.X + 300, a2.Y + 300); Call(tray, "ShowSettings", false); Pump(1200); var win = Get<SettingsWindow>(tray, "window");
            Snap(win.Bounds, Path.Combine(folder, "window-live.png")); win.Close(); Pump(300);
        }
        Call(tray, "Quit"); return 0;
    }

    // The window alone, shown on each monitor at that monitor's scale.
    static int Look(string folder)
    {
        var s = new Settings(folder); var server = new Server(folder, s); int n = 0;
        foreach (Screen screen in Screen.AllScreens)
        {
            var w = new SettingsWindow(folder, s, server, n == 0, () => false);
            float scale = Native.Scale(screen.Bounds);
            Console.WriteLine("monitor " + screen.DeviceName + " " + screen.Bounds + " scale " + scale); w.Location = screen.WorkingArea.Location; Call(w, "Arrange", scale); Console.WriteLine("arranged");
            w.Show(); Console.WriteLine("shown"); Application.DoEvents(); System.Threading.Thread.Sleep(150); Application.DoEvents(); Console.WriteLine("pumped");
            var want = new Size((int)Math.Round(516 * scale), 0); Rectangle a = screen.WorkingArea;
            Check("monitor " + (++n) + " at " + scale * 100 + "%: inside is as laid out, window is on it and centred", w.ClientSize.Width == want.Width && a.Contains(w.Bounds) && Math.Abs(w.Left - a.Left - (a.Right - w.Right)) <= 1, "inside " + w.ClientSize + ", window " + w.Bounds + ", monitor " + a);
            int low = w.Controls.Cast<Control>().Max(c => c.Bottom), right = w.Controls.Cast<Control>().Max(c => c.Right);
            Check("        nothing is cut off", low <= w.ClientSize.Height && right <= w.ClientSize.Width, "lowest " + low + " of " + w.ClientSize.Height + ", rightmost " + right + " of " + w.ClientSize.Width);
            Check("        text has this monitor's size", Fonts(w, scale), "window " + w.Font.Size + ", fields " + string.Join(" ", w.Controls.Cast<Control>().Select(c => c.Font.Size).Distinct()));
            using (var b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(Path.Combine(folder, "window-" + n + ".png"), ImageFormat.Png); }
            if (Environment.GetEnvironmentVariable("THEME") != null) { w.Activate(); Application.DoEvents(); System.Threading.Thread.Sleep(400); Application.DoEvents(); Snap(w.Bounds, Path.Combine(folder, "screen-" + n + ".png")); }
            w.Close(); w.Dispose();
        }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
