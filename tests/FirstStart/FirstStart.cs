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
        if (a[0] == "look" || a[0] == "move" || a[0] == "menu" || a[0] == "overlay" || a[0] == "away" || a[0] == "arrive" || a[0] == "remote" || a[0] == "leave") new System.Threading.Thread(() => { System.Threading.Thread.Sleep(a[0] == "away" || a[0] == "leave" ? 50000 : 20000);
            Console.WriteLine("STUCK");
            Environment.Exit(3); }) { IsBackground = true }.Start();
        if (a[0] == "look") return Look(a[1]); if (a[0] == "move") return Move(a[1]); if (a[0] == "menu") return Menu(a[1]); if (a[0] == "overlay") return Bar(a[1]);
        if (a[0] == "remote") return Remote(a[1], a[2]); if (a[0] == "away") return Away(a[2]); if (a[0] == "leave") return Leave(a[2]); if (a[0] == "arrive") return Arrive(a[2]);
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
            Answer.Questions(q => mode != "second" && q.StartsWith("What should BasaltTray do on this PC?") || mode == "first" && (q.Contains("and install it here?") || q.StartsWith("Restart Basalt now")), (q, y) => questions.Add((y ? "yes: " : "no: ") + q));
            string status = Get<Ui.Entry>(tray, "status").Text;
            bool busy = Get<bool>(tray, "busy"); var up = Get<Updater>(tray, "updater"); var server = Get<Server>(tray, "server"); var settings = Get<Settings>(tray, "settings");
            string step = System.Text.RegularExpressions.Regex.Replace(status, @"\d+%.*", "N%");
            if (seen.Count == 0 || seen.Last() != step) seen.Add(step);
            bool ready = status == "Ready, GPU free" && !busy;
            if (wait > 0) { wait--; return; }
            if (mode == "cancel" || mode == "second")
            {
                if (phase == 0 && questions.Count > 0 && (window() != null || mode == "second"))
                {
                    if (mode == "cancel") { Check("run Basalt here: the settings window opens, and starts nothing yet", window().Visible && !busy && Get<Job>(tray, "job") == null && questions.Count == 1, ""); window().Close(); }
                    else Check("the second start asks again, as nothing is here yet, and a no opens no window", window() == null && hadSettings && questions[0].StartsWith("no: What should BasaltTray do on this PC?"), questions[0]);
                    phase = 1; wait = 5;
                }
                else if (phase == 1)
                {
                    Check("nothing is asked after that, and nothing installed", questions.Count == 1 && !busy && status == "Not set up" && window() == null && up.Installed == null && !Directory.Exists(Path.Combine(here, "versions")), status + " | " + string.Join(" / ", questions));
                    Check("the defaults are on disk", Text("basalt-args.txt").Contains("--port 11434") && Text("settings.json").Contains("\"share\": false") && !File.Exists(Path.Combine(here, "api-key.txt")), "");
                    quit();
                }
            }
            else if (phase == 0)
            {
                if (window() == null && clock.Elapsed.TotalSeconds < 10) return;
                Check("a new folder: asked what it is for, then the settings window", window() != null && window().Visible && !busy && questions.Count == 1 && questions[0].StartsWith("yes: What should BasaltTray do on this PC?"), questions.FirstOrDefault()); questions.Clear();
                Call(window(), "Take", from); phase = 1; ok();
            }
            else if (phase == 1 && ready)
            {
                string log = Text("logs\\basalt.log"); string models = Path.Combine(from, "models");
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
                string log = Text("logs\\basalt.log");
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

    // A PC that only follows another one. At the second start in the same folder nothing is asked.
    static int Remote(string url, string folder)
    {
        here = folder.TrimEnd('\\') + "\\"; bool again = File.Exists(Path.Combine(here, "settings.json")); var tray = new Tray(here); int phase = again ? 2 : 0; var clock = Stopwatch.StartNew(); bool asked = false;
        var t = new Timer { Interval = 200 }; Func<string> status = () => Get<Ui.Entry>(tray, "status").Text; var server = Get<Server>(tray, "server"); var settings = Get<Settings>(tray, "settings");
        t.Tick += (s, e) =>
        {
            if (clock.Elapsed.TotalSeconds > 15) { Console.WriteLine("FAIL  finished in time  [phase " + phase + ", " + status() + "]"); Environment.Exit(4); }
            var q = Shell.Open<Question>().FirstOrDefault(x => x.IsVisible); var d = Shell.Open<ServerDialog>().FirstOrDefault(x => x.IsVisible); asked |= q != null;
            if (phase == 0 && q != null)
            {
                Func<string, System.Windows.Controls.Button> button = n => (System.Windows.Controls.Button)q.FindName(n);
                Check("a new folder: asked what it is for, with three answers", q.Words.StartsWith("What should BasaltTray do on this PC?") && q.Words.Contains(here.TrimEnd('\\')) && (string)button("yes").Content == "Run Basalt here" && (string)button("third").Content == "Follow another PC" && (string)button("no").Content == "Not now" && status() == "Not set up", q.Words);
                Wpf.Save(q, Path.Combine(folder, "welcome.png")); phase = 1; Wpf.Click(button("third"));
            }
            else if (phase == 1 && d != null)
            {
                Check("follow another PC: its address is asked for at once, and no settings of a Basalt here", Get<object>(tray, "window") == null && Get<ServersWindow>(tray, "others") != null, "");
                Wpf.Type(Get<object>(d, "address"), url.Substring(7)); Wpf.Type(Get<object>(d, "name"), "Far"); Get<Ui.Secret>(d, "key").Text = "key-r"; phase = 2; Wpf.Click(Get<System.Windows.Controls.Button>(d, "ok"));
            }
            else if (phase == 2 && server.Remote && status().StartsWith("Ready"))
            {
                t.Stop(); Pump(2500); var w = Get<ServersWindow>(tray, "others");
                Check(again ? "the second start follows it without a question" : "it is followed as soon as it was given", server.Far.Name == "Far" && Settings.Peek(here).Following == url && !busyIn(tray) && asked == !again, status());
                if (!again) { var card = Get<System.Collections.ObjectModel.ObservableCollection<ServerCard>>(w, "cards"); Check("        the window shows it, and that this PC has no Basalt", card[1].Followed && card[1].Speed != "\u2013" && card[0].State == "Not set up" && !card[0].Followed, card[0].State + ", " + card[1]); Wpf.Save(w, Path.Combine(folder, "servers.png")); }
                Check("        and nothing was installed", !Directory.Exists(Path.Combine(here, "versions")) && !Directory.Exists(Path.Combine(here, "models")) && Get<object>(tray, "job") == null, string.Join(", ", Directory.GetFileSystemEntries(here).Select(Path.GetFileName)));
                Console.WriteLine(bad + " failed"); Call(tray, "Quit");
            }
        };
        t.Start(); Application.Run(tray); return bad;
    }
    static bool busyIn(Tray t) { return Get<bool>(t, "busy"); }

    // "Run Basalt as a Windows service" in a folder that every program can write to: the message, moving by hand, and moving at once.
    static int Away(string folder)
    {
        here = folder.TrimEnd('\\') + "\\"; Place.Programs = Path.Combine(folder, "pf"); Place.Mine = Path.Combine(folder, "mine"); string self = Environment.ProcessPath, target = Place.Home, there = target.TrimEnd('\\');
        var tray = new Tray(here); var raised = new List<string[]>(); var started = new List<string>(); var windows = new List<string>(); int phase = 0; var clock = Stopwatch.StartNew(); bool alive = true;
        Func<int, int> outcome = null; Place.Begin = (exe, words) => { raised.Add(new[] { exe }.Concat(words).ToArray()); System.Windows.Application.Current.Dispatcher.Invoke(() => { foreach (WorkWindow w in Shell.Open<WorkWindow>()) windows.Add(((System.Windows.Controls.TextBlock)w.FindName("now")).Text); }); return outcome; };     // asked on a worker thread
        Place.Start = (exe, words) => started.Add(exe + " " + string.Join(" ", words));
        Func<Question, string, System.Windows.Controls.Button> button = (q, n) => (System.Windows.Controls.Button)q.FindName(n);
        var t = new Timer { Interval = 200 };
        t.Tick += (s, e) =>
        {
            if (clock.Elapsed.TotalSeconds > 40) { t.Stop(); Check("finished in time", false, "phase " + phase); Environment.Exit(4); }
            var q = Shell.Open<Question>().FirstOrDefault(x => x.IsVisible);
            if (phase == 0 && q == null && !Get<bool>(tray, "busy")) { phase = 1; t.Start(); Call(tray, "ToggleService"); return; }
            if (phase == 0 && q != null) { q.Answer(false); return; }        // whatever a start without Basalt asks
            if (phase == 1 && q != null)
            {
                Check("a service from this folder: the message says where it belongs, what moves and what stays", q.Words.StartsWith("Basalt should not run as a Windows service from here, only from Program Files.") && q.Words.Contains(here.TrimEnd('\\') + ". In") && q.Words.Contains(there + ", and") && q.Words.Contains("its old copy here is deleted") && q.Words.Contains("The models stay where they are"), q.Words);
                Check("        and there are three answers", (string)button(q, "yes").Content == "Move it now" && (string)button(q, "third").Content == "I'll move it myself" && button(q, "third").IsVisible && (string)button(q, "no").Content == "Cancel", "");
                Wpf.Save(q, Path.Combine(folder, "message.png")); phase = 2; Wpf.Click(button(q, "third")); return;
            }
            if (phase == 2 && q != null)
            {
                Check("by hand: the steps name the files and the folder", q.Words.Contains("1. Exit BasaltTray.") && q.Words.Contains("BasaltTray.exe, settings.json, basalt-args.txt") && q.Words.Contains(" to " + there + "."), q.Words);
                Check("        and settings.json names the models folder whole, so that it is found from there", Settings.Peek(here).ModelFolder == Path.Combine(here, "models"), Settings.Peek(here).ModelFolder);
                Wpf.Save(q, Path.Combine(folder, "steps.png")); phase = 3; q.Answer(false); return;
            }
            if (phase == 3 && q == null) { phase = 4; Call(tray, "ToggleService"); return; }
            if (phase == 4 && q != null) { Check("        nothing was moved, and nothing asked of Windows", raised.Count == 0 && started.Count == 0 && tray.Next == null, ""); phase = 5; Wpf.Click(button(q, "yes")); }
        };
        t.Start(); Application.Run(tray); t.Stop(); alive = Get<NotifyIcon>(tray, "icon").Visible;
        Check("move it now: the tray closes first, as with Exit, before Windows is asked", phase == 5 && !alive && raised.Count == 0 && tray.Next != null, phase);
        if (tray.Next == null) return 1;
        tray.Next(); string user = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
        Check("then Windows is asked, with a window that says why", raised.Count == 1 && raised[0].SequenceEqual(new[] { self, "--move", user, "-", "en", "dark" }) && windows.Count == 1 && windows[0].Contains(there + "."), string.Join(" ", raised.SelectMany(x => x)) + " | " + string.Join(" | ", windows));
        Check("        a no: the old tray starts again, and does not ask once more", started.SequenceEqual(new[] { self + " --not-moved " + here }), string.Join(" | ", started));
        started.Clear(); outcome = ms => 1; tray.Next(); Check("        it goes wrong: the same", started.SequenceEqual(new[] { self + " --not-moved " + here }), string.Join(" | ", started));
        started.Clear(); outcome = ms => 0; tray.Next(); Check("        done: the tray in Program Files starts, and is told where it was", started.SequenceEqual(new[] { target + "BasaltTray.exe --moved-from " + here }), string.Join(" | ", started));

        // What the user sees of the program with administrator rights.
        int code = -1; var late = new Timer { Interval = 100 }; int step = 0;
        late.Tick += (s, e) => { var w = Shell.Open<WorkWindow>().FirstOrDefault(); if (w == null || !w.IsVisible) return; var stop = (System.Windows.Controls.Button)w.FindName("stop"); if ((string)stop.Content == "Close") { Wpf.Save(w, Path.Combine(folder, "work-wrong.png")); Wpf.Click(stop); } else if (++step == 6) Wpf.Save(w, Path.Combine(folder, "work.png")); };
        late.Start();
        code = WorkWindow.Do("Moving BasaltTray", Path.Combine(folder, "work.log"), j => { j.Progress("Downloading Basalt v9.8.0 60%"); j.Share(.6); System.Threading.Thread.Sleep(1200); return null; }); Check("the work window closes by itself when all went well", code == 0, code);
        code = WorkWindow.Do("Moving BasaltTray", Path.Combine(folder, "work.log"), j => "It did not work."); Check("        stays with the reason when not", code == 1, code);
        late.Stop(); var cancel = new Timer { Interval = 500 }; cancel.Tick += (s, e) => { var w = Shell.Open<WorkWindow>().FirstOrDefault(); if (w != null) w.Close(); }; cancel.Start();
        code = WorkWindow.Do("Moving BasaltTray", Path.Combine(folder, "work.log"), j => { while (true) { j.Check(); System.Threading.Thread.Sleep(50); } }); cancel.Stop(); Check("        and is closed by the user: the work stops", code == Mover.Cancelled, code);
        Console.WriteLine(bad + " failed"); return bad;
    }

    // "Move installation" in the settings window of a tray in Program Files.
    static int Leave(string folder)
    {
        Place.Programs = Path.Combine(folder, "pf"); Place.Mine = Path.Combine(folder, "mine"); here = Place.Home; string self = Environment.ProcessPath, home = Path.Combine(folder, "home"), other = Path.Combine(folder, "other"), models = Path.Combine(home, "models");
        foreach (string d in new[] { here, Place.Mine, models, other }) Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(models, "Qwen4-35B-A3B-NVFP4.basalt"), "x"); File.WriteAllText(Path.Combine(other, "settings.json"), "{\"theme\":\"light\"}"); File.WriteAllText(Path.Combine(here, "mine.txt"), "x");
        File.WriteAllText(Path.Combine(Place.Mine, "settings.json"), "{\"updateOnStart\":false,\"language\":\"en\",\"theme\":\"dark\",\"overlay\":{\"show\":false},\"model\":{\"folder\":\"" + models.Replace("\\", "\\\\") + "\"}}"); File.WriteAllText(Path.Combine(Place.Mine, "basalt-args.txt"), "--port 18769");
        Updater.Releases = "http://127.0.0.1:9/"; bool refused = false;      // without a Basalt here, the tray looks for one to download
        var tray = new Tray(here); var raised = new List<string[]>(); var started = new List<string>(); int phase = 0, picked = 0; var clock = Stopwatch.StartNew(); Func<int, int> outcome = null;
        Place.Begin = (exe, words) => { raised.Add(new[] { exe }.Concat(words).ToArray()); return outcome; }; Place.Start = (exe, words) => started.Add(exe + " " + string.Join(" ", words));
        typeof(Tray).GetField("Pick", F).SetValue(tray, (Func<System.Windows.Window, string>)(w => { picked++; return other; }));
        Func<Question, string, System.Windows.Controls.Button> button = (q, n) => (System.Windows.Controls.Button)q.FindName(n); var t = new Timer { Interval = 200 };
        t.Tick += (s, e) =>
        {
            if (clock.Elapsed.TotalSeconds > 40) { t.Stop(); Check("finished in time", false, "phase " + phase); Environment.Exit(4); }
            var q = Shell.Open<Question>().FirstOrDefault(x => x.IsVisible); var w = Get<SettingsWindow>(tray, "window");
            if (phase == 0 && w == null) { Call(tray, "ShowSettings", false); return; }
            if (phase == 0 && w.IsVisible)
            {
                phase = 1; Pump(300); var move = Get<System.Windows.Controls.Button>(w, "move"); var port = Get<System.Windows.Controls.TextBox>(w, "port"); var said = Get<System.Windows.Controls.TextBlock>(w, "trouble"); string tight = Wpf.Tight(w);
                Check("the settings window says where BasaltTray is, with room for it", move.IsVisible && Get<System.Windows.Controls.TextBlock>(w, "here").Text.Replace("\u200B", "") == here.TrimEnd('\\') && tight == "", tight); Wpf.Save(w, Path.Combine(folder, "settings.png"));
                Wpf.Click(move); refused = Get<bool>(tray, "busy") && said.Text.StartsWith("Basalt is downloading or installing"); Get<Ui.Entry>(tray, "startStop").Perform(); for (int i = 0; i < 80 && Get<bool>(tray, "busy"); i++) Pump(100); Check("        while the tray is at work on Basalt: not now", refused && !Get<bool>(tray, "busy"), said.Text);
                port.Text = "18768"; Wpf.Click(move); Check("        changes that were not saved: no move before that", said.Text.StartsWith("Save your changes") && !Shell.Open<Question>().Any(), said.Text); port.Text = "18769"; t.Start(); Wpf.Click(move); return;
            }
            if (phase == 1 && q != null)
            {
                Check("it asks, and suggests the folder that the models are in", q.Words.StartsWith("Move BasaltTray to " + home + "?") && q.Words.Contains("The models stay where they are.") && q.Words.Contains("permission to clear " + here.TrimEnd('\\')) && !q.Words.Contains("replaced") && picked == 0, q.Words);
                Wpf.Save(q, Path.Combine(folder, "question.png")); phase = 2; Wpf.Click(button(q, "third")); return;
            }
            if (phase == 2 && q != null) { Check("        another folder is asked about anew, with a word on the settings that are there", picked == 1 && q.Words.StartsWith("Move BasaltTray to " + other + "?") && q.Words.Contains("settings that are in " + other + " now are replaced") && (string)button(q, "yes").Content == "Move it now", q.Words); phase = 3; Wpf.Click(button(q, "yes")); }
        };
        t.Start(); Application.Run(tray); t.Stop();
        Check("a yes: the tray closes first, as with Exit, and nothing was moved yet", phase == 3 && !Get<NotifyIcon>(tray, "icon").Visible && tray.Next != null && raised.Count == 0 && !File.Exists(Path.Combine(other, "BasaltTray.exe")), phase); if (tray.Next == null) return 1;
        tray.Next(); Check("a no to Windows: the old tray starts again, and both folders are as they were", raised.Count == 1 && raised[0].SequenceEqual(new[] { self, "--leave", "en", "dark" }) && started.SequenceEqual(new[] { self + " --not-moved " + here }) && !File.Exists(Path.Combine(other, "BasaltTray.exe")) && File.ReadAllText(Path.Combine(other, "settings.json")).Contains("light") && File.Exists(Path.Combine(Place.Mine, "settings.json")), string.Join(" | ", raised.SelectMany(x => x).Concat(started)));
        started.Clear(); outcome = ms => 0; tray.Next(); var moved = Settings.Peek(other);
        Check("done: the program is in the new folder and starts there, with the settings and the models where they were", started.SequenceEqual(new[] { Path.Combine(other, "BasaltTray.exe") + " --moved-from " + here }) && File.Exists(Path.Combine(other, "BasaltTray.exe")) && moved.Theme == "dark" && moved.Models == models && File.ReadAllText(Path.Combine(other, "basalt-args.txt")).Contains("18769"), string.Join(" | ", started));
        Check("        and the user's folder for a tray in Program Files is gone", !Directory.Exists(Place.Mine), "");
        var after = new Tray(other + "\\", here); Pump(1500); Check("the new tray asks nothing, and is the owner of its settings", !Shell.Open<Question>().Any() && Get<object>(after, "window") == null && Get<Settings>(after, "settings").Folder == other + "\\" && !Directory.Exists(Place.Mine) && File.Exists(Path.Combine(here, "mine.txt")), Get<Ui.Entry>(after, "status").Text);
        Call(after, "Quit"); Console.WriteLine(bad + " failed"); return bad;
    }

    // The tray that starts in Program Files after the move.
    static int Arrive(string old)
    {
        string home = old + "-pf"; Place.Programs = home; Place.Mine = Path.Combine(home, "mine"); here = Place.Home; Directory.CreateDirectory(here); Directory.CreateDirectory(Path.Combine(old, "models"));
        File.WriteAllText(Path.Combine(old, "BasaltTray.exe"), "x"); File.WriteAllText(Path.Combine(here, "settings.json"), "{\"theme\":\"light\"}"); File.WriteAllText(Path.Combine(here, "basalt-args.txt"), "--port 1");
        var tray = new Tray(here, old + "\\"); var clock = Stopwatch.StartNew(); var t = new Timer { Interval = 200 };
        t.Tick += (s, e) =>
        {
            foreach (Question q in Shell.Open<Question>()) q.Answer(false);
            if (File.Exists(Path.Combine(old, "BasaltTray.exe")) && clock.Elapsed.TotalSeconds < 15) return;
            t.Stop(); Pump(300); var settings = Get<Settings>(tray, "settings"); string data = Place.Mine;
            Check("the new tray has the old one's settings, in the user's own folder", settings.Folder == data + "\\" && settings.Theme == "dark" && File.ReadAllText(Path.Combine(data, "basalt-args.txt")).Contains("18769") && Get<object>(tray, "window") == null, settings.Folder);
            Check("        and finds the models where they were", settings.Models == Path.Combine(old, "models") && Settings.Peek(data).ModelFolder == settings.Models, settings.Models);
            Check("        the old folder keeps only them", Directory.GetFileSystemEntries(old).Select(Path.GetFileName).SequenceEqual(new[] { "models" }), string.Join(", ", Directory.GetFileSystemEntries(old).Select(Path.GetFileName)));
            Check("        and nothing of the tray's daily files is written beside the program", Directory.GetFileSystemEntries(here).Length == 2 && File.ReadAllText(Path.Combine(here, "settings.json")).Contains("light"), string.Join(", ", Directory.GetFileSystemEntries(here).Select(Path.GetFileName)));
            Console.WriteLine(bad + " failed"); Call(tray, "Quit");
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
            Size want = bar ? new Size(sc.Bounds.Width, (int)Math.Round(56 * scale)) : new Size((int)Math.Round(212 * scale), (int)Math.Round(110 * scale));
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
