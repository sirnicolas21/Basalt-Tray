using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms; using System.Drawing;
// The tray's questions. test.exe <no|cancel|exit|menu> <empty folder with settings> <stand-in server>
static class T
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, int how);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each f, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    static void AnswerBoxes() { EnumThreadWindows(GetCurrentThreadId(), (h, l) => { var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() == "#32770") PostMessage(h, 0x111, new IntPtr(7), IntPtr.Zero); return true; }, IntPtr.Zero); }
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F, null, a.Select(x => x.GetType()).ToArray(), null).Invoke(o, a); }
    static int bad;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(20); } }
    static bool Wait(Func<bool> done, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); if (done()) return true; System.Threading.Thread.Sleep(30); } return done(); }
    static Question Open() { return Shell.Open<Question>().FirstOrDefault(); }
    [DllImport("user32.dll")] static extern IntPtr GetCapture();
    // A click on it. As Windows does, it goes to the window that has taken hold of the mouse, when one has.
    static void ClickOn(Question q)
    {
        IntPtr to = GetCapture(); if (to == IntPtr.Zero) to = q.Handle; Rectangle w = Where(q), t = Native.Area(to);
        IntPtr at = new IntPtr((w.X + 5 - t.X & 0xFFFF) | (w.Y + 60 - t.Y & 0xFFFF) << 16); PostMessage(to, 0x201, new IntPtr(1), at); PostMessage(to, 0x202, IntPtr.Zero, at);
    }
    [DllImport("user32.dll")] static extern IntPtr GetFocus();
    // To the window of this thread that has its keyboard. What is in front may be the user's.
    static void Press(int key) { IntPtr to = GetFocus(); if (to == IntPtr.Zero) return; PostMessage(to, 0x100, new IntPtr(key), new IntPtr(1)); PostMessage(to, 0x101, new IntPtr(key), new IntPtr(unchecked((int)0xC0000001))); }
    struct Edges { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Edges r);
    static Rectangle Where(Question q) { Edges r; GetWindowRect(q.Handle, out r); return Rectangle.FromLTRB(r.L, r.T, r.R, r.B); }
    // Where a part is in the window, in WPF's units.
    static System.Windows.Rect Of(Question q, string part) { var p = (System.Windows.FrameworkElement)q.FindName(part); return p.TransformToAncestor((System.Windows.Media.Visual)q.Content).TransformBounds(new System.Windows.Rect(p.RenderSize)); }
    static bool Fits(Question q) { var c = (System.Windows.FrameworkElement)q.Content; var all = new System.Windows.Rect(c.RenderSize); System.Windows.Rect t = Of(q, "text"), y = Of(q, "yes"), n = Of(q, "no"); all.Inflate(1, 1); return all.Contains(t) && all.Contains(y) && all.Contains(n) && t.Bottom <= y.Top && y.Right < n.Left; }

    [STAThread] static int Main(string[] a)
    {
        string mode = a[0], here = a.Length > 1 ? a[1].TrimEnd('\\') + "\\" : null, B = a.Length > 2 ? a[2] : null;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(90000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        if (mode == "fit")
        {
            // The window by itself, at every scale: all of the text has room, and a folder name is not broken when the window can be that wide.
            string path = @"D:\basalt\some-folder\bin\Release\net11.0-windows\win-x64\publish\";
            string[] texts = {
                "Basalt is not installed in " + path + " yet.\n\nDownload Basalt v0.11.0 (101 MB) and install it here? uv, which it needs for its Python part, is downloaded too.",
                "Το Basalt δεν είναι ακόμα εγκατεστημένο στον φάκελο " + path + ".\n\nΛήψη του Basalt v0.11.0 (101 MB) και εγκατάσταση εδώ; Γίνεται λήψη και του uv, που χρειάζεται για το κομμάτι του σε Python.",
                "Restart Basalt now to use the new settings?\n\nA request that is running would be cut off.",
                "Remove " + path + @"models\a-very-long-model-file-name-that-goes-on-and-on-and-on-and-on-and-on-and-on-and-on-and-on-and-on-and-on-and-on.basalt?",
                "Ναι;" };
            // WPF itself takes care of the scale, so every monitor that there is does for the rest.
            foreach (Screen screenOf in Screen.AllScreens)
            {
                var seen = new List<string>(); bool all = true;
                for (int i = 0; i < texts.Length; i++)
                    {
                        var w = new Question(texts[i], true); w.Show(); SetWindowPos(w.Handle, IntPtr.Zero, screenOf.WorkingArea.X + 40, screenOf.WorkingArea.Y + 40, 0, 0, 1 | 4 | 16); Pump(120);
                        double needs = Of(w, "text").Height, dpi = GetDpiForWindow(w.Handle) / 96.0; int lines = (int)Math.Round(needs / 20);
                        int expected = i == 0 || i == 1 ? 5 : i == 2 ? 3 : i == 3 ? -1 : 1;     // -1: longer than the widest window, so it is broken
                        bool ok = Fits(w) && (expected < 0 || lines <= expected) && w.ActualWidth <= 20 + 36 + 16 + 700 + 20 + 20 && Math.Abs(dpi - Native.Scale(screenOf.Bounds)) < .01 && Math.Abs(Where(w).Width - w.ActualWidth * dpi) <= 2;
                        all &= ok; seen.Add(i + ": " + w.ActualWidth + "x" + w.ActualHeight + " lines " + lines + " at " + dpi + (ok ? "" : " WRONG")); w.Close();
                    }
                Check("on " + screenOf.DeviceName + ": every text has room, a folder name stays in one piece, and the window stays inside its widest size", all, string.Join(", ", seen));
            }
            Console.WriteLine(bad + " failed"); return bad;
        }
        Updater.Releases = B + "/gh/releases/"; Tools.UvRelease = B + "/uv/latest"; ModelPack.Host = B + "/hf/";
        string log = Path.Combine(here, "update.log");
        Func<string> logged = () => File.Exists(log) ? File.ReadAllText(log) : "";
        var tray = new Tray(here);
        Func<string> status = () => Get<Ui.Entry>(tray, "status").Text;
        Func<bool> busy = () => Get<bool>(tray, "busy");
        var menu = Get<Ui.TrayMenu>(tray, "menu");
        bool came = Wait(() => Open() != null, 30000); Pump(400);
        Question q = Open();
        Check("not installed: the question to download Basalt comes up", came && Answer.Text(q).Contains("Download Basalt"), came ? Answer.Text(q) : status());
        if (!came) { Console.WriteLine(bad + " failed"); return bad; }
        Check("        Windows shows it (not hidden as the message box was), above other windows, and it does not block the tray", !Answer.Hidden(q.Handle) && !q.Modal && (GetWindowLong(q.Handle, -20) & 8) != 0, "hidden " + Answer.Hidden(q.Handle) + ", modal " + q.Modal);
        Check("        it does not take the keyboard from the program that has it", !q.IsActive && GetForegroundWindow() != q.Handle);
        Check("        the menu says what is waited for, and offers Cancel", status() == "Waiting for your answer" && Get<Ui.Entry>(tray, "startStop").Text == "Cancel", status());
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Check("        it is in the middle of the screen where the mouse is, and inside it", screen.Contains(Where(q)) && Math.Abs(Where(q).Left + Where(q).Width / 2 - (screen.Left + screen.Width / 2)) < 4, Where(q) + " in " + screen);
        Check("        the text and both buttons are inside the window, the text above the buttons", Fits(q), q.RenderSize + " text " + Of(q, "text") + " yes " + Of(q, "yes") + " no " + Of(q, "no"));

        if (mode == "no")
        {
            Answer.Click(q, false); bool done = Wait(() => !busy(), 15000); Pump(300);
            Check("No: nothing is installed, the tray is free again", done && Open() == null && !logged().Contains("Installing") && status() == "Not set up" && !Directory.Exists(Path.Combine(here, "versions")), status() + " | " + logged());
            // A question that follows from a click: it waits for its answer.
            var t = new Timer { Interval = 150 }; string seen = ""; bool yes = true;
            t.Tick += (s, e) => { Question m = Open(); if (m == null) return; seen += (m.Modal ? "modal " : "not-modal ") + (Answer.Hidden(m.Handle) ? "hidden " : "shown "); if (yes) Answer.Click(m, true); else m.Close(); };
            t.Start();
            bool first = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?\n\nA request that is running would be cut off.");
            yes = false; bool second = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?"); t.Stop();
            Check("a question after a click waits for the answer: Yes is yes, and closing the window is a no", first && !second && seen == "modal shown modal shown ", first + " " + second + " " + seen);
        }
        if (mode == "cancel")
        {
            Get<Ui.Entry>(tray, "startStop").Perform(); bool done = Wait(() => !busy(), 15000); Pump(300);
            Check("Cancel in the menu takes the question away and ends the work, nothing is installed", done && Open() == null && !logged().Contains("Installing") && status() == "Not set up", status() + " | " + logged());
            Get<Ui.Entry>(tray, "startStop").Perform(); bool again = Wait(() => Open() != null, 30000);
            Check("Start after that asks again", again && status() == "Waiting for your answer", status());
            if (again) { Answer.Click(Open(), false); Wait(() => !busy(), 15000); }
        }
        if (mode == "exit")
        {
            // Under the program's own message loop, as in the real tray: Exit has to end it.
            var go = new Timer { Interval = 300 }; var clock = Stopwatch.StartNew(); long quitTook = -1;
            go.Tick += (s, e) => { go.Stop(); long t0 = clock.ElapsedMilliseconds; Call(tray, "Quit"); quitTook = clock.ElapsedMilliseconds - t0; };
            go.Start(); Application.Run(tray);
            System.Threading.Thread.Sleep(2000);
            Check("Exit while the question waits: the program ends at once, the question goes, and nothing is installed", quitTook >= 0 && quitTook < 3000 && Shell.Open<Question>().Length == 0 && !logged().Contains("Installing") && !Directory.Exists(Path.Combine(here, "versions")), "exit took " + quitTook + " ms | " + logged());
            Console.WriteLine(bad + " failed"); return bad;
        }
        if (mode == "menu")
        {
            // Under the program's own message loop, as in the real tray. Each step is a moment later than the one before.
            // Not where the question is: there a click would be one on the menu.
            var there = Screen.FromPoint(Cursor.Position).WorkingArea; Action open = () => menu.Open(new Point(there.X + 40, there.Y + 40));
            var steps = new Timer { Interval = 600 }; int step = 0; string top = "", marked = null; Form other = null;
            bool inFront = false, shownNew = false, afterNew = true, shownAway = false, afterAway = true, shownKeys = false, afterKeys = true, shownModal = false, afterModal = true, modalAnswer = true, stillAsked = false;
            steps.Tick += (s, e) =>
            {
                step++;
                if (step == 1) open();
                if (step == 2) { shownNew = menu.IsOpen; top = ((Ui.Entry)menu.Items[1]).Text; ClickOn(q); }
                if (step == 3) { afterNew = menu.IsOpen; stillAsked = Open() == q && busy(); menu.IsOpen = false; }
                if (step == 4) open();
                // Another program is taken to the front: a window of another thread, which Windows treats alike.
                if (step == 5)
                {
                    shownAway = menu.IsOpen; uint whose; GetWindowThreadProcessId(GetForegroundWindow(), out whose); inFront = whose == Environment.ProcessId; var made = new System.Threading.ManualResetEvent(false);
                    var life = new System.Threading.Thread(() => { other = new Form { Text = "another program", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(there.X + 700, there.Y + 40, 200, 100) }; other.Shown += (x, y) => made.Set(); Application.Run(other); }) { IsBackground = true };
                    life.SetApartmentState(System.Threading.ApartmentState.STA); life.Start(); made.WaitOne(3000); Native.SetForegroundWindow(other.Handle);
                }
                if (step == 6) { afterAway = menu.IsOpen; menu.IsOpen = false; other.BeginInvoke((Action)other.Close); }
                if (step == 7) open();
                if (step == 8) { shownKeys = menu.IsOpen; Press(0x28); Press(0x28); }
                if (step == 9) { var on = menu.Items.OfType<Ui.Entry>().FirstOrDefault(i => i.IsHighlighted); marked = on == null ? null : on.Text; Press(0x1B); }
                if (step == 10) { afterKeys = menu.IsOpen; menu.IsOpen = false; }
                if (step == 11) q.Dispatcher.BeginInvoke((Action)(() => modalAnswer = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?")));
                if (step == 12) open();
                if (step == 13) { shownModal = menu.IsOpen; Question m = Shell.Open<Question>().FirstOrDefault(x => x.Modal); if (m != null) ClickOn(m); }
                if (step == 14) { afterModal = menu.IsOpen; menu.IsOpen = false; Question m = Shell.Open<Question>().FirstOrDefault(x => x.Modal); if (m != null) m.Close(); }
                if (step == 15) Answer.Click(q, false);
                if (step == 17) { steps.Stop(); Call(tray, "Quit"); }
            };
            steps.Start(); Application.Run(tray);
            Check("the tray menu, opened while the question waits, closes at a click outside it, and the click answers nothing", shownNew && !afterNew && stillAsked && top == "Waiting for your answer", "opened " + shownNew + ", still open " + afterNew + ", line " + top);
            if (!inFront) Console.WriteLine("skip  Windows did not let the test come to the front, so whether another program closes the menu was not tried");
            else Check("        it closes when another program comes to the front", shownAway && !afterAway, "opened " + shownAway + ", still open " + afterAway);
            Check("        the arrow keys go through it, and Escape closes it", shownKeys && marked != null && !afterKeys, "opened " + shownKeys + ", at " + marked + ", still open " + afterKeys);
            Check("        with a question that waits for its answer it closes at a click outside it too", shownModal && !afterModal && !modalAnswer, "opened " + shownModal + ", still open " + afterModal);
            Console.WriteLine(bad + " failed"); return bad;
        }
        Call(tray, "Quit");
        Console.WriteLine(bad + " failed"); return bad;
    }
}
