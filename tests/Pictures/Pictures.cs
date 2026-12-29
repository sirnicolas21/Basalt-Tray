using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms;
class Fake : Service
{
    public Fake(string root) : base(root) { }
    public override bool Here { get { return true; } }
    protected override int State { get { return 4; } }
    public override string Start() { return null; }
    public override void Stop() { }
    public override string LastLine { get { return ""; } }
}
static class P
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out RECT r, int size);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int rop);
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, F).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, F).SetValue(o, v); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } }
    static bool Wait(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); if (done()) return true; System.Threading.Thread.Sleep(15); } return done(); }
    static string outDir; static Form back; static Screen small; static int bad;
    static void Snap(Rectangle r, string name)
    {
        using (var b = new Bitmap(r.Width, r.Height))
        {
            using (Graphics g = Graphics.FromImage(b)) { IntPtr to = g.GetHdc(), from = GetDC(IntPtr.Zero); BitBlt(to, 0, 0, r.Width, r.Height, from, r.X, r.Y, 0x00CC0020); g.ReleaseHdc(to); ReleaseDC(IntPtr.Zero, from); }
            b.Save(Path.Combine(outDir, name), ImageFormat.Png);
        }
        Console.WriteLine(name + " " + r.Width + "x" + r.Height);
    }
    // The window as Windows draws it, without the unseen border it is resized by, and a little of the backdrop around it.
    static void Shot(Form w, string name) { Shot(w.Handle, () => { w.TopMost = true; w.Activate(); w.BringToFront(); }, name); }
    static void Shot(Ui.Pane w, string name) { Rectangle r = Wpf.Bounds(w); Wpf.Move(w, small.WorkingArea.X + (small.WorkingArea.Width - r.Width) / 2, small.WorkingArea.Y + 200); Pump(300); Shot(w.Handle, () => { w.Topmost = false; w.Topmost = true; w.Activate(); }, name); }
    static void Shot(IntPtr handle, Action front, string name)
    {
        for (int go = 1; ; go++)
        {
            RECT r; DwmGetWindowAttribute(handle, 9, out r, 16);
            var at = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            back.Bounds = Rectangle.Inflate(at, 30, 30); back.TopMost = false; back.TopMost = true; back.BringToFront(); Pump(300);
            front(); Pump(700);
            Rectangle all = Rectangle.Inflate(at, 14, 14);
            if (Clean(all)) { Snap(all, name); return; }
            if (go == 5) { Console.WriteLine("Another window lies over " + name + ", so that picture was not taken."); Environment.Exit(4); }
        }
    }

    // Only the backdrop around the window. Its shadow makes that darker, never lighter: what is lighter is someone's screen.
    static bool Clean(Rectangle all)
    {
        using (var b = new Bitmap(all.Width, all.Height))
        {
            using (var g = Graphics.FromImage(b)) g.CopyFromScreen(all.Location, Point.Empty, all.Size);
            for (int x = 0; x < b.Width; x++)
                for (int y = 0; y < b.Height; y++)
                {
                    if (x >= 10 && x < b.Width - 10 && y >= 10 && y < b.Height - 10) continue;
                    Color c = b.GetPixel(x, y);
                    if (c.R > 25 || c.G > 27 || c.B > 31) return false;
                }
        }
        return true;
    }

    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);

    // Waits until the Basalt on the given port has its model loaded, then takes pictures of the tray's bar for a while.
    static int Watch(string port, string exe, int minutes)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Process tray = Process.GetProcessesByName("BasaltTray").FirstOrDefault(p => { try { return string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase); } catch { return false; } });
        if (tray == null) { Console.WriteLine("no tray"); return 1; }
        var bars = new List<IntPtr>();
        EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid); RECT r; if (pid == tray.Id && IsWindowVisible(h) && GetWindowRect(h, out r) && r.R - r.L > 600 && r.B - r.T < 300 && r.B - r.T > 20) bars.Add(h); return true; }, IntPtr.Zero);
        if (bars.Count == 0) { Console.WriteLine("the tray shows no bar"); return 1; }
        RECT b; GetWindowRect(bars[0], out b); Rectangle area = Rectangle.FromLTRB(b.L, b.T, b.R, b.B); Console.WriteLine("bar at " + area);
        var clock = Stopwatch.StartNew(); int shots = 0;
        using (var web = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(4) })
            while (clock.Elapsed.TotalMinutes < minutes && shots < 16)
            {
                string health = ""; try { health = web.GetStringAsync("http://127.0.0.1:" + port + "/health").GetAwaiter().GetResult(); } catch (Exception) { }
                if (!System.Text.RegularExpressions.Regex.IsMatch(health, "\"loaded\":\\s*true")) { System.Threading.Thread.Sleep(2000); continue; }
                shots++;
                Snap(area, "bar-screen-" + shots.ToString("00") + ".png");
                using (var bmp = new Bitmap(area.Width, area.Height))
                {
                    using (Graphics g = Graphics.FromImage(bmp)) { IntPtr dc = g.GetHdc(); PrintWindow(bars[0], dc, 2); g.ReleaseHdc(dc); }
                    bmp.Save(Path.Combine(outDir, "bar-window-" + shots.ToString("00") + ".png"), ImageFormat.Png);
                }
                System.Threading.Thread.Sleep(2500);
            }
        Console.WriteLine(shots + " pictures"); return 0;
    }

    [STAThread] static int Main(string[] a)
    {
        if (a[0] == "watch") { outDir = a[3]; return Watch(a[1], a[2], int.Parse(a[4])); }
        string demo = a[0].TrimEnd('\\') + "\\", menuRoot = a[1].TrimEnd('\\') + "\\", ov = a[2].TrimEnd('\\') + "\\"; outDir = a[3];
        Lang.Use("en"); Shell.Look("dark");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(120000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Updater.Releases = "http://127.0.0.1:9/";
        small = Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).ThenBy(x => x.Bounds.X).Last(x => Native.Scale(x.Bounds) == Screen.AllScreens.Min(y => Native.Scale(y.Bounds)));
        Console.WriteLine("on " + small.DeviceName + " " + small.Bounds);

        if (a.Length > 4 && a[4] == "sample")
        {
        // ---- the overlay, with a stand-in server that has figures ----
        Func<string, int, string> json = (pos, lines) => "{\"language\": \"en\", \"overlay\": {\"show\": true, \"position\": \"" + pos + "\", \"lines\": " + lines + ", \"monitor\": \"" + small.DeviceName.Replace("\\", "\\\\") + "\", \"opacity\": 100}}";
        string file = ov + "settings.json"; File.WriteAllText(file, json("bar-bottom", 2));
        var s = new Settings(ov); var server = new Server(ov, s, new Fake(ov)); var o = new Overlay(server, s); o.SetStatus(Lang.T("Ready, model on GPU"), Color.FromArgb(60, 190, 90)); int n = 0;
        Action<string, int, string> bar = (pos, lines, name) =>
        {
            File.WriteAllText(file, json(pos, lines)); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(++n)); s.Reload(); o.Reload(); Pump(7000);
            using (Bitmap all = Wpf.Picture(o)) { all.Save(Path.Combine(outDir, name), ImageFormat.Png); Console.WriteLine(name + " " + all.Width + "x" + all.Height); }
        };
        { bar("bar-bottom", 2, "overlay-bar.png"); bar("bar-bottom", 1, "overlay-bar-one-line.png"); bar("top-right", 2, "overlay-panel.png"); }
        o.Close(); Pump(300);

        }

        // ---- the windows, in front of a plain backdrop ----
        back = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(small.WorkingArea.X, small.WorkingArea.Y, 10, 10), BackColor = Color.FromArgb(22, 24, 28), ShowInTaskbar = false, TopMost = true };
        back.Show(); Pump(200);
        if (!(a.Length > 4 && a[4] == "menu"))
        {
        var ds = Settings.Peek(demo); var dserver = new Server(demo, ds);
        var sw = new SettingsWindow(demo, ds, dserver, false, () => false); ((System.Windows.Controls.TextBlock)sw.FindName("here")).Text = @"D:\basalt"; sw.Show(); Pump(2500); Shot(sw, "settings.png"); sw.Close();       // not the folder of this PC's user
        foreach (string lang in new[] { "en", "el" })
        {
            Lang.Use(lang);
            var mw = new ModelsWindow(demo, ds); mw.Show(); var list = Get<System.Windows.Controls.ListBox>(mw, "list"); Func<object, string, string> of = (x, what) => x.GetType().GetProperty(what).GetValue(x) as string;
            Wait(() => list.Items.Cast<object>().Count(i => of(i, "Room") != "") >= list.Items.Count - 1, 10000); Pump(500);
            // A download as it looks while it runs: of the second file of the model in use.
            object row = list.Items.Cast<object>().First(i => of(i, "File") == "Qwen4-35B-A3B-MXFP8.basalt");
            list.SelectedItem = row; mw.Busy = () => true; Pump(100); Set(mw, "active", row);
            mw.Status(Lang.T("Model {0}%, {1} of {2} GB", 41, "23.6", "57.6")); mw.Amount(23600L << 20, 57600L << 20, true); System.Threading.Thread.Sleep(1300); mw.Amount((23600L << 20) + (118L << 20), 57600L << 20, true); Pump(3500);
            list.ScrollIntoView(row); Pump(200);
            Shot(mw, lang == "en" ? "models.png" : "models-greek.png"); mw.Close();
        }
        // Quick ask with the Terminal bot. Its conversation is written here as an answer would write it, since no model answers
        // in this run. The shell is a real PowerShell, which reads no profile and keeps nothing of what is typed, in a folder
        // that is made for it and removed again, without anyone's name in its path.
        string place = Path.Combine(Environment.GetEnvironmentVariable("PUBLIC"), "demo");
        if (Directory.Exists(place)) { bad = 1; Console.WriteLine("There is a folder " + place + " already, perhaps of a run that was cut off. So the picture of the Terminal bot was not taken."); }
        else
        {
            Lang.Use("en"); Directory.CreateDirectory(place);
            Func<string, string, string> line = TermSession.Line; string last = TermSession.Last; double widest = AskWindow.Widest;
            TermSession.Line = (shell, nonce) => TermSession.Command(shell, nonce).Replace("\" -NoLogo ", "\" -NoLogo -NoProfile ").Replace(" -Command \"", " -Command \"Set-PSReadLineOption -HistorySaveStyle SaveNothing -HistorySavePath 'C:\\nope-nope\\history.txt'; "); TermSession.Last = place; AskWindow.Widest = 1232;
            // With a memory and a search server, so that their ticks show. Nobody listens there, and nothing is asked of them.
            var ts = new Settings(ov) { TermWidth = 540, TermHeight = 352, Memory = new Settings.Remote("Hindsight", "http://127.0.0.1:9", ""), Search = "http://127.0.0.1:9" }; var tserver = new Server(ov, ts, new Fake(ov)); var aw = new AskWindow(ts, tserver, ts.Bots.First(b => b.Kind == Settings.Terminal), "", IntPtr.Zero);
            try
            {
                aw.Show(); Func<TermScreen> screen = () => Get<TermScreen>(aw, "screen");
                Console.WriteLine("terminal: " + Wait(() => Get<bool>(aw, "live") && screen() != null && screen().AtPrompt && screen().Empty, 20000));
                Type round = typeof(AskWindow).GetNestedType("Round", BindingFlags.NonPublic), turn = typeof(AskWindow).GetNestedType("Turn", BindingFlags.NonPublic);
                // A question, its answer, and a command of that: put in the terminal as the card's link does, and run by the Enter that the user presses after reading it.
                Action<string, string, string> talk = (asked, said, runs) =>
                {
                    object r = Activator.CreateInstance(round), from = Activator.CreateInstance(turn);
                    turn.GetField("Role").SetValue(from, "assistant"); turn.GetField("Sent").SetValue(from, said); turn.GetField("Kept").SetValue(from, said); Get<System.Collections.IList>(aw, "turns").Add(from);
                    Call(aw, "Speaks", (object)null); Call(aw, "Part", "Asked", asked); Call(aw, "Speaks", "qwen4:35b-a3b"); round.GetField("Shown").SetValue(r, Call(aw, "Part", "Answered", said)); Set(aw, "last", said); Call(aw, "Cards", r, said); Call(aw, "Say", ""); Call(aw, "Ready");
                    long before = screen().Prompts; Wait(() => (bool)Call(aw, "Waits"), 5000); Call(aw, "Hand", runs, from); Wait(() => !screen().Empty, 5000); Call(aw, "Write", "\r");
                    Console.WriteLine("command: " + Wait(() => screen().Prompts > before && screen().Block() != null && screen().AtPrompt && screen().Empty, 10000)); Pump(600);
                };
                talk("create 5 empty text files in a new folder temp2", "```\n1..5 | ForEach-Object { New-Item temp2\\test$_.txt -Force }\n```\n`-Force` creates the folder as well.", "1..5 | ForEach-Object { New-Item temp2\\test$_.txt -Force }");
                talk("delete those files and the folder we created", "```\nRemove-Item -Path temp2 -Recurse\n```\nThis deletes the `temp2` folder and all five files inside it. It will not ask for confirmation. To see what would be deleted first, run:\n```\nGet-ChildItem -Path temp2 -Recurse\n```", "Get-ChildItem -Path temp2 -Recurse");
                // Taken where the most pixels are, as the README shows so wide a window smaller than it is.
                Rectangle wide = Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).Last().WorkingArea, now = Wpf.Bounds(aw); Wpf.Move(aw, wide.X + (wide.Width - now.Width) / 2, wide.Y + 200); Pump(1500); Wpf.Frameless(aw, Path.Combine(outDir, "terminal-bot.png"));
            }
            finally
            {
                aw.Close(); Pump(300); TermSession.Line = line; TermSession.Last = last; AskWindow.Widest = widest;
                if (!Wait(() => { try { Directory.Delete(place, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } return !Directory.Exists(place); }, 5000)) { bad = 1; Console.WriteLine("The folder " + place + " could not be removed."); }
            }
        }
        }
        Lang.Use("en");

        // ---- the tray menu, of a tray that runs a stand-in Basalt ----
        Renewal.Able = true; Renewal.Releases = "http://127.0.0.1:9/";      // the menu of a release
        var tray = new Tray(menuRoot); var status = Get<Ui.Entry>(tray, "status");
        Console.WriteLine("ready: " + Wait(() => status.Text == "Ready, GPU free", 15000) + " (" + status.Text + ")");
        var menu = Get<Ui.TrayMenu>(tray, "menu"); Rectangle w = small.WorkingArea;
        menu.Open(new Point(w.X + w.Width / 2, w.Y + w.Height / 3)); Pump(900);
        // Drawn by itself: a picture of the screen would have what else is there around it.
        using (Bitmap b = Wpf.Picture(menu, 1)) { b.Save(Path.Combine(outDir, "tray-menu.png"), ImageFormat.Png); Console.WriteLine("tray-menu.png " + b.Width + "x" + b.Height); } menu.IsOpen = false; Pump(200);
        // The About window of that tray, where the check for updates is. As in a release that is up to date.
        Set(tray, "looked", true); Get<Ui.Entry>(tray, "about").Perform(); Pump(2600); var about = Get<AboutWindow>(tray, "aboutWindow"); Shot(about, "about.png"); about.Close(); Pump(200);
        // The entry opens Quick ask, a second time the same bot's window anew, and Exit closes it.
        var item = Get<Ui.Entry>(tray, "askItem"); Console.WriteLine("entry: " + item.Text + " | " + item.InputGestureText);
        Func<int> open = () => Shell.Open<AskWindow>().Count();
        item.Perform(); bool first = Wait(() => open() == 1, 2000); Pump(400); item.Perform(); Pump(400);
        Console.WriteLine("opens: " + first + ", windows after a second click: " + open());
        back.Close(); Call(tray, "Quit"); Pump(600); Console.WriteLine("windows after Exit: " + open());
        return bad;
    }
}
