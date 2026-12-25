using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection;
using System.Runtime.InteropServices; using System.Windows.Forms; using System.Drawing;
// The tray's questions. test.exe <no|cancel|exit|menu> <empty folder with settings> <stand-in server>
static class T
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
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
    static Question Open() { return Application.OpenForms.OfType<Question>().FirstOrDefault(q => q.Visible); }
    static void ClickOn(Control c) { PostMessage(c.Handle, 0x201, new IntPtr(1), new IntPtr(5 | 5 << 16)); PostMessage(c.Handle, 0x202, IntPtr.Zero, new IntPtr(5 | 5 << 16)); }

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
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 3f })
            {
                var seen = new List<string>(); bool all = true;
                for (int i = 0; i < texts.Length; i++)
                    using (var w = new Question(texts[i], true))
                    {
                        w.GetType().GetMethod("Arrange", F).Invoke(w, new object[] { scale });
                        var l = w.Controls.OfType<Label>().First(); var b = w.Controls.OfType<Button>().ToArray();
                        int needs = l.GetPreferredSize(new Size(l.Width, 0)).Height, lines = (int)Math.Round(needs / (double)l.Font.Height);
                        int expected = i == 0 || i == 1 ? 5 : i == 2 ? 3 : i == 3 ? -1 : 1;     // -1: longer than the widest window, so it is broken
                        bool ok = needs <= l.Height && w.ClientRectangle.Contains(l.Bounds) && b.All(x => w.ClientRectangle.Contains(x.Bounds)) && l.Bottom <= b[0].Top && (expected < 0 || lines <= expected)
                            && w.ClientSize.Width <= (int)Math.Round((20 + 32 + 14 + 700 + 20) * scale) + 1;
                        all &= ok; seen.Add(i + ": " + w.ClientSize.Width + "x" + w.ClientSize.Height + " lines " + lines + (ok ? "" : " WRONG needs " + needs + " has " + l.Height));
                    }
                Check("at " + scale * 100 + "%: every text has room, a folder name stays in one piece, and the window stays inside its widest size", all, string.Join(", ", seen));
            }
            Console.WriteLine(bad + " failed"); return bad;
        }
        Updater.Releases = B + "/gh/releases/"; Tools.UvRelease = B + "/uv/latest"; ModelPack.Host = B + "/hf/";
        string log = Path.Combine(here, "update.log");
        Func<string> logged = () => File.Exists(log) ? File.ReadAllText(log) : "";
        var tray = new Tray(here);
        Func<string> status = () => Get<ToolStripMenuItem>(tray, "status").Text;
        Func<bool> busy = () => Get<bool>(tray, "busy");
        var menu = Get<NotifyIcon>(tray, "icon").ContextMenuStrip;
        bool came = Wait(() => Open() != null, 30000); Pump(400);
        Question q = Open();
        Check("not installed: the question to download Basalt comes up", came && Answer.Text(q).Contains("Download Basalt"), came ? Answer.Text(q) : status());
        if (!came) { Console.WriteLine(bad + " failed"); return bad; }
        Check("        Windows shows it (not hidden as the message box was), above other windows, and it does not block the tray", !Answer.Hidden(q.Handle) && !q.Modal && (GetWindowLong(q.Handle, -20) & 8) != 0, "hidden " + Answer.Hidden(q.Handle) + ", modal " + q.Modal);
        Check("        it does not take the keyboard from the program that has it", Form.ActiveForm != q, Form.ActiveForm);
        Check("        the menu says what is waited for, and offers Cancel", status() == "Waiting for your answer" && Get<ToolStripMenuItem>(tray, "startStop").Text == "Cancel", status());
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Check("        it is in the middle of the screen where the mouse is, and inside it", screen.Contains(q.Bounds) && Math.Abs(q.Bounds.Left + q.Bounds.Width / 2 - (screen.Left + screen.Width / 2)) < 4, q.Bounds + " in " + screen);
        var label = q.Controls.OfType<Label>().First(); var buttons = q.Controls.OfType<Button>().ToArray();
        Check("        the text and both buttons are inside the window, the text above the buttons", label.GetPreferredSize(new Size(label.Width, 0)).Height <= label.Height && q.ClientRectangle.Contains(label.Bounds) && buttons.All(b => q.ClientRectangle.Contains(b.Bounds)) && label.Bottom < buttons[0].Top && buttons[0].Right < buttons[1].Left,
            q.ClientSize + " text " + label.Bounds + " yes " + buttons[0].Bounds + " no " + buttons[1].Bounds);

        if (mode == "no")
        {
            Answer.Click(q, false); bool done = Wait(() => !busy(), 15000); Pump(300);
            Check("No: nothing is installed, the tray is free again", done && Open() == null && !logged().Contains("Installing") && status() == "Not set up" && !Directory.Exists(Path.Combine(here, "versions")), status() + " | " + logged());
            // A question that follows from a click: it waits for its answer.
            var t = new Timer { Interval = 150 }; string seen = ""; bool yes = true;
            t.Tick += (s, e) => { Question m = Open(); if (m == null) return; seen += (m.Modal ? "modal " : "not-modal ") + (Answer.Hidden(m.Handle) ? "hidden " : "shown ") + (Form.ActiveForm == m ? "" : ""); if (yes) Answer.Click(m, true); else m.Close(); };
            t.Start();
            bool first = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?\n\nA request that is running would be cut off.");
            yes = false; bool second = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?"); t.Stop();
            Check("a question after a click waits for the answer: Yes is yes, and closing the window is a no", first && !second && seen == "modal shown modal shown ", first + " " + second + " " + seen);
        }
        if (mode == "cancel")
        {
            Get<ToolStripMenuItem>(tray, "startStop").PerformClick(); bool done = Wait(() => !busy(), 15000); Pump(300);
            Check("Cancel in the menu takes the question away and ends the work, nothing is installed", done && Open() == null && !logged().Contains("Installing") && status() == "Not set up", status() + " | " + logged());
            Get<ToolStripMenuItem>(tray, "startStop").PerformClick(); bool again = Wait(() => Open() != null, 30000);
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
            Check("Exit while the question waits: the program ends at once, the question goes, and nothing is installed", quitTook >= 0 && quitTook < 3000 && Application.OpenForms.OfType<Question>().Count() == 0 && !logged().Contains("Installing") && !Directory.Exists(Path.Combine(here, "versions")), "exit took " + quitTook + " ms | " + logged());
            Console.WriteLine(bad + " failed"); return bad;
        }
        if (mode == "menu")
        {
            // Under the program's own message loop, as in the real tray. Each step is a moment later than the one before.
            var icon = Get<NotifyIcon>(tray, "icon"); Action open = () => icon.GetType().GetMethod("ShowContextMenu", F).Invoke(icon, null);
            var steps = new Timer { Interval = 600 }; int step = 0; string top = "";
            bool shownNew = false, afterNew = true, shownOld = false, afterOld = false, shownModal = false, afterModal = true, modalAnswer = true, stillAsked = false;
            steps.Tick += (s, e) =>
            {
                step++;
                if (step == 1) open();
                if (step == 2) { shownNew = menu.Visible; top = menu.Items[1].Text; ClickOn(label); }
                if (step == 3) { afterNew = menu.Visible; stillAsked = Open() == q && busy(); menu.Close();
                    label.BeginInvoke((Action)(() => { using (var owner = new Form { TopMost = true }) MessageBox.Show(owner, "old way", "Basalt old", MessageBoxButtons.YesNo); })); }
                if (step == 4) open();
                if (step == 5) { shownOld = menu.Visible; ClickOn(label); }
                if (step == 6) { afterOld = menu.Visible; menu.Close(); AnswerBoxes(); }
                if (step == 7) label.BeginInvoke((Action)(() => modalAnswer = (bool)Call(tray, "Ask", "Restart Basalt now to use the new settings?")));
                if (step == 8) open();
                if (step == 9) { shownModal = menu.Visible; Question m = Application.OpenForms.OfType<Question>().FirstOrDefault(x => x.Modal); if (m != null) ClickOn(m.Controls.OfType<Label>().First()); }
                if (step == 10) { afterModal = menu.Visible; menu.Close(); Question m = Application.OpenForms.OfType<Question>().FirstOrDefault(x => x.Modal); if (m != null) m.Close(); }
                if (step == 11) Answer.Click(q, false);
                if (step == 13) { steps.Stop(); Call(tray, "Quit"); }
            };
            steps.Start(); Application.Run(tray);
            Check("the tray menu, opened while the question waits, closes at a click outside it, and the click answers nothing", shownNew && !afterNew && stillAsked && top == "Waiting for your answer", "opened " + shownNew + ", still open " + afterNew + ", line " + top);
            Check("        the same with a question that waits for its answer", shownModal && !afterModal && !modalAnswer, "opened " + shownModal + ", still open " + afterModal);
            Console.WriteLine("note  with a Windows message box open instead (the old way): menu opened " + shownOld + ", still open after the same click " + afterOld);
            Console.WriteLine(bad + " failed"); return bad;
        }
        Call(tray, "Quit");
        Console.WriteLine(bad + " failed"); return bad;
    }
}
