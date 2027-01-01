using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading.Tasks;
using System.Runtime.InteropServices; using System.Windows; using System.Windows.Controls;
// The tray's ways to Quick ask: one window for the bots, and one more with a terminal, which stays while another bot is asked something. These
// windows take the keyboard, so the stand-in ttyprobe is the shell: what the PC's user types meanwhile is run by nothing.
static class TrayChecks
{
    static Tray tray; static Settings s; static List<AskWindow> asks; static string probe, log, runs = ""; static int copies; static string selected = "";
    static AskWindow Term { get { return asks.FirstOrDefault(w => w.Bot.Kind == Settings.Terminal); } }
    static AskWindow Note { get { return asks.FirstOrDefault(w => w.Bot.Kind != Settings.Terminal); } }
    static X Part<X>(AskWindow w, string name) { return T.Get<X>(w, name); }
    static void Rest(int ms) { T.Until(ms, () => false); }
    static int Pid(AskWindow w) { TermSession x = T.Get<TermSession>(w, "shell"); object run = x == null ? null : T.Get<object>(x, "now"); return run == null ? 0 : T.Get<int>(run, "Id"); }
    static bool Alive(int pid) { try { using (Process p = Process.GetProcessById(pid)) return !p.HasExited; } catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; } }
    static bool Up(AskWindow w) { return w != null && T.Until(10000, () => Pid(w) != 0 && T.Get<TermScreen>(w, "screen").Last(5).Contains("PS C:\\folder>")); }
    static bool Runs(AskWindow w) { return T.Until(5000, () => T.Get<TermScreen>(w, "screen").Running); }
    static bool Front(AskWindow w) { return w != null && T.Until(1500, () => w.IsActive && Native.GetForegroundWindow() == w.Handle); }
    // Whether a part of a window can be seen, by which of this program's windows is the upper one at nine places of it. Another program's do
    // not count: a notification or a graphics card's overlay can lie over them all at any moment, and says nothing about their order.
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w, int which);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Edges e);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w, out int process);
    static IntPtr Upper(int x, int y)
    {
        for (IntPtr w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero; w = GetWindow(w, 2))       // 2: the next one below
        {
            int p; Edges e; GetWindowThreadProcessId(w, out p);
            if (p == Environment.ProcessId && IsWindowVisible(w) && GetWindowRect(w, out e) && x >= e.Left && x < e.Right && y >= e.Top && y < e.Bottom) return w;
        }
        return IntPtr.Zero;
    }
    static bool Seen(AskWindow w, string part)
    {
        var e = Part<FrameworkElement>(w, part);
        return Enumerable.Range(0, 9).All(i => { Point p = e.PointToScreen(new Point(e.ActualWidth * (1 + i % 3) / 4, e.ActualHeight * (1 + i / 3) / 4)); return Upper((int)p.X, (int)p.Y) == w.Handle; });
    }
    // After a key or a click of the user's Windows lets a program bring its window to the front. Here nothing is pressed, and an input that
    // moves nothing takes its place. Without it, it would depend on the program in front whether these windows get there.
    [DllImport("user32.dll")] static extern uint SendInput(uint count, byte[] inputs, int size);
    static void Hand() { SendInput(1, new byte[40], 40); }
    // The tray menu's way, and a bot's shortcut.
    static void Open(Settings.Bot b, string text = "") { Hand(); T.Call(tray, "OpenAsk", b, text, IntPtr.Zero, "", false, null, null); Rest(200); }
    static void Shortcut(Settings.Bot b) { Hand(); T.Call(tray, "Pressed", s.Bots.IndexOf(b)); T.Until(5000, () => !T.Get<bool>(tray, "picking")); Rest(200); }

    public static void Run()
    {
        string at = Environment.GetEnvironmentVariable("BASALT_TEST_ASK"), here = T.W + "tray\\";
        if (string.IsNullOrEmpty(at)) { Console.WriteLine("skip  the tray's ways to Quick ask: BASALT_TEST_ASK names no stand-in for the model"); return; }
        if (Directory.Exists(here)) Directory.Delete(here, true); Directory.CreateDirectory(here);
        // The tray follows the stand-in, so that it asks for no Basalt of its own. With its key: the Voice bot is asked something.
        var first = new Settings(here) { UpdateOnStart = false, Show = false, TrayUpdates = Renewal.Off, TermShell = "cmd", Language = T.Language, Theme = T.Theme, Servers = new List<Settings.Remote> { new Settings.Remote("Stand-in", at, "basalt-key") }, Following = at };
        foreach (Settings.Bot b in first.Bots) b.Hotkey = ""; first.Save(); File.WriteAllText(here + "basalt-args.txt", "--port 18863");
        // A voice for it: the stand-in for the program that speaks, which says a text as a tone of its length. Nothing is looked for on GitHub.
        Mouth.Hub = "http://127.0.0.1:9/"; Directory.CreateDirectory(here + "voice\\sherpa"); Directory.CreateDirectory(here + "voice\\kokoro");
        File.Copy(T.P(T.Files, "sherpa-onnx-offline-tts.exe"), here + "voice\\sherpa\\sherpa-onnx-offline-tts.exe");
        foreach (string f in new[] { "model.onnx", "voices.bin", "tokens.txt" }) File.WriteAllText(here + "voice\\kokoro\\" + f, "x");
        foreach (string f in new[] { "lexicon-us-en.txt", "lexicon-gb-en.txt" }) File.WriteAllText(here + "voice\\kokoro\\" + f, "one w ˈ ʌ n\ntwo t ˈ u\nthree θ ɹ ˈ i\nfour f ˈ ɔ ɹ\n");
        Func<string, string, string> line = TermSession.Line; Func<bool> raised = TermSession.Raised; Func<Task<string>> copy = Tray.Selected; string releases = Updater.Releases;
        probe = T.P(T.Files, "ttyprobe.exe"); log = here + "probe.log"; Updater.Releases = "http://127.0.0.1:9/"; Tray.Selected = () => { copies++; return Task.FromResult(selected); };
        TermSession.Line = (shell, nonce) => "\"" + probe + "\" \"" + log + Guid.NewGuid().ToString("N") + "\" say=" + WindowChecks.Hex(WindowChecks.Marks(nonce)) + runs + " raw";
        // Quick ask opens where the mouse is. The user's can go to another screen between two windows here, and in that one's scale the same
        // Left and Top are another place: two windows that are to lie over each other would not. So it stays where it is now.
        Func<System.Drawing.Point> mouse = Ui.Pane.Mouse; System.Drawing.Point now = mouse(); Ui.Pane.Mouse = () => now;
        T.MayFront = true; tray = new Tray(here); s = T.Get<Settings>(tray, "settings"); asks = T.Get<List<AskWindow>>(tray, "asks");
        try { Newer(); Checks(); }
        finally { T.Call(tray, "Quit"); Rest(500); T.MayFront = false; Ui.Pane.Mouse = mouse; TermSession.Line = line; TermSession.Raised = raised; Tray.Selected = copy; Updater.Releases = releases; Lang.Use(T.Language); Shell.Look(T.Theme); }
        T.Check("Exit closes what is open, and the shell in it ends", !Shell.Open<AskWindow>().Any() && asks.Count == 0);
    }

    // The question whether to update the tray, answered with no.
    static string Offered()
    {
        string text = ""; T.Set(tray, "newer", new Renewal.Found("v99.0.0", new Dictionary<string, object>())); var clock = Stopwatch.StartNew();
        var look = new System.Windows.Forms.Timer { Interval = 100 }; look.Tick += (x, e) => { Question q = Shell.Open<Question>().FirstOrDefault(); if (q == null) return; text = string.Join(" ", Wpf.All<TextBlock>(q).Select(b => b.Text)); q.Close(); };
        look.Start(); T.Call(tray, "Offer"); T.Until(3000, () => text != ""); look.Stop(); look.Dispose(); T.Set(tray, "newer", null); return text;
    }

    static void Checks()
    {
        runs = "";
        Settings.Bot helper = s.Bots[0], other = s.Bots[1], term = s.Bots.First(b => b.Kind == Settings.Terminal); string still = Lang.T("A command is still running. Once more closes the terminal and ends it.");
        {
            // ---- the Voice bot's conversation, which stays ----
            Settings.Bot spoken = s.Spoken; T.Call(tray, "ShowVoice", false); Rest(300); AskWindow v = T.Get<AskWindow>(tray, "voice");
            bool there = v != null && v.Kept && v.IsVisible && v.Bot == spoken && asks.Count == 1; Open(helper); bool both = asks.Count == 2 && v.IsVisible && asks.Any(w => w.Bot == helper && w.IsVisible);
            Open(spoken); bool same = T.Get<AskWindow>(tray, "voice") == v && asks.Count == 2; v.Close(); Rest(200); bool away = !v.IsVisible && T.Get<AskWindow>(tray, "voice") == v && asks.Contains(v);
            T.Call(tray, "ShowVoice", false); Rest(300); bool back = v.IsVisible;
            T.Check("the Voice bot has one conversation, in a window beside the other bots'. Closed, it is only put away, and comes back as it was", there && both && same && away && back, there + " " + both + " " + same + " " + away + " " + back);
            v.End(); foreach (AskWindow w in asks.ToArray()) w.Close(); Rest(200);
            T.Check("        until it is ended, as when the tray ends", asks.Count == 0 && T.Get<AskWindow>(tray, "voice") == null, asks.Count);

            // What is said to it is answered without a window: the voice says the answer, and the note by the mouse shows it word by word.
            // In the place of the loudspeakers: it takes as long as the sound is, and no sound comes out.
            Mouth mouth = T.Get<Mouth>(tray, "mouth"); int sounded = 0;
            mouth.Player = (pcm, rate, wanted, cut) => { System.Threading.Interlocked.Increment(ref sounded); for (int ms = pcm.Length * 500 / rate, at = 0; at < ms && !cut(); at += 10) System.Threading.Thread.Sleep(10); return null; };
            string model = Environment.GetEnvironmentVariable("BASALT_TEST_ASK");
            using (var http = new System.Net.Http.HttpClient()) Task.Run(() => http.GetStringAsync(model + "/set?say=" + Uri.EscapeDataString("One two three four. Four three two one."))).Wait();
            var notes = new List<string>(); bool seen = false; Server basalt = T.Get<Server>(tray, "server");
            T.Until(15000, () => basalt.Far != null && basalt.Answers(basalt.Far));     // the tray has looked at the stand-in that it follows
            T.Call(tray, "Spoken", spoken, "Count to four", IntPtr.Zero);
            bool done = T.Until(20000, () =>
            {
                AskWindow w = T.Get<AskWindow>(tray, "voice"); Ui.Toast note = T.Get<Ui.Toast>(tray, "toast");
                seen |= w != null && w.IsVisible;
                string now = note == null ? "" : note.Words + (note.Said.Length > 0 ? " [" + note.Said + "]" : "");
                if (notes.Count == 0 || notes[notes.Count - 1] != now) notes.Add(now);
                return w != null && !w.Answering && sounded > 0 && !mouth.Speaking && now == "" && notes.Count > 4;
            });
            string all = string.Join(" | ", notes); AskWindow kept = T.Get<AskWindow>(tray, "voice");
            T.Check("what is said to the Voice bot is answered without a window: the note by the mouse says what becomes of it, with the question behind that",
                done && !seen && kept != null && notes.Any(x => x.Contains("“Count to four”")) && sounded > 0, done + " " + seen + " " + sounded + " " + all + " / " + (kept == null ? "" : T.Get<TextBlock>(kept, "status").Text));
            T.Check("        then it shows each sentence that the voice says, and moves from word to word with it, and is gone when all is said",
                all.Contains("One two three four. [One]") && all.Contains("One two three four. [four.]") && all.Contains("Four three two one. [Four]") && all.Contains("Four three two one. [one.]")
                && notes.Contains("One two three four. [two]") && notes.IndexOf("One two three four. [two]") < notes.IndexOf("One two three four. [three]") && notes[notes.Count - 1] == "", all);
            using (var http = new System.Net.Http.HttpClient()) Task.Run(() => http.GetStringAsync(model + "/set?say=")).Wait();
            if (kept != null) { T.Get<CheckBox>(kept, "remember").IsChecked = false; kept.End(); } Rest(200);
        }
        {
            // ---- a screenshot ----
            // A part of the real monitor is the test's screen, all of one colour. The clipboard is the test's own.
            Func<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource> grab = Grab.From; Func<List<Shot.Part>> desk = Shot.Desk; Action<IDataObject> board = Shot.Board;
            var on = System.Windows.Forms.Screen.FromPoint(Ui.Pane.Mouse()); var area = new System.Drawing.Rectangle(on.Bounds.X + 60, on.Bounds.Y + 60, 700, 500); var part = new System.Drawing.Rectangle(area.X + 100, area.Y + 100, 200, 120);
            Grab.From = r => { var b = System.Windows.Media.Imaging.BitmapSource.Create(r.Width, r.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, Enumerable.Repeat(new byte[] { 200, 120, 40, 0 }, r.Width * r.Height).SelectMany(x => x).ToArray(), r.Width * 4); b.Freeze(); return b; };
            Shot.Desk = () => new List<Shot.Part> { new Shot.Part { Area = area, Scale = Native.Scale(on.Bounds) } }; IDataObject put = null; Shot.Board = d => put = d;
            Action press = () => { T.Call(tray, "Pressed", s.Bots.Count + 1); Rest(500); };
            press(); Shot first = Shot.Now; int veils = Application.Current.Windows.OfType<Veil>().Count(); press();
            T.Check("the shortcut for a screenshot makes the screen stand still, and a second press is nothing more", first != null && veils == 1 && Shot.Now == first && Application.Current.Windows.OfType<Veil>().Count() == 1, veils);
            if (first != null) { first.Pick(part); first.Act(Shot.Job.Copy); } Rest(300); Ui.Toast note = T.Get<Ui.Toast>(tray, "toast");
            T.Check("Copy puts the picked part on the clipboard, and the note by the mouse says so", put != null && put.GetDataPresent("PNG") && Shot.Now == null && !Application.Current.Windows.OfType<Veil>().Any() && note != null && note.Words == Lang.T("Copied.") && !note.Clicked, note == null ? "" : note.Words);
            s.ShotFolder = T.W + "tray\\shots"; press(); if (Shot.Now != null) { Shot.Now.Pick(part); Shot.Now.Use(Shot.Tool.Line); Shot.Now.Paint(Shot.Colour("#3B9CFF")); Shot.Now.Act(Shot.Job.Save); }
            string[] files = new string[0]; T.Until(5000, () => Directory.Exists(s.ShotFolder) && (files = Directory.GetFiles(s.ShotFolder, "Screenshot *.png")).Length == 1 && note.Words.StartsWith("Saved")); Rest(100);
            T.Check("Save writes it into the folder of the settings, and the note waits for a click that shows it there", files.Length == 1 && new FileInfo(files[0]).Length > 100 && note.Words == Lang.T("Saved {0}. Click to see it in its folder.", Path.GetFileName(files.FirstOrDefault() ?? "")) && note.Clicked, note.Words);
            T.Check("        and the colour that was picked is the one for the next time", s.ShotColour == "#3B9CFF", s.ShotColour);
            string model = Environment.GetEnvironmentVariable("BASALT_TEST_ASK"); Func<string> seen = () => { using (var http = new System.Net.Http.HttpClient()) return Task.Run(() => http.GetStringAsync(model + "/seen")).Result; };
            Server far = T.Get<Server>(tray, "server"); T.Until(15000, () => far.Far != null && far.Answers(far.Far)); s.ShotAsk = "What went wrong here?"; press(); if (Shot.Now != null) { Shot.Now.Pick(part); Shot.Now.Act(Shot.Job.Explain); }
            string went = ""; bool sent = T.Until(8000, () => (went = seen()).Contains("What went wrong here?")); AskWindow about = Note;
            T.Check("Explain opens Quick ask with the bot for it, and asks its question about the picture at once", sent && went.Contains("data:image/png;base64,iVBOR") && about != null && about.Bot == s.Explainer && asks.Count == 1, sent + " " + asks.Count);
            if (about != null) { T.Until(8000, () => !about.Answering); T.Get<CheckBox>(about, "remember").IsChecked = false; about.Close(); } Rest(200);
            // A bot has the shortcut already: the tray cannot take it a second time, which is as if another program had it.
            string was = s.Bots[0].Hotkey; s.Bots[0].Hotkey = "Ctrl+Alt+Shift+F23"; s.ShotKey = "Ctrl+Alt+Shift+F23"; T.Set(tray, "balloonDoes", null); T.Call(tray, "Rekey");
            T.Check("a shortcut for screenshots that the tray does not get is told, with a click to its page", T.Get<bool>(tray, "unshot") && T.Get<Action>(tray, "balloonDoes") != null);
            s.Bots[0].Hotkey = was; s.ShotKey = ""; s.ShotFolder = ""; s.ShotAsk = ""; T.Call(tray, "Rekey"); T.Set(tray, "balloonDoes", null);
            Grab.From = grab; Shot.Desk = desk; Shot.Board = board;
        }
        Open(term); AskWindow t = Term; bool up = Up(t); int id = up ? Pid(t) : 0; Open(helper); AskWindow n = Note;
        T.Check("another bot gets a window of its own beside the one with the terminal, whose shell goes on", up && asks.Count == 2 && n != null && t.IsVisible && n.IsVisible && Term == t && Pid(t) == id && Alive(id), up + " " + asks.Count);
        Open(other); T.Check("        the next bot takes the place of that one, and not of the terminal", asks.Count == 2 && !n.IsVisible && Note.Bot == other && Term == t && Pid(t) == id && Alive(id), asks.Count);
        Open(term, " an error from elsewhere\r\n"); bool front = Front(t);
        T.Check("the Terminal bot opened once more is the same window with the same shell, in front, with the selected text in its question", asks.Count == 2 && Term == t && Pid(t) == id && Part<TextBox>(t, "input").Text == "an error from elsewhere", asks.Count + " " + T.Show(Part<TextBox>(t, "input").Text));
        if (!front) { Console.WriteLine("skip  the tray's shortcuts: Windows did not let the window come to the front"); return; }

        // ---- the shortcuts ----
        Open(term, new string('x', 150000)); T.Check("        of a very long one as much as can be sent with some words on it", Part<TextBox>(t, "input").Text.StartsWith("an error from elsewhere\nxxx") && Math.Abs(Part<TextBox>(t, "input").Text.Length - 98000) < 100, Part<TextBox>(t, "input").Text.Length); Part<TextBox>(t, "input").Text = "";
        selected = "from the terminal"; copies = 0; n = Note; Shortcut(helper);
        T.Check("with the terminal in front, another bot's shortcut opens that bot with what is selected there, and leaves the terminal alone", asks.Count == 2 && copies == 1 && Note != n && Note.Bot == helper && T.Get<string>(Note, "text") == selected && Term == t && Pid(t) == id && Front(Note), asks.Count + " " + copies + " " + T.InFront());
        Note.Left = t.Left; Note.Top = t.Top; Rest(100); bool over = Seen(Note, "who") && !Seen(t, "who");
        Part<TextBox>(t, "input").Text = "Why?"; selected = "from the note"; Shortcut(term);
        T.Check("the Terminal bot's own shortcut brings its window back from behind another one, with what is selected there", copies == 2 && asks.Count == 2 && Term == t && Pid(t) == id && Front(t) && Part<TextBox>(t, "input").Text == "Why?\nfrom the note", T.Show(Part<TextBox>(t, "input").Text) + " " + T.InFront());
        bool under = Seen(t, "who") && Seen(t, "input") && !Note.Topmost; var elsewhere = new Window { Left = 0, Top = 0, Width = 200, Height = 100, ShowInTaskbar = false }; elsewhere.Show(); elsewhere.Activate(); Rest(200); bool lifted = Note.Topmost && !t.Topmost; elsewhere.Close(); Open(term); under &= !Note.Topmost && Front(t); Note.Activate(); Rest(200);
        T.Check("        which lay over it until then, and does again once the user goes on to another window", over && under && lifted && Note.Topmost && Seen(Note, "who"), over + " " + under + " " + lifted + " " + Note.Topmost);
        selected = ""; t.WindowState = WindowState.Minimized; Rest(300); Shortcut(term);
        T.Check("        also when it was minimized", asks.Count == 2 && Term == t && Pid(t) == id && t.WindowState == WindowState.Normal && Front(t), t.WindowState + " " + T.InFront());
        copies = 0; Shortcut(term);
        T.Check("        and in front it closes the window, and the shell ends", copies == 0 && asks.Count == 1 && Term == null && !t.IsVisible && T.Until(5000, () => !Alive(id)), asks.Count + " " + copies);
        Hand(); Note.Activate(); Front(Note); Shortcut(helper); T.Check("        as every bot's does with its own", asks.Count == 0, asks.Count); Open(helper);

        // ---- the pick in a window ----
        Open(term); t = Term; up = Up(t); id = Pid(t); n = Note; Hand(); Part<ComboBox>(n, "who").SelectedIndex = s.Bots.IndexOf(term); Rest(300);
        T.Check("the Terminal bot picked in another window, while it is open: that window stays as it was, and the terminal comes to the front", up && asks.Count == 2 && n.Bot == helper && Part<ComboBox>(n, "who").SelectedIndex == 0 && n.IsVisible && Term == t && Pid(t) == id && Front(t), asks.Count + " " + n.Bot.Name + " " + T.InFront());
        Part<ComboBox>(t, "who").SelectedIndex = s.Bots.IndexOf(other); Rest(300);
        T.Check("        another bot picked in the window with the terminal: that one goes on as this bot's, and takes the other one's place", asks.Count == 1 && asks[0] == t && t.Bot == other && !n.IsVisible && T.Until(5000, () => !Alive(id)), asks.Count + " " + t.Bot.Name);
        Part<ComboBox>(t, "who").SelectedIndex = s.Bots.IndexOf(term); up = Up(t);
        T.Check("        and the Terminal bot picked there again has a terminal again", up && asks.Count == 1 && Term == t);

        // ---- while a command runs ----
        t.Close(); runs = " wait=300 say=" + WindowChecks.Hex("dir\r\nworking"); Open(helper); Open(term); t = Term; up = Up(t) && Runs(t); id = Pid(t); Front(t); Shortcut(term);
        T.Check("while a command runs there, the shortcut only says so the first time", up && Term == t && t.IsVisible && Pid(t) == id && Part<TextBlock>(t, "note").Text == still, up + " " + Part<TextBlock>(t, "note").Text);
        Rest(1300); Shortcut(term); T.Check("        and closes the window the second time", Term == null && !t.IsVisible && T.Until(5000, () => !Alive(id)));
        Open(term); t = Term; up = Up(t) && Runs(t); id = Pid(t); Note.Left = t.Left; Note.Top = t.Top; Note.Activate(); Rest(200); over = Seen(Note, "who") && !Seen(t, "who"); Hand(); T.Get<Ui.Entry>(tray, "botsItem").Perform(); Rest(300);
        T.Check("so does the way to the bots, which closes both windows: first it says so, in front, and nothing is closed", up && over && Seen(t, "who") && Seen(t, "note") && asks.Count == 2 && Pid(t) == id && T.Get<object>(tray, "botsWindow") == null && Part<TextBlock>(t, "note").Text == still && Front(t), asks.Count + " " + up + " " + over + " " + Seen(t, "who") + " " + Seen(t, "note") + " " + Front(t) + " " + T.InFront());
        Rest(1300); Hand(); T.Get<Ui.Entry>(tray, "botsItem").Perform(); Rest(500); var bots = T.Get<BotsWindow>(tray, "botsWindow");
        T.Check("        then it does", asks.Count == 0 && bots != null && bots.IsVisible && T.Until(5000, () => !Alive(id)), asks.Count);
        Open(term); T.Check("        and while the bots are changed, none is asked", asks.Count == 0); if (bots != null) bots.Close();
        runs = ""; Open(helper); Open(term); up = Up(Term);
    }

    // A new version of the tray, which comes while a command runs.
    static void Newer()
    {
        Settings.Bot term = s.Bots.First(b => b.Kind == Settings.Terminal); runs = " wait=300 say=" + WindowChecks.Hex("dir\r\nworking");
        Open(term); AskWindow t = Term; bool up = Up(t) && Runs(t); int id = Pid(t); Action<bool> ready = ends => { T.Call(tray, "Work", "x", (Func<Job, Outcome>)(j => new Outcome { Then = () => { }, Ends = ends }), false); T.Until(3000, () => !T.Get<bool>(tray, "busy")); Rest(200); };
        T.Set(tray, "balloonDoes", null); ready(false);
        T.Check("a new version that is ready while a command runs does not end that: the tray stays, and says how to update it later", up && !T.Get<bool>(tray, "quitting") && tray.Next == null && Term == t && Pid(t) == id && Alive(id) && T.Get<Action>(tray, "balloonDoes") != null, up + " " + T.Get<bool>(tray, "quitting"));
        string asked = Offered(); T.Check("        and the question whether to update says that the command would be ended", asked.Contains(Lang.T("The command that is running in the terminal would be ended.")) && Pid(t) == id, T.Show(asked));
        runs = ""; Rest(1300); Term.Close(); Open(term); up = Up(Term); asked = Offered();
        T.Check("        which it does not while the shell waits", up && asked.Length > 0 && !asked.Contains(Lang.T("The command that is running in the terminal would be ended.")) && !Term.Working, T.Show(asked));
        Term.Close();

        // Under Program Files another process puts the new program in its place, and this tray can go on after that.
        string programs = Place.Programs; Func<string, string[], Func<int, int>> begin = Place.Begin; var raised = new List<string>(); Place.Programs = T.W.TrimEnd('\\'); Place.Begin = (exe, words) => { raised.Add(words[0] + " " + words[1]); return ms => 0; };
        try
        {
            Func<string, bool> take = tag => { var o = T.Call(tray, "Take", new Job(T.W + "tray\\take.log"), new Renewal.Found(tag, new Dictionary<string, object>())) as Outcome; return o != null && o.Then != null && o.Error == null; };
            string asks1 = Offered(); bool first = take("v99.0.0"), second = take("v99.0.0"); string asks2 = Offered(); bool other = take("v99.0.1"); string ask = Lang.T("Windows asks for permission, because BasaltTray is in Program Files.");
            T.Check("a new version that is in its place under Program Files already, and waited for a command, is ready the next time without Windows being asked again", first && second && other && string.Join("|", raised) == "--renew v99.0.0|--renew v99.0.1" && asks1.Contains(ask) && asks2.Length > 0 && !asks2.Contains(ask), string.Join("|", raised) + " " + first + second + other + " " + T.Show(asks2));
        }
        finally { Place.Programs = programs; Place.Begin = begin; T.Set(tray, "placed", null); }
    }
}
