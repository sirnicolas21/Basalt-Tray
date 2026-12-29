using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Text; using System.Text.RegularExpressions; using System.Windows.Forms;
// The terminal bot. test.exe <empty folder> <en|el> <dark|light> [how the names of the classes to run begin]
// Every class here whose name ends in Checks has a static Run: they are run one after the other, in the order of their names. Each part of the
// terminal has its checks in a file of its own. BASALT_TEST_FILES is the folder of the stand-ins, BASALT_TEST_STREAMS that of the recorded streams.
// test.exe as <class> <words>: no test, but a program that one needs beside it. The class's static Aside gets the words, and its number is how this ends.
//
// The streams are what the console without a window of Windows 11 gave, byte for byte, for cmd and Windows PowerShell 5.1 without a profile, 120 x 30,
// started in C:\Windows\System32\drivers\etc. Each line that was typed ended with Enter alone.
//   pty-cmd-ctrlfix        cmd: echo, a dir that fails, errorlevel, set /p and its answer, Greek, chcp, 80 lines, the same through more and q, cd /d C:\Windows,
//                          a resize to 100 x 30, ping and Ctrl+C after 2 s, two more echo, exit
//   pty-cmd                the same from a program that ignores Ctrl+C, which the shell takes over: ping runs on until the console is closed
//   pty-cmd-cc-ctrlfix     cmd: only the ping, Ctrl+C, two echo, exit.  pty-cmd-cc: with Ctrl+C ignored.  pty-cmd-cc-w32: and Ctrl+C sent as a win32-input-mode key
//   pty-cmd-cc-ctrlfix-nostdflag   cmd whose standard handles were not named, under a host with its output in a file: nothing of the shell comes here
//   pty-cmd-gr             cmd: chcp, dir /b, Greek
//   pty-ps-pty-ctrlfix     PowerShell: echo, an error in red, a program that ends with 3, Read-Host and its answer, Greek, the code pages, Write-Host in red,
//                          Write-Progress, ReadKey and a key, 80 lines through more and q, cd, a resize to 100 x 30, ping and Ctrl+C, exit
//   pty-ps-gr-pty          PowerShell: the length of a Greek word, Get-ChildItem -Name, a Greek text, cmd /c dir /b, cmd /c echo in Greek
//   pty-ps-vt-ctrlfix      PowerShell that writes sequences itself: the other screen and back, bracketed paste on and off, a cursor shape, a scroll region,
//                          two questions to the terminal, a colour as 38;2, an OSC that nobody knows, bold, reverse. Then echo, arrow up, Tab after Get-Chi
//   pty-cmd-mark-ctrlfix   cmd with the tray's prompt marks, nonce 00112233445566778899aabbccddeeff: echo hello, cd /d C:\Windows\System32\drivers,
//                          cmd /c exit 5, dir /b (some 500 lines), exit
//   pty-ps-mark-ctrlfix    PowerShell with them and the same nonce: echo hello, cd to that folder, cmd /c exit 5 (result 1), Get-Item of nothing (1),
//                          three lines of Get-ChildItem (0), exit
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static;
    public static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    public static void Set(object o, string f, object v) { o.GetType().GetField(f, F).SetValue(o, v); }
    public static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    public static int Bad; public static string W, Files, Streams, Language, Theme;
    public static string P(params string[] p) { return Path.Combine(p); }
    public static void Check(string what, bool ok, object seen = null) { at = what.Trim(); if (!ok) Bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + Show(seen.ToString()) + "]")); }
    public static bool Until(int ms, Func<bool> done) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; System.Threading.Thread.Sleep(10)) { Application.DoEvents(); if (done()) return true; } return done(); }
    // The shells as the tests start them: without the user's profile, and without what the registry has cmd run first, so that every PC shows the
    // same. PowerShell keeps each line that is typed, for good, among the user's own commands. Here it keeps none, and does not read theirs.
    public const string Quiet = "Set-PSReadLineOption -HistorySaveStyle SaveNothing -HistorySavePath 'C:\\nope-nope\\history.txt'; ";
    public static string Bare(string shell, string nonce)
    {
        string line = TermSession.Command(shell, nonce);
        return line == null ? null : line.Replace("\" -NoLogo ", "\" -NoLogo -NoProfile ").Replace(" -Command \"", " -Command \"" + Quiet).Replace("\" /k ", "\" /d /k ");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int process);
    // A window of these checks never comes to the front, where it would get what the PC's user types meanwhile, but for the few checks
    // that are about just that. Windows is told to refuse it, and whether that holds is watched.
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int kind, HookProc proc, IntPtr module, int thread);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    static readonly HookProc refuse = (code, w, l) => code == 5 && !MayFront ? new IntPtr(1) : CallNextHookEx(IntPtr.Zero, code, w, l);      // 5: a window is about to become the active one
    public static volatile bool MayFront; static volatile string at = "the start"; static readonly List<string> came = new List<string>();
    static void Watch()
    {
        for (bool was = false; ; System.Threading.Thread.Sleep(4))
        {
            int p; IntPtr w = GetForegroundWindow(); GetWindowThreadProcessId(w, out p); bool now = p == Environment.ProcessId;
            if (now && !was && !MayFront) { var b = new StringBuilder(200); GetWindowTextW(w, b, 200); lock (came) came.Add("\"" + b + "\" after \"" + at + "\""); }
            was = now;
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder text, int size);
    // The program whose window is in front, for a check that needs its own there.
    public static string InFront()
    {
        int p; GetWindowThreadProcessId(GetForegroundWindow(), out p); if (p == 0 || p == Environment.ProcessId) return p == 0 ? "nothing in front" : "";
        try { using (Process x = Process.GetProcessById(p)) return "in front: " + x.ProcessName + " " + x.MainWindowTitle + " of " + x.MainModule.FileName; } catch (Exception e) when (e is ArgumentException || e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return "in front: another program"; }
    }
    // What a terminal was sent, readable in one line: \e for the escape character, and not more than 600 characters.
    public static string Show(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s.Length > 600 ? s.Substring(0, 300) + " ... " + s.Substring(s.Length - 300) : s)
            b.Append(c == 27 ? "\\e" : c == '\r' ? "\\r" : c == '\n' ? "\\n" : c == '\t' ? "\\t" : c == 7 ? "\\a" : c < 32 || c == 127 ? "\\x" + ((int)c).ToString("X2") : c.ToString());
        return b.ToString();
    }
    // The same without its escape sequences. It is no screen: what was written over is still in it, and a move to another line is a line break at most.
    public static string Plain(string s) { return Regex.Replace(Regex.Replace(s, @"\x1b\][^\x07\x1b]*(\x07|\x1b\\)|\x1b\[[0-?]*[ -/]*[@-~]|\x1b[^\[\]]", m => m.Value.EndsWith("H") ? "\n" : ""), @"\r?\n", "\n"); }

    [STAThread] static int Main(string[] a)
    {
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Files = Environment.GetEnvironmentVariable("BASALT_TEST_FILES"); Streams = Environment.GetEnvironmentVariable("BASALT_TEST_STREAMS");
        var all = typeof(T).Assembly.GetTypes().Where(t => t.Namespace == null && t.Name.EndsWith("Checks")).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        if (a.Length > 1 && a[0] == "as") return (int)all.First(t => t.Name == a[1]).GetMethod("Aside", F).Invoke(null, new object[] { a.Skip(2).ToArray() });
        W = a[0].TrimEnd('\\') + "\\"; Language = a[1]; Theme = a[2]; Directory.CreateDirectory(W);
        // What is still open when this ends by the clock is in a job that Windows closes with the program: no shell is left behind.
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(int.Parse(Environment.GetEnvironmentVariable("TKLIMIT") ?? "240000")); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true, Name = "watchdog" }.Start();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        Application.ThreadException += (s, e) => { Bad++; Console.WriteLine("FAIL  on the window's thread: " + e.Exception); };
        Lang.Use(Language); Shell.Look(Theme); SetWindowsHookExW(5, refuse, IntPtr.Zero, GetCurrentThreadId()); new System.Threading.Thread(Watch) { IsBackground = true, Name = "front" }.Start();
        foreach (Type t in all.Where(t => a.Length < 4 || a.Skip(3).Any(n => t.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase))))
        {
            Console.WriteLine("---- " + t.Name);
            try { t.GetMethod("Run", F).Invoke(null, null); }
            catch (TargetInvocationException e) { Bad++; Console.WriteLine("FAIL  " + t.Name + " did not get to its end  [" + Show(e.InnerException.ToString()) + "]"); }
        }
        lock (came) Check("no window of these checks came to the front by itself", came.Count == 0, came.Count + ": " + string.Join(", ", came.Take(4)));
        Console.WriteLine(Bad + " failed"); return Bad == 0 ? 0 : 1;
    }
}
