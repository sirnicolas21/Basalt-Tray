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
        string th = Environment.GetEnvironmentVariable("THEME"); if (th != null) Shell.Look(th);
        if (Environment.GetEnvironmentVariable("LANGUAGE") != null) Lang.Use(Environment.GetEnvironmentVariable("LANGUAGE"));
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
        Func<string, object> field = n => Get<object>(window(), n);
        Action ok = () => Wpf.Click(Get<System.Windows.Controls.Button>(window(), "ok"));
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
            string status = Get<Ui.Entry>(tray, "status").Text;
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
                Get<Ui.Entry>(tray, "configure").Perform();
                
                Wpf.Type(field("port"), "18767"); ((System.Windows.Controls.CheckBox)field("share")).IsChecked = false; Wpf.Type(field("idle"), "600");
                phase = 2; wait = 2; ok();
            }
            else if (phase == 2 && ready)
            {
                string log = Text("basalt.log");
                Check("changed in the window: asks, restarts, this PC only on the new port", questions.Count == 1 && questions[0].StartsWith("yes: Restart Basalt now") && Get<Process>(server, "process").Id != served
                    && log.Contains("--host 127.0.0.1 --alias test --port 18767 --max-context 4096 --idle-unload 600 --lazy --ple-io ram") && server.Url.Contains(":18767") && window() == null, string.Join(" > ", seen) + " | " + log.Trim());
                served = Get<Process>(server, "process").Id; questions.Clear(); seen.Clear();
                Get<Ui.Entry>(tray, "configure").Perform(); phase = 3; wait = 5; ok();
            }
            else if (phase == 3)
            {
                Check("OK with nothing changed: no question, no restart", questions.Count == 0 && server.Running && Get<Process>(server, "process").Id == served && window() == null, "");
                Get<Ui.Entry>(tray, "configure").Perform(); Wpf.Type(field("port"), "99999"); phase = 4; wait = 2; ok();
            }
            else if (phase == 4)
            {
                Check("a wrong entry: said so, window stays, nothing saved", questions.Count == 0 && window() != null && Wpf.Text(field("trouble")).StartsWith("The port is a number") && Text("basalt-args.txt").Contains("--port 18767"), window() == null ? "" : Wpf.Text(field("trouble")));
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

    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } }
    static void Snap(Rectangle r, string file) { using (var b = new Bitmap(r.Width, r.Height)) { using (Graphics g = Graphics.FromImage(b)) { IntPtr to = g.GetHdc(), from = GetDC(IntPtr.Zero); BitBlt(to, 0, 0, r.Width, r.Height, from, r.X, r.Y, 0x00CC0020 | 0x40000000); ReleaseDC(IntPtr.Zero, from); g.ReleaseHdc(to); } b.Save(file, ImageFormat.Png); } }

    // The window is moved from monitor to monitor, as a drag does: Windows tells it the new scale each time.
    static int Move(string folder)
    {
        var s = new Settings(folder); var server = new Server(folder, s);
        Screen[] all = Screen.AllScreens; Screen first = all.OrderByDescending(x => Native.Scale(x.Bounds)).First();
        Cursor.Position = new Point(first.Bounds.X + 300, first.Bounds.Y + 300); var w = new SettingsWindow(folder, s, server, false, () => false); w.Show(); Pump(300);
        var route = all.Where(x => x != first).Concat(new[] { first }).Concat(all.Where(x => x != first).Take(1)).ToList(); int n = 0;
        foreach (Screen to in route)
        {
            float scale = Native.Scale(to.Bounds); Rectangle a = to.WorkingArea; Wpf.Move(w, a.X + 200, a.Y + 200); Pump(400);
            Check("moved to " + to.DeviceName.TrimStart('\\', '.') + " at " + scale * 100 + "%: laid out for it, nothing cut off, still on it", Wpf.Fits(w, scale) && Wpf.Tight(w) == "" && a.IntersectsWith(Wpf.Bounds(w)), Wpf.Bounds(w) + " " + Wpf.Tight(w));
            Wpf.Save(w, Path.Combine(folder, "moved-" + (++n) + ".png"));
        }
        w.Close(); Console.WriteLine(bad + " failed"); return bad;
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
            Check(pos + " on " + sc.DeviceName.TrimStart('\\', '.') + " at " + scale * 100 + "%: has the size for that monitor and is on it", o.Bounds.Size == want && sc.Bounds.Contains(o.Bounds), "is " + o.Bounds + ", wanted " + want + " in " + sc.Bounds);
            Snap(new Rectangle(o.Bounds.X, o.Bounds.Y, Math.Min(o.Bounds.Width, (int)(700 * scale)), o.Bounds.Height), Path.Combine(folder, "overlay-" + n + "-" + pos + "-screen.png"));
            using (Bitmap all = Wpf.Picture(o))
            {
                int lit = 0, wide = Math.Min(all.Width, (int)(700 * scale));
                for (int yy = 0; yy < all.Height; yy += 2) for (int xx = 0; xx < all.Width; xx += 2) { Color c = all.GetPixel(xx, yy); if (c.R + c.G + c.B > 300) lit++; }
                Check("        and its text is drawn", lit > 40 * scale * scale, lit + " bright points");
                using (var part = all.Clone(new Rectangle(0, 0, wide, all.Height), all.PixelFormat)) part.Save(Path.Combine(folder, "overlay-" + n + "-" + pos + ".png"), ImageFormat.Png);
            }
        };
        go(small, "top-right"); go(big, "top-right"); go(small, "bar-top"); go(big, "bar-top"); go(small, "bar-top"); go(small, "bottom-left");
        o.Close(); Pump(300); Console.WriteLine(bad + " failed"); return bad;
    }

    // The tray menu, opened on each monitor.
    static int Menu(string folder)
    {
        Updater.Releases = "http://127.0.0.1:9/"; here = folder.TrimEnd('\\') + "\\";
        var tray = new Tray(here); Pump(300); var menu = Get<Ui.TrayMenu>(tray, "menu"); int n = 0;
        foreach (Screen screen in Screen.AllScreens)
        {
            Rectangle a = screen.WorkingArea; float scale = Native.Scale(screen.Bounds);
            foreach (Point at in new[] { new Point(a.X + a.Width / 2, a.Y + a.Height / 2), new Point(a.Right - 4, a.Bottom - 4) })
            {
                menu.Open(at); Pump(700); Rectangle b = Wpf.Bounds(menu);
                Check("menu on monitor " + (++n) + " at " + scale * 100 + "%: open, on that monitor and in its scale", menu.IsOpen && screen.Bounds.Contains(new Rectangle(b.X + b.Width / 2, b.Y + b.Height / 2, 1, 1)) && Math.Abs(System.Windows.Media.VisualTreeHelper.GetDpi(menu).DpiScaleX - scale) < .01, b + " in " + screen.Bounds + ", scale " + System.Windows.Media.VisualTreeHelper.GetDpi(menu).DpiScaleX);
                var over = menu.Items.OfType<Ui.Entry>().First(i => i.HasItems); over.IsSubmenuOpen = true; Pump(500); Rectangle b2 = Wpf.Bounds(over);
                Check("        and so is the overlay's part of it", !b2.IsEmpty && screen.Bounds.Contains(b2), b2);
                Snap(Rectangle.Intersect(screen.Bounds, Rectangle.Union(b, b2)), Path.Combine(folder, "menu-" + n + ".png")); menu.IsOpen = false; Pump(300);
            }
        }
        if (Environment.GetEnvironmentVariable("LIVE") != null)
        {
            // the settings file is edited while the tray runs
            File.WriteAllText(Path.Combine(folder, "settings.json"), File.ReadAllText(Path.Combine(folder, "settings.json")).Replace("\"language\": \"en\"", "\"language\": \"el\"").Replace("\"theme\": \"light\"", "\"theme\": \"dark\""));
            Pump(4500); Screen two = Screen.AllScreens[1]; Rectangle a2 = two.WorkingArea;
            Console.WriteLine("after the edit: dark " + Shell.Dark + ", status \"" + Get<Ui.Entry>(tray, "status").Text + "\", tooltip \"" + Get<NotifyIcon>(tray, "icon").Text + "\"");
            menu.Open(new Point(a2.X + a2.Width / 2, a2.Y + a2.Height / 2)); Pump(700); var part = menu.Items.OfType<Ui.Entry>().First(i => i.HasItems); part.IsSubmenuOpen = true; Pump(500);
            Console.WriteLine("overlay menu: " + string.Join(" | ", part.Items.OfType<Ui.Entry>().Select(i => i.Text)));
            Snap(Rectangle.Union(Wpf.Bounds(menu), Wpf.Bounds(part)), Path.Combine(folder, "menu-live.png")); menu.IsOpen = false; Pump(300);
            Cursor.Position = new Point(a2.X + 300, a2.Y + 300); Call(tray, "ShowSettings", false); Pump(1200); var win = Get<SettingsWindow>(tray, "window");
            Wpf.Save(win, Path.Combine(folder, "window-live.png")); win.Close(); Pump(300);
        }
        Call(tray, "Quit"); return 0;
    }

    // The window alone, shown on each monitor at that monitor's scale.
    static int Look(string folder)
    {
        var s = new Settings(folder); var server = new Server(folder, s); int n = 0;
        foreach (Screen screen in Screen.AllScreens)
        {
            Cursor.Position = new Point(screen.Bounds.X + 300, screen.Bounds.Y + 300); float scale = Native.Scale(screen.Bounds); Rectangle a = screen.WorkingArea;
            var w = new SettingsWindow(folder, s, server, n == 0, () => false); w.Show(); Pump(300); Rectangle at = Wpf.Bounds(w);
            Check("monitor " + (++n) + " at " + scale * 100 + "%: the window is on it, centred and in its scale", a.Contains(at) && Math.Abs(at.Left - a.Left - (a.Right - at.Right)) <= 2 && Wpf.Fits(w, scale), at + " in " + a);
            Check("        nothing is cut off", Wpf.Tight(w) == "", Wpf.Tight(w)); Wpf.Save(w, Path.Combine(folder, "window-" + n + ".png")); w.Close();
        }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
