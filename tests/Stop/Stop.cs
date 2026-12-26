using System; using System.Diagnostics; using System.IO; using System.Linq; using System.Net.NetworkInformation; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
// How Basalt and the tray are ended. test.exe server <folder> <port> <clean|hang|real>, or test.exe tray <folder> [what it opens first, Job for work that runs, or Again for a restart that the end falls into]: a whole tray, to be ended from outside.
// The tray is asked to end while it restarts Basalt, which lets other messages through while Basalt stops: the ask is held
// back until the restart has begun, and arrives inside it.
class Inside : IMessageFilter
{
    readonly IntPtr at; readonly Action then; bool seen;
    public Inside(IntPtr at, Action then) { this.at = at; this.then = then; }
    public bool PreFilterMessage(ref Message m)
    {
        if (seen || m.HWnd != at || m.Msg != 0x8001) return false;
        seen = true; PostMessage(at, 0x8001, IntPtr.Zero, IntPtr.Zero); then(); return true;
    }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
}

static class T
{
    static int bad;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen + "]")); }
    static bool Up(int port) { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port); }
    static bool Wait(Func<bool> f, int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(50); } return f(); }
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern uint GetConsoleProcessList(uint[] list, uint count);

    [STAThread] static int Main(string[] a)
    {
        string folder = a[1].TrimEnd('\\') + "\\"; Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        if (a[0] == "tray") { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Faults.Catch(folder); var tray = new Tray(folder); string open = a.Length > 2 ? a[2] : ""; bool shut = open.EndsWith("-"); open = open.TrimEnd('-'); if (open != "") { var t = new System.Windows.Forms.Timer { Interval = 1500 }; t.Tick += (s, e) => { t.Stop(); if (open == "Menu") { var menu = (Ui.TrayMenu)typeof(Tray).GetField("menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(tray); menu.Open(new System.Drawing.Point(200, 200)); var v = new System.Windows.Forms.Timer { Interval = 800 }; v.Tick += (x, y) => { v.Stop(); if (shut) menu.IsOpen = false; }; v.Start(); return; } if (open == "Again") { var inner = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance; var asked = (NativeWindow)typeof(Tray).GetField("signals", inner).GetValue(tray); Application.AddMessageFilter(new Inside(asked.Handle, () => typeof(Tray).GetMethod("Again", inner).Invoke(tray, null))); return; } if (open == "Job") { typeof(Tray).GetMethod("Work", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(tray, new object[] { "Working", (Func<Job, Outcome>)(j => { while (true) { j.Check(); Thread.Sleep(50); } }), true }); return; } var m = typeof(Tray).GetMethod(open, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); m.Invoke(tray, m.GetParameters().Length == 0 ? null : new object[] { m.GetParameters()[0].ParameterType == typeof(int) ? 0 : (object)false }); if (shut) { var u = new System.Windows.Forms.Timer { Interval = 800 }; u.Tick += (x, y) => { u.Stop(); foreach (Ui.Pane w in System.Windows.Application.Current.Windows.OfType<Ui.Pane>().ToArray()) w.Close(); }; u.Start(); } }; t.Start(); } Application.Run(tray); Console.WriteLine("left by itself " + DateTime.Now.ToString("o")); return 0; }
        new Thread(() => { Thread.Sleep(80000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        int port = int.Parse(a[2]); string mode = a[3], app = folder + "current\\", said = null;
        var server = new Server(folder, new Settings(folder)); server.Exited += l => said = l ?? "(null)"; IntPtr[] std = { GetStdHandle(-10), GetStdHandle(-11), GetStdHandle(-12) };
        for (int round = 1; round <= 2; round++)
        {
            string wrong = server.Start(); bool up = Wait(() => Up(port), 25000); Thread.Sleep(mode == "real" ? 1500 : 300);
            Check("start " + round, wrong == null && up, wrong);
            File.Delete(app + "saved"); var c = Stopwatch.StartNew(); server.Stop(mode == "hang" ? 2500 : 10000); long ms = c.ElapsedMilliseconds; string log = File.ReadAllText(folder + "logs\\basalt.log");
            if (mode == "hang") Check("        one that does not end is ended after the wait, and the log says so", ms > 2400 && ms < 5000 && log.Contains("[server] stopping") && log.Contains("[tray] Basalt did not stop in time"), ms + " ms");
            else Check("        it ends by itself, with its last words in the log", ms < (mode == "real" ? 8000 : 3500) && (mode == "real" || ms > 1400 && File.Exists(app + "saved")) && log.Contains("[server] stopping") && log.Contains("[server] stopped") && !log.Contains("[tray]"), ms + " ms");
            Check("        nothing is left, it is not taken for a crash, and this program goes on as before", !Up(port) && !server.Running && said == null && GetConsoleProcessList(new uint[4], 4) == 0 && std.SequenceEqual(new[] { GetStdHandle(-10), GetStdHandle(-11), GetStdHandle(-12) }), said);
        }
        { server.Start(); Wait(() => Up(port), 25000); foreach (Process p in Process.GetProcessesByName("basalt").Where(p => { try { return p.StartTime > DateTime.Now.AddSeconds(-28) && p.MainModule.FileName.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase); } catch { return false; } })) if (mode != "real") p.Kill(); if (mode != "real") { Wait(() => said != null, 4000); Check("one that dies by itself is still told of", said != null && !server.Running, said); } server.Stop(); server.Stop(); Check("a stop of what has ended does nothing", !server.Running && !Up(port)); }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
