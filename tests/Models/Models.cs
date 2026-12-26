using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Net; using System.Reflection;
using System.Runtime.InteropServices; using System.Text; using System.Windows.Forms; using ListBox = System.Windows.Controls.ListBox; using WB = System.Windows.Controls.Button;
static class M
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
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static int bad; static string B, here;
    static readonly List<string> asked = new List<string>(); static Func<string, bool> answer = q => false; static IntPtr answered;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen.ToString().Replace("\r", "").Replace("\n", " / ") + "]")); }
    static string Text(string name) { string f = Path.Combine(here, name); if (!File.Exists(f)) return ""; using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var r = new StreamReader(s)) return r.ReadToEnd(); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } }
    static bool Wait(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); if (done()) return true; System.Threading.Thread.Sleep(15); } return done(); }
    static string Http(string path) { using (var c = new WebClient()) return c.DownloadString(B + path); }
    static void Snap(Rectangle r, string file) { using (var b = new Bitmap(r.Width, r.Height)) { using (Graphics g = Graphics.FromImage(b)) { IntPtr to = g.GetHdc(), from = GetDC(IntPtr.Zero); BitBlt(to, 0, 0, r.Width, r.Height, from, r.X, r.Y, 0x00CC0020); g.ReleaseHdc(to); ReleaseDC(IntPtr.Zero, from); } b.Save(file, ImageFormat.Png); } }

    static ModelsWindow w;
    static ListBox List { get { return Get<ListBox>(w, "list"); } }
    static WB Btn(string n) { return Get<WB>(w, n); }
    static void Press(string n) { Wpf.Click(Btn(n)); }
    static string Line { get { return Words("line"); } }
    static string Words(string n) { return Get<System.Windows.Controls.TextBlock>(w, n).Text; }
    static string Of(object row, string what) { return row.GetType().GetProperty(what).GetValue(row) as string; }
    static object Item(string file, string head = null) { return List.Items.Cast<object>().FirstOrDefault(i => Of(i, "File") == file && (head == null || Of(i, "First") == head)); }
    static string Size(string file) { object i = Item(file); return i == null ? "" : Of(i, "Room"); }
    static string State(string file) { object i = Item(file); return i == null ? "(no row)" : Of(i, "State"); }
    static void Pick(string file) { List.SelectedItem = Item(file); Pump(60); }
    static string Rows() { return string.Join(" | ", List.Items.Cast<object>().Select(i => Of(i, "First") + ": " + Of(i, "File") + " " + Of(i, "Room") + " = " + Of(i, "State"))); }
    static string Buttons() { return (Btn("download").Enabled ? "[" + Btn("download").Text + "] " : "") + (Btn("use").Enabled ? "[use] " : "") + (Btn("delete").Enabled ? "[delete]" : ""); }
    static string About() { return Words("title") + " / " + Words("facts") + " / " + Words("fileName") + " / " + Words("fileFacts"); }

    [STAThread] static int Main(string[] a)
    {
        string th = Environment.GetEnvironmentVariable("THEME"); Shell.Look(th);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(a[0] == "look" ? 40000 : 150000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        here = a[1].TrimEnd('\\') + "\\";
        // With a third word also the look goes to the stand-in server, and to no other.
        if (a.Length > 2) { B = a[2]; Updater.Releases = B + "/gh/releases/"; ModelPack.Host = B + "/hf/"; }
        if (a[0] == "look") return Look();
        // Every question box is answered by "answer", and noted.
        var t = new Timer { Interval = 100 };
        t.Tick += (s, e) => EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
        {
            var c = new StringBuilder(64); GetClassName(h, c, 64);
            if (c.ToString() != "#32770" || !IsWindowVisible(h) || h == answered) return true;
            var text = new StringBuilder(2000); GetDlgItemText(h, 0xFFFF, text, 2000); string q = text.ToString();
            bool asks = GetDlgItem(h, 6) != IntPtr.Zero, yes = asks && answer(q);
            asked.Add((!asks ? "ok: " : yes ? "yes: " : "no: ") + q); answered = h; PostMessage(h, 0x111, new IntPtr(!asks ? (GetDlgItem(h, 2) != IntPtr.Zero ? 2 : 1) : yes ? 6 : 7), IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        t.Tick += (s, e) => Answer.Questions(q => answer(q), (q, y) => asked.Add((y ? "yes: " : "no: ") + q));
        t.Start();
        var tray = new Tray(here); var server = Get<Server>(tray, "server"); var settings = Get<Settings>(tray, "settings");
        Check("the tray starts the stand-in Basalt with the model of the settings", Wait(() => server.Running && Text("logs\\basalt.log").Contains("pack.basalt"), 6000), Text("logs\\basalt.log").Trim());
        Call(tray, "ShowModels"); w = Get<ModelsWindow>(tray, "models");
        Wait(() => State("slow.basalt") == "Not downloaded" && Size("slow.basalt") != "" && Size("other.basalt") != "", 8000);
        Check("the list: Basalt's models with their files, sizes from Hugging Face, and what else is in the folder", Rows() == "Test Model A: pack.basalt 40 MB = In use | : slow.basalt 48 MB = Not downloaded | Test Model B: other.basalt 12 MB = Not downloaded | Other files in the folder: old.basalt 1 MB = Downloaded", Rows());
        Check("        the file in use is selected, and can be neither downloaded, used nor deleted", Of(List.SelectedItem, "File") == "pack.basalt" && Buttons() == "", Buttons());
        {
            // The rows are made anew when Hugging Face answers and when a download ends, and the keyboard was on one of the old ones.
            w.Activate(); Pump(200); var row = List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) as System.Windows.Controls.ListBoxItem;
            if (!w.IsActive || row == null || !row.Focus()) Console.WriteLine("skip  the rows are made anew while one has the keyboard: the window did not get the keyboard here");
            else { Call(w, "Build"); Pump(300); var has = System.Windows.Input.Keyboard.FocusedElement as System.Windows.Controls.ListBoxItem; Check("        the rows are made anew while one has the keyboard: the selected row has it again, for the arrow keys", has != null && has.IsSelected, System.Windows.Input.Keyboard.FocusedElement); }
        }
        Check("        the folder and its free room are named", Words("where").StartsWith("Models folder: " + here + "models") && Words("where").EndsWith(" GB free"), Words("where"));
        Pick("slow.basalt");
        Check("a file that is not here: what Basalt says about its model, and Download", About().StartsWith("Test Model A / Mixture of experts. Reads text, images.\nContext up to ") && About().Contains("on up to 2 GPUs.") && About().Contains("Basalt recommends the KV cache int8, nvfp4.") && About().Contains("Basalt recommends a context of ") && About().Contains(" / slow.basalt / On Hugging Face: 0.0 GB.\nAfter the download the drive has ") && Buttons() == "[Download] " && Get<WB>(w, "guideLink").Visible && Get<WB>(w, "repoLink").Visible, About() + " " + Buttons());
        answer = q => false; Press("download"); Pump(300);
        Check("        Download asks first, with the size, and a no starts nothing", asked.Count == 1 && asked[0] == "no: Download slow.basalt?\n\nIt is 0.0 GB." && !Get<bool>(tray, "busy"), string.Join(";", asked));
        asked.Clear(); answer = q => q.StartsWith("Download slow.basalt?"); Press("download");
        var bar = Get<Ui.CombBar>(w, "bar"); var rate = Get<System.Windows.Controls.TextBlock>(w, "rate"); string seen = "";
        bool moving = Wait(() => { if (rate.Text != "") seen = rate.Text; return bar.Share > .15f && seen != "" && State("slow.basalt").StartsWith("Downloading "); }, 20000);
        Check("        after a yes it downloads: the bar moves, the row and the tray say how far, speed and time left are shown", moving && Btn("download").Text == "Stop" && Btn("download").Enabled && !Btn("use").Enabled && System.Text.RegularExpressions.Regex.IsMatch(seen, @"^\d+\.\d MB/s, (under a minute|\d+ min) left$") && Line.StartsWith("Model ") && Get<Ui.Entry>(tray, "status").Text.StartsWith("Model "), "bar " + bar.Share + ", " + seen + ", " + State("slow.basalt") + ", line: " + Line);
        Press("download");
        bool stopped = Wait(() => !Get<bool>(tray, "busy"), 8000); Pump(300);
        Check("Stop: the download ends, what came stays, and the button offers to continue", stopped && Line.StartsWith("Cancelled.") && State("slow.basalt").StartsWith("Partly downloaded, ") && Buttons() == "[Continue download] [delete]" && bar.Share == 0 && rate.Text == "" && Directory.GetFiles(here + "models", "slow.basalt.*.part").Length == 1, Line + " | " + State("slow.basalt") + " | " + Buttons());
        Check("        Basalt kept running all the while, and was not started again", server.Running && Text("logs\\basalt.log").Split('\n').Count(l => l.Contains("stand-in started")) == 1, Text("logs\\basalt.log").Trim());
        long part = new FileInfo(Directory.GetFiles(here + "models", "slow.basalt.*.part")[0]).Length; Http("/set?slow=0.02"); Http("/log"); asked.Clear();
        Press("download");
        bool got = Wait(() => !Get<bool>(tray, "busy") && State("slow.basalt") == "Downloaded", 30000); string log = Http("/log");
        Check("Continue: asks with what is here already, goes on from there, checks the file and says so", got && asked.Count == 1 && asked[0].StartsWith("yes: Download slow.basalt?\n\nIt is 0.0 GB. 0.0 GB of it are here already.") && log.Contains("bytes=" + part + "-") && Line == "The model slow was downloaded." && File.Exists(here + "models\\slow.basalt") && new FileInfo(here + "models\\slow.basalt").Length == 48 << 20 && File.Exists(here + "models\\slow.basalt.sha256") && Directory.GetFiles(here + "models", "*.part").Length == 0, Line + " | " + string.Join(";", asked) + " | from " + part);
        Check("        it is not put to use by itself: Basalt still runs the other file", settings.ModelFile == "pack.basalt" && server.Running && Text("logs\\basalt.log").Split('\n').Count(l => l.Contains("stand-in started")) == 1 && Buttons() == "[use] [delete]", Buttons());
        asked.Clear(); answer = q => false; Press("use"); Pump(200);
        Check("Use this model: asks before it restarts Basalt, and a no changes nothing", asked.Count == 1 && asked[0] == "no: Restart Basalt now with slow.basalt?\n\nA request that is running would be cut off." && settings.ModelFile == "pack.basalt" && State("pack.basalt") == "In use", string.Join(";", asked));
        string argsBefore = Text("basalt-args.txt").Trim(); asked.Clear(); answer = q => true; Press("use");
        bool again = Wait(() => Text("logs\\basalt.log").Contains("models\\slow.basalt"), 8000); Pump(300);
        Check("        a yes: Basalt restarts with it, the settings name it, and the same model keeps its options", again && Text("settings.json").Contains("\"file\": \"slow.basalt\"") && Text("basalt-args.txt").Trim() == argsBefore && Line == "Basalt runs slow.basalt now." && State("slow.basalt") == "In use" && State("pack.basalt") == "Downloaded", Line + " | " + Text("basalt-args.txt").Trim() + " | " + Rows());
        Pick("other.basalt"); asked.Clear(); Press("download");
        bool second = Wait(() => !Get<bool>(tray, "busy") && State("other.basalt") == "Downloaded", 30000);
        Pick("other.basalt"); Press("use"); bool third = Wait(() => Text("logs\\basalt.log").Contains("models\\other.basalt"), 8000); Pump(300);
        Check("another model: downloaded, put to use, and it gets the options Basalt recommends for it", second && third && Text("settings.json").Contains("\"repo\": \"own/repo2\"") && Text("basalt-args.txt").Trim() == "--port 18761 --kv fp8 --max-context 8192" && Line == "Basalt runs other.basalt now, with the options that Basalt recommends for it." && About().StartsWith("Test Model B / Dense model. Reads text.\nContext up to ") && About().Contains("on one GPU.") && About().Contains("Basalt runs this file."), Line + " | " + Text("basalt-args.txt").Trim() + " | " + About());
        Pick("pack.basalt"); asked.Clear(); answer = q => false; Press("delete"); Pump(200); bool kept = File.Exists(here + "models\\pack.basalt");
        answer = q => true; Press("delete"); Pump(300);
        Check("Delete: asks with the size, a no keeps the file, a yes removes it, and it can be downloaded again", asked.Count == 2 && asked[0].StartsWith("no: Delete pack.basalt from " + here + "models?\n\nThat frees 0.0 GB. It can be downloaded again.") && kept && !File.Exists(here + "models\\pack.basalt") && State("pack.basalt") == "Not downloaded" && Line == "pack.basalt was deleted.", string.Join(";", asked) + " | " + Line);
        Pick("old.basalt"); string loose = Buttons() + About(); asked.Clear(); Press("delete"); Pump(300);
        Check("a file that is only in the folder: can be used or deleted, not downloaded, and its row goes with it", loose.StartsWith("[use] [delete]Other files in the folder /  / old.basalt / In the folder: 0.0 GB, since ") && loose.Contains("It can be used and deleted, not downloaded.") && asked.Count == 1 && asked[0].Contains("It cannot be downloaded again from here.") && Item("old.basalt") == null && !File.Exists(here + "models\\old.basalt"), loose + " | " + string.Join(";", asked));
        var box = Get<System.Windows.Controls.TextBox>(w, "another"); box.Text = "not a repository"; Press("show"); Pump(100); string wrong = Line;
        box.Text = "no/such"; Press("show"); Wait(() => Line.StartsWith("Hugging Face has no repository"), 6000); string none = Line;
        box.Text = "own/extra"; Press("show"); bool extra = Wait(() => Item("x.basalt", "own/extra") != null && Size("x.basalt") != "", 6000); Pick("x.basalt");
        Check("another repository: a wrong name and one that does not exist are said, a real one shows its .basalt files", wrong.StartsWith("The repository is written as owner/name") && none == "Hugging Face has no repository no/such, or cannot be reached." && extra && Buttons() == "[Download] " && About().StartsWith("own/extra / Not one of the models that Basalt lists"), wrong + " | " + none + " | " + Rows());
        Http("/set?hugelist=1"); Press("refresh"); Wait(() => Size("x.basalt").Length > 8, 6000); Pick("x.basalt"); asked.Clear(); Press("download"); Pump(300);
        Check("a file that the drive has no room for: said in the list and at Download, and nothing starts", asked.Count == 1 && asked[0].StartsWith("ok: The model needs ") && !Get<bool>(tray, "busy") && About().Contains("The drive has only "), string.Join(";", asked) + " | " + About());
        Http("/set?hugelist=0"); Http("/set?newer=1"); Press("refresh"); bool newer = Wait(() => State("other.basalt") == "In use, a newer one is out", 6000); Pick("other.basalt");
        Check("Hugging Face publishes a newer file: the row says so, and Download offers it", newer && Buttons() == "[Download the newer one] " && About().Contains("Hugging Face has a newer file than the one here."), State("other.basalt") + " " + Buttons());
        w.Close(); Pump(200);
        Check("closing the window leaves the tray and Basalt as they are", Get<ModelsWindow>(tray, "models") == null && server.Running, "");
        t.Stop(); Console.WriteLine(bad + " failed"); Call(tray, "Quit"); Pump(500);
        return bad;
    }

    // The window on every monitor, with the real list of models and real sizes, for a look at it.
    static int Look()
    {
        if (Environment.GetEnvironmentVariable("LANGUAGE") != null) Lang.Use(Environment.GetEnvironmentVariable("LANGUAGE"));
        var s = new Settings(here); int n = 0;
        foreach (Screen screen in Screen.AllScreens)
        {
            Cursor.Position = new Point(screen.Bounds.X + screen.Bounds.Width / 2, screen.Bounds.Y + screen.Bounds.Height / 2);
            w = new ModelsWindow(here, s); float scale = Native.Scale(screen.Bounds); w.Show();
            Wait(() => List.Items.Cast<object>().Count(i => Of(i, "Room") != "") >= List.Items.Count - 1, 9000); Pump(300); n++;
            if (n == 1) { w.Status(Lang.T("Model {0}%, {1} of {2} GB", 41, "13.1", "32.0")); w.Amount(13L << 30, 32L << 30, true); System.Threading.Thread.Sleep(1200); w.Amount((13L << 30) + (90L << 20), 32L << 30, true); Pump(1500); }
            Rectangle a = screen.WorkingArea;
            Check("monitor " + n + " at " + scale * 100 + "%: the window is on it, in its scale, and no text is cut off", a.Contains(Wpf.Bounds(w)) && Wpf.Fits(w, scale) && Wpf.Tight(w) == "", Wpf.Bounds(w) + " in " + a + " " + Wpf.Tight(w));
            Wpf.Save(w, Path.Combine(here, "models-" + n + ".png"));
            Screen other = Screen.AllScreens.FirstOrDefault(x => Native.Scale(x.Bounds) != scale);
            if (other != null)
            {
                double wide = w.ActualWidth, high = w.ActualHeight; float to = Native.Scale(other.Bounds);
                Wpf.Move(w, other.WorkingArea.X + 40, other.WorkingArea.Y + 40); Pump(500);
                Check("        moved to a monitor at " + to * 100 + "%: the same size in that scale", Wpf.Fits(w, to) && Math.Abs(w.ActualWidth - wide) < 3 && Math.Abs(w.ActualHeight - high) < 3 && Wpf.Tight(w) == "", w.ActualWidth + "x" + w.ActualHeight + " for " + wide + "x" + high);
            }
            w.Close();
        }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
