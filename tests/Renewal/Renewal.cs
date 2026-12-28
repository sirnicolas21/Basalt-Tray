using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.IO; using System.Linq; using System.Net; using System.Reflection; using System.Windows.Forms;
// A newer BasaltTray: finding it, telling the user, and putting it in the place of the old one.
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static void Set(object o, string f, object v) { o.GetType().GetField(f, F).SetValue(o, v); }
    static int bad; static string W, B;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string P(params string[] p) { return Path.Combine(p); }
    static string Http(string path) { using (var w = new WebClient()) return w.DownloadString(B + path); }
    static int Asked() { return ((List<object>)Json.Read(Http("/log"))).Cast<string>().Count(l => l.Contains("/own/releases")); }
    static bool Until(int ms, Func<bool> done) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; System.Threading.Thread.Sleep(15)) { Application.DoEvents(); if (done()) return true; } return done(); }
    static string Tag() { Renewal.Found f = Renewal.Newest(); return f == null ? "none" : f.Tag; }
    // The programs alone: a virus scanner can have a BASALTTRAY.NEW.EXE.tmp there for a moment.
    static string Files(string d) { return string.Join(",", Directory.GetFiles(d, "BasaltTray*.exe").Select(Path.GetFileName).OrderBy(x => x)); }
    static string Is(string exe) { return FileVersionInfo.GetVersionInfo(exe).FileVersion; }
    static void Shot(Ui.Pane w, string name)
    {
        if (Environment.GetEnvironmentVariable("TKSHOT") == null) return;
        Until(500, () => false); Rectangle a = Native.Area(w.Handle);
        using (var b = new Bitmap(a.Width, a.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen(a.Location, Point.Empty, a.Size); Directory.CreateDirectory(P(W, "pics")); b.Save(P(W, "pics", name + ".png")); }
    }

    [STAThread] static int Main(string[] a)
    {
        W = a[0]; B = a[1]; string files = Environment.GetEnvironmentVariable("BASALT_TEST_FILES"), lang = a[2], theme = a[3];
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(100000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Check("a program that has its .dll beside it is never replaced", !Renewal.Able);
        Renewal.Releases = B + "/own/releases"; Renewal.Signal = @"Local\BasaltTray.Up.test"; Renewal.Single = "BasaltTray.SingleInstance.test";
        Environment.SetEnvironmentVariable("BASALT_TEST_SIGNAL", Renewal.Signal); Lang.Use(lang);

        // ---- which release ----
        Http("/set?own=v0.0.0.1=own-up.exe,v99.0.0.1=own-up.exe,v98.5=own-up.exe,!v99.0.0.9=own-up.exe,v99.0.0.8=,nightly=own-up.exe");
        Check("the newest release counts, also as a pre-release: not a draft, one without the program, or one that is no version", Tag() == "v99.0.0.1", Tag());
        Http("/set?own=v0.0.0.1=own-up.exe,v" + Renewal.Own + "=own-up.exe"); Check("this version and an older one are no news", Tag() == "none", Tag());

        // ---- the download ----
        string d = P(W, "app"), exe = P(d, "BasaltTray.exe"), old = P(d, "BasaltTray.removed.exe"), log = P(d, "logs", "update.log"), started = P(d, "started.txt"); Directory.CreateDirectory(d);
        Func<string, string> fetch = own => { Http("/set?own=" + own); try { return Path.GetFileName(Renewal.Fetch(new Job(log), Renewal.Newest(), d)); } catch (IOException e) { return e.Message; } };
        string said = fetch("~v99.0.0.1=own-up.exe"); Check("a wrong checksum: nothing is kept", Files(d) == "" && !said.EndsWith(".exe"), said);
        said = fetch("v99.0.0.3=own-up.exe"); Check("a file that is another version than its release says: nothing is kept", Files(d) == "" && said.Contains("99.0.0.3"), said);

        // ---- the exchange, while the old program runs ----
        File.Copy(P(files, "own-dead.exe"), exe); var runs = new List<Process> { Process.Start(new ProcessStartInfo(exe, "stay") { UseShellExecute = false }) }; Until(500, () => File.Exists(started));
        fetch("v99.0.0.1=own-up.exe"); Renewal.Go(exe, P(d, "BasaltTray.new.exe"), "v99.0.0.1", log, lang, theme);
        Check("the new one takes the place of a program that runs, and is started", Is(exe) == "99.0.0.1" && Is(old) == "99.0.0.2" && !runs[0].HasExited && File.ReadAllText(started).Contains("--updated " + Renewal.Own), Files(d));
        var back = new List<string>(); Place.Start = (e, words) => back.Add(Path.GetFileName(e) + " " + string.Join(" ", words)); File.Delete(started);
        fetch("v99.0.0.2=own-dead.exe"); Renewal.Go(exe, P(d, "BasaltTray.new.exe"), "v99.0.0.2", log, lang, theme);
        Check("one that ends before it is up: the old one is back, and is told which", File.ReadAllText(started).Contains("--updated") && Is(exe) == "99.0.0.1" && string.Join("|", back) == "BasaltTray.exe --not-updated v99.0.0.2", string.Join("|", back));
        Check("what still runs under the other name is only named anew", Files(d) == "BasaltTray.exe,BasaltTray.removed-2.exe" && !runs[0].HasExited, Files(d));
        runs[0].Kill(); runs[0].WaitForExit(); Renewal.Tidy(d); Check("and is gone after the next start", Files(d) == "BasaltTray.exe", Files(d));
        back.Clear(); using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.None)) { fetch("v99.0.0.2=own-dead.exe"); Renewal.Go(exe, P(d, "BasaltTray.new.exe"), "v99.0.0.2", log, lang, theme); }
        Check("a file that cannot be renamed: the old one goes on", Is(exe) == "99.0.0.1" && back.Count == 1, string.Join("|", back));

        // ---- in Program Files, with administrator rights that are only said to be there ----
        string programs = Place.Programs, kept = P(W, "programs", "BasaltTray"), there0 = P(kept, "BasaltTray.exe"), before = P(kept, "BasaltTray.removed.exe"), begun = null;
        Place.Programs = P(W, "programs"); Directory.CreateDirectory(kept); File.Copy(P(files, "own-up.exe"), there0); Http("/set?own=v99.0.0.2=own-dead.exe"); Service.Lock = r => false;
        string wrong = Renewal.Renew(new Job(null), there0, kept, "v99.0.0.2"); Check("its rights cannot be set: nothing is changed", wrong != null && Files(kept) == "BasaltTray.exe" && Is(there0) == "99.0.0.1", wrong);
        Service.Lock = r => true; wrong = Renewal.Renew(new Job(null), there0, kept, "v99.0.0.3"); Check("only the release that the user said yes to", wrong != null && Files(kept) == "BasaltTray.exe", wrong);
        wrong = Renewal.Renew(new Job(null), there0, kept, "v99.0.0.2"); Check("it is fetched there and takes its place", wrong == null && Is(there0) == "99.0.0.2" && Is(before) == "99.0.0.1", wrong);
        back.Clear(); Place.Begin = (e, words) => { begun = Path.GetFileName(e) + " " + string.Join(" ", words); int code = Renewal.Undo(words, kept); return ms => code; };
        Renewal.Go(there0, null, "v99.0.0.2", log, lang, theme); Check("one that does not start is swapped back there too, by the old program", begun == "BasaltTray.removed.exe --renew-back" && Is(there0) == "99.0.0.1" && Files(kept) == "BasaltTray.exe" && string.Join("|", back) == "BasaltTray.exe --not-updated v99.0.0.2", begun);
        Place.Begin = (e, words) => null; Place.Programs = programs;

        // ---- the tray ----
        Updater.Releases = B + "/gh/releases/"; ModelPack.Host = B + "/hf/";       // its Basalt is the newest, and nobody has its model
        Renewal.Able = true; string here = P(W, "tray") + "\\", fresh = P(AppContext.BaseDirectory, "BasaltTray.new.exe"); File.Delete(fresh);
        Http("/set?own=v99.0.0.1=own-up.exe"); Http("/log");
        var tray = new Tray(here); var server = Get<Server>(tray, "server"); var settings = Get<Settings>(tray, "settings"); var menu = Get<Ui.TrayMenu>(tray, "menu"); var renew = Get<Ui.Entry>(tray, "renew");
        Func<Ui.Entry, string> entry = e => { menu.Fill(); return e.Shown ? e.Text : ""; };
        Check("Basalt starts first, and the menu has nothing about an update yet", Until(8000, () => Get<Ui.Entry>(tray, "status").Text == Lang.T("Ready, GPU free")) && entry(renew) == "" && Asked() == 0, Get<Ui.Entry>(tray, "status").Text);
        settings.TrayUpdates = "off"; Set(tray, "lookAt", 0L); Until(3500, () => false); Check("turned off, GitHub is not asked", Asked() == 0);
        settings.TrayUpdates = "tell"; bool told = Until(6000, () => entry(renew) != "");
        Check("then the user is told, once, and the menu offers it", told && entry(renew) == Lang.T("Update BasaltTray to {0}…", "99.0.0.1") && Get<Action>(tray, "balloonDoes") != null && Get<long>(tray, "lookAt") > Environment.TickCount64 + 23 * 3600000L, entry(renew));
        Get<Ui.Entry>(tray, "about").Perform(); var about = Get<AboutWindow>(tray, "aboutWindow"); Until(400, () => false); var news = Wpf.All<System.Windows.Controls.TextBlock>(about).First(t => t.Name == "news");
        string line = Get<System.Windows.Documents.Run>(about, "said").Text + Get<System.Windows.Documents.Run>(about, "does").Text; Check("the About window says it too, and has room for it", line.Contains(Lang.T("BasaltTray {0} is out.", "99.0.0.1")) && line.Contains(Lang.T("Update…")) && Wpf.Tight(about) == "", line + Wpf.Tight(about)); Shot(about, "about");
        var asked = new List<string>(); bool yes = false, at = false; Question open = null; var answer = new Timer { Interval = 300 };
        answer.Tick += (s, e) =>
        {
            Question q = Shell.Open<Question>().FirstOrDefault(); if (q == null || at) return;
            if (q != open) { open = q; return; }        // shown a moment longer, for its picture
            at = true; Shot(q, "question-" + asked.Count); Answer.Questions(x => yes, (x, y) => asked.Add(x)); at = false;
        };
        answer.Start();
        renew.Perform(); Until(1500, () => false);
        Check("it asks first and says that Basalt restarts, and a no changes nothing", asked.Count == 1 && asked[0].Contains("99.0.0.1") && asked[0].Contains(Lang.T("Basalt restarts with it. A request that is running would be cut off.")) && server.Running && !File.Exists(fresh) && tray.Next == null, asked.FirstOrDefault());
        var look = Get<System.Windows.Controls.Button>(about, "check"); Action press = () => look.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Func<string> says = () => news.IsVisible ? Get<System.Windows.Documents.Run>(about, "said").Text + Get<System.Windows.Documents.Run>(about, "does").Text : "";
        bool can = look.IsVisible && look.IsEnabled; press(); bool waits = !look.IsEnabled && says() == Lang.T("Checking for updates"); Until(8000, () => asked.Count == 2); Until(300, () => false);
        Check("Check for updates in the About window asks it again", can && waits && look.IsEnabled && asked.Count == 2 && server.Running && says().Contains("99.0.0.1"), asked.Count + " " + says());
        Get<Ui.Entry>(tray, "autorenew").Perform(); menu.Fill(); Check("the tick in the menu is kept in settings.json", Get<Ui.Entry>(tray, "autorenew").IsChecked && File.ReadAllText(here + "settings.json").Contains("\"trayUpdates\": \"start\""));
        yes = true; renew.Perform(); Until(15000, () => tray.Next != null);
        Check("a yes fetches it, and the tray closes with Basalt to make room", tray.Next != null && File.Exists(fresh) && Is(fresh) == "99.0.0.1" && Until(12000, () => !server.Running) && Get<bool>(tray, "quitting"));
        File.Delete(fresh);

        // ---- at the start of the tray ----
        Http("/log"); tray = new Tray(here); server = Get<Server>(tray, "server"); bool ran = false; Until(15000, () => { ran |= server.Running; return tray.Next != null; });
        Check("on start: it is fetched before Basalt starts, without a question", tray.Next != null && !ran && asked.Count == 3 && File.Exists(fresh)); File.Delete(fresh);
        tray = new Tray(here, null, false, null, "v99.0.0.1"); server = Get<Server>(tray, "server"); Until(9000, () => server.Running); Set(tray, "lookAt", 0L); renew = Get<Ui.Entry>(tray, "renew"); menu = Get<Ui.TrayMenu>(tray, "menu"); Until(5000, () => entry(renew) != "");
        Check("one that did not start here is not tried again by itself, and stays in the menu", server.Running && tray.Next == null && entry(renew) != "" && Get<Action>(tray, "balloonDoes") == null && new Settings(here).SkippedTray == "v99.0.0.1");
        tray.GetType().GetMethod("Quit", F).Invoke(tray, null); Until(8000, () => !server.Running);
        Http("/set?own=v0.0.0.1=own-up.exe"); tray = new Tray(here); server = Get<Server>(tray, "server"); Until(9000, () => server.Running); asked.Clear(); Action window = () => { Get<Ui.Entry>(tray, "about").Perform(); about = Get<AboutWindow>(tray, "aboutWindow"); Until(400, () => false); news = Wpf.All<System.Windows.Controls.TextBlock>(about).First(t => t.Name == "news"); look = Get<System.Windows.Controls.Button>(about, "check"); };
        window(); Until(5000, () => says() == Lang.T("BasaltTray is up to date.")); Set(tray, "balloonLink", "before"); press(); Until(10000, () => !Get<bool>(tray, "busy")); Until(300, () => false); Shot(about, "about-checked");
        Check("without a newer one it asks nothing, Basalt runs on, and the window says what was wrong with the model instead of a notification", asked.Count == 0 && server.Running && tray.Next == null && says().Contains("404") && Get<string>(tray, "balloonLink") == "before" && look.IsEnabled && Wpf.Tight(about) == "", says() + Wpf.Tight(about));
        string real = Renewal.Releases; Renewal.Releases = "http://127.0.0.1:9/a-rather-long-address/that-nobody-answers"; press(); Until(20000, () => !Get<bool>(tray, "busy")); Until(300, () => false); Shot(about, "about-lost");
        Check("without GitHub the window says that, with room for it", says().StartsWith(Lang.T("Could not look for updates.")) && look.IsEnabled && Wpf.Tight(about) == "", says() + Wpf.Tight(about)); Renewal.Releases = real;
        press(); about.Close(); Until(10000, () => !Get<bool>(tray, "busy")); Until(300, () => false); Check("closed meanwhile, a notification says it", Get<string>(tray, "balloonLink") == null);
        settings = Get<Settings>(tray, "settings"); settings.Servers = new List<Settings.Remote> { new Settings.Remote("Other", "http://127.0.0.1:9", "") }; settings.Following = "http://127.0.0.1:9"; tray.GetType().GetMethod("Refollow", F).Invoke(tray, null); Until(500, () => false);
        Http("/log"); entry(renew); Get<Ui.TrayMenu>(tray, "menu").Fill(); window(); bool there = look.IsVisible && (string)look.ToolTip == Lang.T("Looks for a newer BasaltTray.") && Get<Ui.Entry>(tray, "autorenew").Shown && !Get<Ui.Entry>(tray, "autoupdate").Shown; press(); Until(8000, () => !Get<bool>(tray, "busy"));
        string wanted = Http("/log"); Check("while another PC's Basalt is followed, the check is about BasaltTray alone, and the window says that all is up to date", there && says() == Lang.T("Everything is up to date.") && wanted.Contains("/own/releases") && !wanted.Contains("/gh/") && !wanted.Contains("/hf/"), wanted);
        tray.GetType().GetMethod("Quit", F).Invoke(tray, null); Until(8000, () => !server.Running);
        Console.WriteLine(bad + " failed"); return bad;
    }
}
