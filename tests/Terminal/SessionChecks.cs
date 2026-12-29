using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Text; using System.Text.RegularExpressions; using System.Threading;
// The shell behind the terminal: real cmd and PowerShell on a console without a window, and the stand-in ttyprobe in their place.
// Nothing here reads a screen: the marks and the texts are looked for in the bytes as they came.
static class SessionChecks
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry { public int Size, Usage, Id; public IntPtr Heap; public int Module, Threads, Parent, Priority, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint what, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr all, ref Entry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr all, ref Entry e);
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr told, bool add);
    [DllImport("kernel32.dll")] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool yes);
    [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int kind, IntPtr info, int size, out int used);

    // What the shell shows is kept as it came, by the thread that reads it.
    sealed class Tape
    {
        readonly MemoryStream all = new MemoryStream();
        public void Add(byte[] b, int n) { lock (all) all.Write(b, 0, n); }
        public int Length { get { lock (all) return (int)all.Length; } }
        public string Text { get { lock (all) return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length); } }
        public string Plain { get { return T.Plain(Text); } }
    }
    sealed class Mark { public string Result, Folder, Prompt; }

    static readonly string sys = Environment.SystemDirectory;
    static readonly int me = Process.GetCurrentProcess().Id;

    // Every program that runs now: its number, with its parent's number and its name.
    static Dictionary<int, KeyValuePair<int, string>> Programs()
    {
        var found = new Dictionary<int, KeyValuePair<int, string>>(); IntPtr all = CreateToolhelp32Snapshot(2, 0); var e = new Entry { Size = Marshal.SizeOf(typeof(Entry)) };
        for (bool more = Process32FirstW(all, ref e); more; more = Process32NextW(all, ref e)) found[e.Id] = new KeyValuePair<int, string>(e.Parent, e.Name.ToLowerInvariant());
        Native.CloseHandle(all); return found;
    }
    // The consoles without a window that a program holds. They are its children, and not in the job of the shell.
    static List<int> Hosts(int of) { return Programs().Where(p => p.Value.Key == of && p.Value.Value == "conhost.exe").Select(p => p.Key).ToList(); }
    static List<int> InJob(IntPtr job)
    {
        IntPtr b = Marshal.AllocHGlobal(8 + 8 * 100); int used;
        try { return QueryInformationJobObject(job, 3, b, 8 + 8 * 100, out used) ? Enumerable.Range(0, Marshal.ReadInt32(b, 4)).Select(i => (int)Marshal.ReadIntPtr(b, 8 + 8 * i)).ToList() : new List<int>(); }
        finally { Marshal.FreeHGlobal(b); }
    }
    // A program and all that came from it, by who started whom. Numbers are used again: what ran before these checks is none of it.
    static readonly HashSet<int> older = new HashSet<int>(Programs().Keys);
    static List<int> Under(int of)
    {
        var all = Programs(); var them = new List<int> { of };
        for (int i = 0; i < them.Count; i++) them.AddRange(all.Where(p => p.Value.Key == them[i] && !older.Contains(p.Key) && !them.Contains(p.Key)).Select(p => p.Key).ToList());
        return them.Where(all.ContainsKey).ToList();
    }
    // Ends what a check started and left alive on purpose.
    static void Stop(Dictionary<int, string> them) { var all = Programs(); foreach (var p in them) if (all.ContainsKey(p.Key) && all[p.Key].Value == p.Value) try { using (var x = Process.GetProcessById(p.Key)) x.Kill(); } catch (Exception) { } }
    static Dictionary<int, string> Named(IEnumerable<int> ids) { var all = Programs(); return ids.Where(all.ContainsKey).ToDictionary(i => i, i => all[i].Value); }
    static string Left(Dictionary<int, string> them) { var all = Programs(); return string.Join(" ", them.Where(p => all.ContainsKey(p.Key) && all[p.Key].Value == p.Value).Select(p => p.Value)); }
    static string Names(Dictionary<int, string> them) { return string.Join(" ", them.Values.OrderBy(n => n, StringComparer.Ordinal)); }

    // The whole prompts that came so far, each with what its marks say. The console puts sequences of its own between the marks, for a colour or the cursor.
    static List<Mark> Marks(TermSession s, Tape t)
    {
        string st = Regex.Escape("\x1b\\") + @"(?:\x1b\[[0-?]*[ -/]*[@-~])*", n = s.Nonce;
        return Regex.Matches(t.Text, @"\x1b\]133;D;([^;\x1b]*);" + n + st + @"\x1b\]9;9;([^\x1b]*)" + st + @"\x1b\]133;A;" + n + st + @"(.*?)\x1b\]133;B;" + n + st, RegexOptions.Singleline)
            .Cast<Match>().Select(m => new Mark { Result = m.Groups[1].Value, Folder = m.Groups[2].Value, Prompt = m.Groups[3].Value }).ToList();
    }
    static Mark Last(TermSession s, Tape t) { return Marks(s, t).LastOrDefault() ?? new Mark { Result = "none", Folder = "", Prompt = "" }; }
    // Types a line with Enter and waits for the next prompt.
    static bool Do(TermSession s, Tape t, string line, int ms = 15000) { int before = Marks(s, t).Count; s.Write(line + "\r"); return T.Until(ms, () => Marks(s, t).Count > before); }
    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static string Read(string file) { if (!File.Exists(file)) return ""; using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f, new UTF8Encoding(false))) return r.ReadToEnd(); }
    static string Hex(string s) { return string.Concat(Encoding.UTF8.GetBytes(s).Select(b => b.ToString("x2"))); }
    static object Now(TermSession s) { return T.Get<object>(s, "now"); }

    static string Bare(string shell, string nonce) { return T.Bare(shell, nonce); }

    public static void Run()
    {
        var ui = new System.Windows.Forms.WindowsFormsSynchronizationContext(); int main = Thread.CurrentThread.ManagedThreadId;
        string probe = T.P(T.Files, "ttyprobe.exe"), quiet = T.P(T.Files, "noconsole.exe");
        Func<string, string, string> own = TermSession.Line; Func<bool> raised = TermSession.Raised; var sessions = new List<TermSession>();
        // As a program that ignores Ctrl+C, which one takes over from the one that started it: before each shell again, since a start puts it right.
        Func<TermSession> fresh = () => { SetConsoleCtrlHandler(IntPtr.Zero, true); var x = new TermSession(ui); sessions.Add(x); return x; };
        foreach (string f in Directory.GetFiles(T.W, "*.log").Concat(Directory.GetFiles(T.W, "host.*"))) File.Delete(f);       // of a run before, when the folder was not empty
        try
        {
            // ---- the command lines ----
            string ps = TermSession.Command("powershell", "0123abcd"), cmd = TermSession.Command("cmd", "0123abcd");
            T.Check("the shells are named by their full path in Windows' own folder", ps.StartsWith("\"" + sys + "\\WindowsPowerShell\\v1.0\\powershell.exe\" ") && cmd.StartsWith("\"" + sys + "\\cmd.exe\" "), ps + " " + cmd);
            T.Check("PowerShell gets its prompt as one argument with no quote in it, not encoded, and runs the user's profile", Regex.IsMatch(ps, "^\"[^\"]+\" -NoLogo -NoExit -Command \"[^\"]+[^\"\\\\]\"$") && ps.IndexOf("Encoded", StringComparison.OrdinalIgnoreCase) < 0 && ps.IndexOf("NoProfile", StringComparison.OrdinalIgnoreCase) < 0, ps);
            T.Check("any other name is no shell, and neither is a path", new[] { "pwsh", "CMD", "cmd.exe", sys + "\\cmd.exe", "", null }.All(x => TermSession.Command(x, "0123abcd") == null));
            T.Check("the tests' own shells differ only in leaving out the profile and the user's history of commands", Bare("powershell", "n") != TermSession.Command("powershell", "n") && Bare("cmd", "n").Replace(" /d ", " ") == TermSession.Command("cmd", "n") && Bare("powershell", "n").Replace(" -NoProfile ", " ").Replace(T.Quiet, "") == TermSession.Command("powershell", "n"));

            // ---- the job ----
            int loose; IntPtr job = Native.KillOnCloseJob(out loose); Native.CloseHandle(job);
            T.Check("a job can be made before the program that goes into it", job != IntPtr.Zero && loose == 0, loose);
            using (var p = Process.Start(new ProcessStartInfo(sys + "\\ping.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false }))
            {
                job = Native.KillOnCloseJob(p.Handle, out loose); bool alive = !p.HasExited; Native.CloseHandle(job);
                bool ended = p.WaitForExit(5000); if (!ended) p.Kill();
                T.Check("        and a program that is put into one later still ends when the job is closed", loose == 0 && alive && ended, loose);
            }
            job = Native.KillOnCloseJob(new IntPtr(0x7ffffff0), out loose); Native.CloseHandle(job);
            T.Check("        one that cannot be put in is told with Windows' error", loose == 6, loose);

            // ---- no shell ----
            TermSession.Line = Bare; var tape = new Tape(); var no = fresh(); List<int> hosts = Hosts(me);
            TermSession.Raised = () => true; TermStart how = no.Start("cmd", sys, 80, 25, tape.Add); TermSession.Raised = raised;
            T.Check("with administrator rights no shell is started", how == TermStart.Raised && Now(no) == null && !Hosts(me).Except(hosts).Any(), how);
            TermSession.Line = own; how = no.Start(sys + "\\cmd.exe", sys, 80, 25, tape.Add); TermSession.Line = Bare;
            T.Check("nor one that is not on the list", how == TermStart.Failed && Now(no) == null && !Hosts(me).Except(hosts).Any(), how);
            TermSession.Line = (x, n) => "\"C:\\nope-nope\\shell.exe\" " + n; how = no.Start("cmd", sys, 80, 25, tape.Add); TermSession.Line = Bare;
            T.Check("        a shell that cannot be started leaves nothing behind: no console and no reader", how == TermStart.Failed && Now(no) == null && T.Until(5000, () => !Hosts(me).Except(hosts).Any()), how);
            no.Write("dir\r"); no.Resize(90, 30); no.End(); T.Check("        typing, resizing and ending without a shell do nothing", no.Written == 0 && !no.Dropped && tape.Length == 0);

            // ---- cmd ----
            var c = fresh(); int told = 0; c.Ended = () => told++; tape = new Tape(); hosts = Hosts(me);
            // This program's own variables are other ones than Windows has for the user.
            string path = Environment.GetEnvironmentVariable("PATH"); Environment.SetEnvironmentVariable("PATH", "C:\\nope-nope;" + path); Environment.SetEnvironmentVariable("TK_OWN", "mine");
            // It also has a file open whose handle a program that it starts could take over, and keep open.
            string mine = T.P(T.W, "handed-down.txt"); var file = new FileStream(mine, FileMode.Create, FileAccess.Write, FileShare.Inheritable);
            how = c.Start("cmd", sys, 100, 30, tape.Add); Environment.SetEnvironmentVariable("PATH", path); Environment.SetEnvironmentVariable("TK_OWN", null);
            bool first = T.Until(15000, () => Marks(c, tape).Count == 1); Mark m = Last(c, tape);
            T.Check("cmd starts in the folder, and its prompt comes inside the marks with the nonce: ended (without a result), folder, begin, end", how == TermStart.Started && first && c.Shell == "cmd" && c.Nonce.Length == 32 && m.Result == "" && Same(m.Folder, sys) && Same(m.Prompt, sys + ">"), tape.Text);
            file.Dispose(); string kept = ""; try { File.Delete(mine); } catch (IOException e) { kept = e.Message; }
            T.Check("nothing that this program has open is handed down to the shell: the file can be deleted as soon as it is closed here", first && kept == "" && !File.Exists(mine), kept);
            long before = c.Written; bool done = Do(c, tape, "echo got-%OS%"); Func<string, int> bytes = Encoding.UTF8.GetByteCount;
            T.Check("what is typed arrives and is answered, also while this program's own output is a file", done && tape.Plain.Contains("got-Windows_NT") && c.Written == before + bytes("echo got-%OS%\r"), (Console.IsOutputRedirected ? "" : "this run's output was no file: ") + (done ? "" : tape.Text) + (c.Written - before));
            before = c.Written; Do(c, tape, "set g=Γειά σου"); done = Do(c, tape, "echo [%g%-%g%]");
            T.Check("Greek goes in and comes out as it is, as UTF-8", done && tape.Plain.Contains("[Γειά σου-Γειά σου]") && c.Written == before + bytes("set g=Γειά σου\recho [%g%-%g%]\r") && bytes("Γειά σου") == 15, tape.Plain.Contains("[Γειά σου-Γειά σου]") ? "" : tape.Text);
            // The ^ is not in what cmd answers, so that the answer is told from the line as it was typed.
            Do(c, tape, "if defined TK_OWN (echo it is^-old) else echo it is^-new"); Do(c, tape, "echo [%PATH:~0,12%] [%USERPROFILE%]"); string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            T.Check("its variables are the ones that Windows has for the user now, and not this program's, which can be old", tape.Plain.Contains("it is-new") && !tape.Plain.Contains("it is-old") && !tape.Plain.Contains("[C:\\nope-nope]") && tape.Plain.Contains("[" + user + "]"), Regex.Match(tape.Plain, "it is-\\w+").Value + " " + tape.Plain.Contains("[C:\\nope-nope]"));
            done = Do(c, tape, "cd /d %SystemRoot%\\System32\\drivers"); m = Last(c, tape);
            T.Check("after cd the next prompt names the new folder", done && Same(m.Folder, sys + "\\drivers") && Same(m.Prompt, sys + "\\drivers>"), m.Folder);
            IntPtr shell = T.Get<IntPtr>(Now(c), "Process"); job = T.Get<IntPtr>(Now(c), "Job"); int id = T.Get<int>(Now(c), "Id"); bool inside; IsProcessInJob(shell, job, out inside);
            T.Check("the shell is in a job of its own, alone", inside && InJob(job).SequenceEqual(new[] { id }), Names(Named(InJob(job))));
            int prompts = Marks(c, tape).Count, size = tape.Length; c.Write("ping -t 127.0.0.1\r"); bool runs = T.Until(8000, () => Under(id).Count == 2); T.Until(1500, () => false);
            bool still = Marks(c, tape).Count == prompts && tape.Length > size && Under(id).Count == 2; c.Write("\x03"); bool back = T.Until(8000, () => Marks(c, tape).Count > prompts && Under(id).Count == 1);
            T.Check("Ctrl+C, the byte 3, ends a program that would run on, and the shell waits again", runs && still && back, runs + " " + still + " " + back + " " + Names(Named(Under(id))));
            string log = T.P(T.W, "noconsole.log"), log2 = T.P(T.W, "deaf.log"); done = Do(c, tape, "start \"\" \"" + quiet + "\" \"" + log + "\" wait=600000") && Do(c, tape, "start \"\" /b \"" + probe + "\" \"" + log2 + "\" deaf wait=600000"); c.Write("ping -t 127.0.0.1\r");
            runs = T.Until(8000, () => Under(id).Count == 4 && File.Exists(log) && File.Exists(log2)); T.Until(300, () => false); var its = Named(Under(id).Concat(Hosts(me).Except(hosts)));
            T.Check("what the shell starts is not in its job: here a program that runs, one behind it that does not listen when its console is closed, and one without a console", done && runs && InJob(job).SequenceEqual(new[] { id }) && Names(its) == "cmd.exe conhost.exe noconsole.exe ping.exe ttyprobe.exe", Names(its) + " / " + Names(Named(InJob(job))));
            object run = Now(c); var clock = Stopwatch.StartNew(); c.End(); long took = clock.ElapsedMilliseconds; size = tape.Length;
            bool gone = T.Until(15000, () => Left(its) == "noconsole.exe" && T.Get<bool>(run, "Cleared")); long until = clock.ElapsedMilliseconds;
            T.Check("End does not wait for any of it", took < 500, took + " ms");
            T.Check("and then the shell, its console and all that ran in it are gone. The program without a console, as every one with a window of its own, goes on", gone, Left(its) + " after " + until + " ms"); Stop(its);
            T.Until(400, () => false); T.Check("nothing of an ended shell is handed on any more, and nobody is told that it ended", tape.Length == size && told == 0, (tape.Length - size) + " bytes, told " + told);
            before = c.Written; c.End(); c.Write("dir\r"); c.Resize(90, 30); T.Check("ending once more, typing and resizing after the end do nothing", c.Written == before);

            // ---- PowerShell ----
            var w = fresh(); told = 0; int toldOn = 0, toldAt = 0; tape = new Tape(); w.Ended = () => { told++; toldOn = Thread.CurrentThread.ManagedThreadId; toldAt = tape.Length; }; hosts = Hosts(me);
            how = w.Start("powershell", sys, 100, 30, tape.Add); first = T.Until(30000, () => Marks(w, tape).Count == 1); m = Last(w, tape);
            T.Check("PowerShell's own prompt comes inside the same marks, with how the command before went", how == TermStart.Started && first && w.Shell == "powershell" && m.Result == "0" && Same(m.Folder, sys) && Same(m.Prompt, "PS " + sys + "> "), tape.Text);
            done = Do(w, tape, "'got-' + 6 * 7"); T.Check("what is typed there arrives and is answered", done && tape.Plain.Contains("got-42"), done ? tape.Plain : tape.Text);
            Do(w, tape, "'keeps-' + (Get-PSReadLineOption).HistorySaveStyle"); T.Check("        and nothing of it goes into the user's own history of commands", tape.Plain.Contains("keeps-SaveNothing"));
            done = Do(w, tape, "'<' + 'Γειά σου' * 2 + '|' + 'Γειά σου'.Length + '>'"); T.Check("Greek goes in and comes out as it is", done && tape.Plain.Contains("<Γειά σουΓειά σου|8>"), tape.Plain.Contains("<Γειά σουΓειά σου|8>") ? "" : tape.Text);
            size = tape.Length; Do(w, tape, "Get-Item C:\\nope-nope"); string failed = Last(w, tape).Result; done = Do(w, tape, "cd $env:SystemRoot\\System32\\drivers"); m = Last(w, tape);
            T.Check("a command that failed is told with 1, the next one with 0 and its new folder", done && failed == "1" && m.Result == "0" && Same(m.Folder, sys + "\\drivers") && Same(m.Prompt, "PS " + sys + "\\drivers> "), failed + " " + m.Result + " " + m.Folder + " " + tape.Text.Substring(size));
            Func<string, string> went = line => { Do(w, tape, line); return Last(w, tape).Result; }; string each = went("") + went("if (1 { 2 }") + went("  ") + went("# only words") + went("Clear-History") + went("") + went("1"); prompts = Marks(w, tape).Count; w.Write("ty"); T.Until(300, () => false); w.Write(TermSession.Key("\x03", true)); T.Until(5000, () => Marks(w, tape).Count > prompts); each += Last(w, tape).Result;
            T.Check("that nothing ran is told after an Enter alone, blanks, and Ctrl+C. A line that PowerShell cannot read has failed, and a cleared history changes nothing", each == "-1-00-0-", each);
            // With a Greek keyboard layout the prompt takes the plain byte of Ctrl+R for a letter. A key event works with every layout.
            var foreign = TermSession.Foreign; Func<string, bool, string> keyed = TermSession.Key; TermSession.Foreign = () => true; string search = keyed("\x12", true), esc = keyed("\e", false), others = keyed("\x12", false) + keyed("\r", true) + keyed("\b", true) + keyed("\e[A", true) + keyed("r", true) + keyed("ab", true);
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                w.Write(search); bool opens = T.Until(5000, () => tape.Text.Contains("bck-i-search")); prompts = Marks(w, tape).Count; w.Write(keyed("\x03", true)); bool leaves = T.Until(5000, () => Marks(w, tape).Count > prompts); w.Write("nope-"); T.Until(300, () => false); w.Write(esc); T.Until(300, () => false); Do(w, tape, "'esc-' + 6 * 7");
                T.Check("Ctrl+R, Ctrl+C and Esc are those keys at the prompt with every keyboard layout, also a Greek one", opens && leaves && tape.Plain.Contains("esc-42") && Last(w, tape).Result == "0", opens + " " + leaves + " " + Last(w, tape).Result);
            }
            TermSession.Foreign = () => false; T.Check("        only such keys go as an event, letters only at the prompt, and only for a user who has a layout without Latin letters", search == "\e[0;0;18;1;8;1_\e[0;0;18;0;8;1_" && esc == "\e[27;1;27;1;0;1_\e[27;1;27;0;0;1_" && others == "\x12\r\b\e[Arab" && keyed("\x12", true) == "\x12" && keyed("\e", true) == "\e", T.Show(search + esc + others)); TermSession.Foreign = foreign;
            id = T.Get<int>(Now(w), "Id"); prompts = Marks(w, tape).Count; w.Write("ping -t 127.0.0.1\r"); runs = T.Until(8000, () => Under(id).Count == 2); T.Until(1000, () => false); still = Marks(w, tape).Count == prompts && Under(id).Count == 2;
            w.Write("\x03"); back = T.Until(8000, () => Marks(w, tape).Count > prompts && Under(id).Count == 1); T.Check("Ctrl+C ends a program there too", runs && still && back, runs + " " + still + " " + back);
            w.Resize(90, 28); done = Do(w, tape, "'size=' + $Host.UI.RawUI.WindowSize.Width + 'x' + $Host.UI.RawUI.WindowSize.Height");
            T.Check("a new size reaches the programs on the console", done && tape.Plain.Contains("size=90x28"), tape.Plain.Contains("size=") ? Regex.Match(tape.Plain, @"size=\d+x\d+").Value : tape.Text);
            log = T.P(T.W, "noconsole2.log"); run = Now(w);
            Do(w, tape, "& '" + quiet + "' '" + log + "' wait=600000"); T.Until(8000, () => Under(id).Count == 2 && File.Exists(log)); its = Named(Under(id).Concat(Hosts(me).Except(hosts)));
            w.Write("exit\r"); bool heard = T.Until(15000, () => told == 1); T.Until(400, () => false);
            T.Check("a shell that ends by itself: the session is told once, on its own thread, when the last of the output has come", heard && told == 1 && toldOn == main && toldAt == tape.Length && !Programs().ContainsKey(id), told + " " + (tape.Length - toldAt));
            before = w.Written; w.Write("dir\r"); T.Check("        what is typed after that goes nowhere", w.Written == before);
            T.Check("        its console is closed, and what it started without one goes on", Names(its) == "conhost.exe noconsole.exe powershell.exe" && Left(its) == "noconsole.exe", Names(its) + " / " + Left(its));
            w.End(); gone = T.Until(10000, () => T.Get<bool>(run, "Cleared")); T.Until(300, () => false); T.Check("        also when the session ends, and nobody is told again", gone && told == 1 && Left(its) == "noconsole.exe", Left(its) + " " + told); Stop(its);
            TermSession.Line = (x, n) => Bare(x, n).Replace(" -Command \"", " -Command \"Set-StrictMode -Version Latest; function prompt { 'mine ' + $? + '> ' }; ");
            tape = new Tape(); w.Start("powershell", sys, 100, 30, tape.Add); first = T.Until(30000, () => Marks(w, tape).Count == 1); m = Last(w, tape);
            T.Check("a prompt of the user's own, as a profile makes one, here a strict one, is kept inside the marks", first && m.Prompt == "mine True> " && m.Result == "0" && Same(m.Folder, sys), m.Prompt); TermSession.Line = Bare;
            Do(w, tape, "Get-Item C:\\nope-nope"); m = Last(w, tape); Do(w, tape, "$Error.Count");
            T.Check("        and still learns how the command went, with nothing added to the user's list of errors", m.Prompt == "mine False> " && m.Result == "1" && Last(w, tape).Prompt == "mine True> " && Regex.IsMatch(tape.Plain, @"\n1\n[^\n]*mine True> $"), m.Prompt + " " + Last(w, tape).Prompt + " " + tape.Plain.Substring(Math.Max(0, tape.Plain.Length - 60)));
            string greek = T.P(T.W, "Γειά σου"); Directory.CreateDirectory(greek); done = Do(w, tape, "cd '" + greek + "'");
            T.Check("        a folder with a Greek name is named as it is", done && Same(Last(w, tape).Folder, greek));

            // ---- one session, one shell after the other ----
            string nonce = w.Nonce; run = Now(w); id = T.Get<int>(run, "Id"); TermSession.Last = sys + "\\drivers"; tape = new Tape();
            how = w.Start("cmd", null, 80, 25, tape.Add); first = T.Until(15000, () => Marks(w, tape).Count == 1); m = Last(w, tape);
            T.Check("a start ends the shell before it, and the new one has a nonce of its own", how == TermStart.Started && w.Shell == "cmd" && w.Nonce != nonce && T.Until(10000, () => T.Get<bool>(run, "Cleared") && !Programs().ContainsKey(id)));
            T.Check("without a folder the next shell starts where the last one was", first && Same(m.Folder, sys + "\\drivers"), m.Folder);
            TermSession.Last = "C:\\nope-nope\\gone"; tape = new Tape(); w.Start("cmd", null, 80, 25, tape.Add); first = T.Until(15000, () => Marks(w, tape).Count == 1);
            T.Check("        and in the user's own folder when that one is no longer there", first && Same(Last(w, tape).Folder, user));
            // As a folder on a PC that is off: Windows says after some 20 seconds that it is not there.
            TermSession.Last = sys; TermSession.Exists = f => { Thread.Sleep(6000); return true; }; tape = new Tape(); clock = Stopwatch.StartNew(); w.Start("cmd", null, 80, 25, tape.Add); took = clock.ElapsedMilliseconds; TermSession.Exists = Directory.Exists; first = T.Until(15000, () => Marks(w, tape).Count == 1);
            T.Check("        or does not answer: the start does not wait for it", first && took < 3000 && Same(Last(w, tape).Folder, user), took + " ms");
            TermSession.Last = sys; tape = new Tape(); w.Start("cmd", greek, 80, 25, tape.Add); first = T.Until(15000, () => Marks(w, tape).Count == 1);
            T.Check("        a folder that is named counts before both, here one with a Greek name", first && Same(Last(w, tape).Folder, greek) && Same(Last(w, tape).Prompt, greek + ">"));
            // One that is there, but too long for a program to start in.
            string longest = T.W.TrimEnd('\\'); while (longest.Length < 259) longest += "\\" + new string('l', Math.Min(100, 259 - longest.Length - 1) is int n && 259 - longest.Length - 1 - n == 1 ? n - 1 : n); Directory.CreateDirectory(longest);
            TermSession.Last = longest; tape = new Tape(); how = w.Start("cmd", null, 80, 25, tape.Add); first = T.Until(15000, () => Marks(w, tape).Count == 1);
            T.Check("        or is one that no program can start in, with a path of 259 characters. It is forgotten then, so that the next one starts too", longest.Length == 259 && Directory.Exists(longest) && how == TermStart.Started && first && Same(Last(w, tape).Folder, user) && TermSession.Last == null, longest.Length + " " + how); TermSession.Last = null; w.End();

            // The console's own program ends while a command runs, as after a crash.
            var h = fresh(); told = 0; tape = new Tape(); h.Ended = () => told++; hosts = Hosts(me); h.Start("cmd", sys, 80, 25, tape.Add); T.Until(15000, () => Marks(h, tape).Count == 1); run = Now(h); id = T.Get<int>(run, "Id");
            h.Write("ping -t 127.0.0.1\r"); runs = T.Until(8000, () => Under(id).Count == 2 && tape.Plain.Contains("127.0.0.1:")); its = Named(Under(id)); var its1 = Hosts(me).Except(hosts).ToList();
            if (its1.Count == 1) using (var x = Process.GetProcessById(its1[0])) x.Kill(); clock = Stopwatch.StartNew(); heard = T.Until(6000, () => told == 1); took = clock.ElapsedMilliseconds; T.Until(300, () => false);
            T.Check("when the console itself is gone while a command runs, the session is told so, once, and the shell that nothing reaches any more ends", its1.Count == 1 && runs && heard && told == 1 && T.Until(3000, () => !Programs().ContainsKey(id)), its1.Count + " " + runs + " " + heard + " after " + took + " ms, left " + Left(its));
            h.End(); T.Check("        and what the session holds is cleared away. The program that ran there goes on without a console, as with any console of Windows that is killed", T.Until(8000, () => T.Get<bool>(run, "Cleared")) && Left(its) == "ping.exe", Left(its)); Stop(its);

            // ---- ttyprobe in place of the shell: what a program on the console is given ----
            log = T.P(T.W, "ttyprobe.log"); TermSession.Line = (x, n) => "\"" + probe + "\" \"" + log + "\" say=" + Hex("ready>") + " key line raw";
            var t = fresh(); tape = new Tape(); how = t.Start("cmd", sys, 80, 25, tape.Add); bool ready = T.Until(15000, () => tape.Text.Contains("ready>"));
            t.Write("x"); bool key = T.Until(8000, () => Read(log) == "x");
            T.Check("a program that waits for one key gets it without Enter", how == TermStart.Started && ready && key, T.Show(Read(log)));
            t.Write("Γειά"); T.Until(500, () => false); bool held = Read(log) == "x" && tape.Plain.Contains("Γειά"); t.Write(" σου\r"); bool line = T.Until(8000, () => Read(log) == "xΓειά σου\r\n");
            T.Check("one that asks for a line sees it only at Enter, while the console shows it as it is typed", held && line, held + " " + T.Show(Read(log)));
            string keys = "a\x1b[A\x1b[D\x03\t\x7f\x1bq\r"; t.Write(keys); bool raw = T.Until(8000, () => Read(log).EndsWith(keys));
            T.Check("keys reach a program byte for byte: arrows, Ctrl+C, Tab, Backspace, Alt with a letter, Enter", raw, T.Show(Read(log)));

            // ---- more than the shell takes ----
            before = t.Written; t.Write(new string('z', 256 * 1024 + 1));
            T.Check("more at once than may wait is left out whole, and the session says so", t.Dropped && t.Written == before, t.Written - before);
            t.Dropped = false; var taken = new StringBuilder(); long length = new FileInfo(log).Length; clock = Stopwatch.StartNew();
            for (int i = 0; i < 64; i++) { string piece = new string((char)('a' + i % 26), 16384); before = t.Written; t.Write(piece); if (t.Written > before) taken.Append(piece); }
            took = clock.ElapsedMilliseconds;
            T.Check("a flood is never waited for: what does not fit any more is left out", took < 1000 && t.Dropped && taken.Length >= 16384 && taken.Length < 64 * 16384, took + " ms, taken " + taken.Length);
            bool whole = T.Until(90000, () => new FileInfo(log).Length >= length + taken.Length); clock.Stop();
            T.Check("        and what was taken arrives whole and in its order", whole && Read(log).EndsWith(keys + taken), (new FileInfo(log).Length - length) + " of " + taken.Length + " after " + clock.ElapsedMilliseconds + " ms");
            t.End();

            // ---- ended from both sides at once ----
            TermSession.Line = Bare; var r = fresh(); int late = 0; bool on = false; r.Ended = () => { if (!on) late++; }; var runsAll = new List<object>(); var all = new Dictionary<int, string>();
            for (int i = 0; i < 6; i++)
            {
                hosts = Hosts(me); var seen = new Tape(); r.Start("cmd", sys, 80, 25, seen.Add); on = true; runsAll.Add(Now(r));
                foreach (var p in Named(new[] { T.Get<int>(Now(r), "Id") }.Concat(Hosts(me).Except(hosts)))) all[p.Key] = p.Value;
                if (i % 2 == 0) T.Until(8000, () => Marks(r, seen).Count == 1);
                r.Write("exit\r"); T.Until(i * 25, () => false); on = false; r.End();
            }
            gone = T.Until(15000, () => runsAll.All(x => T.Get<bool>(x, "Cleared")) && Left(all) == ""); T.Until(300, () => false);
            T.Check("a shell that ends by itself while it is ended: each is cleared away once, nobody is told late, nothing is left", gone && late == 0 && all.Count == 12, Left(all) + " late " + late + " of " + all.Count);

            // ---- the program that holds the session is killed ----
            string list = T.P(T.W, "host.txt"); IntPtr net = IntPtr.Zero;
            using (var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "as SessionChecks \"" + T.W.TrimEnd('\\') + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                try
                {
                    net = Native.KillOnCloseJob(host.Handle, out loose);        // whatever happens here, nothing of it outlives this program
                    bool listed = T.Until(40000, () => File.Exists(list) || host.HasExited); its = new Dictionary<int, string>();
                    if (File.Exists(list)) foreach (string l in File.ReadAllLines(list)) its[int.Parse(l.Split(' ')[0])] = l.Split(' ')[1];
                    string had = Left(its); host.Kill(); host.WaitForExit(5000); gone = T.Until(15000, () => Left(its) == "noconsole.exe");
                    T.Check("when the program that holds the session is killed, nothing is left either of the shell, its console and what ran in it", listed && Names(its) == "cmd.exe conhost.exe noconsole.exe ping.exe ping.exe" && had.Split(' ').Length == 5 && gone, Names(its) + " / " + Left(its));
                }
                finally { if (!host.HasExited) host.Kill(); if (net != IntPtr.Zero) { Native.TerminateJobObject(net, 1); Native.CloseHandle(net); } }

            // ---- the recorded streams ----
            var streams = Directory.Exists(T.Streams) ? Directory.GetFiles(T.Streams, "*.bin") : new string[0];
            var named = streams.Where(f => Regex.IsMatch(Encoding.UTF8.GetString(File.ReadAllBytes(f)), @"[\\/]Users[\\/]", RegexOptions.IgnoreCase)).Select(Path.GetFileName).ToList();
            T.Check("the recorded streams are there, and none of them names a user's folder", streams.Length > 0 && named.Count == 0, streams.Length + " " + string.Join(" ", named));
            // One lists the drivers of the PC that it was recorded on. Their names were replaced by others of the same length.
            string drivers = T.Plain(Encoding.UTF8.GetString(File.ReadAllBytes(T.P(T.Streams, "pty-cmd-mark-ctrlfix.bin")))); int from = drivers.IndexOf("dir /b\n"), to = drivers.LastIndexOf("\n", drivers.LastIndexOf(">exit"));
            var names = from < 0 || to < from ? new List<string>() : drivers.Substring(from + 7, to - from - 7).Split('\n').Where(l => l.Trim().Length > 0).ToList(); var real = names.Where(l => !Regex.IsMatch(l, @"^(?:d(?:r(?:i(?:v(?:e(?:r-*)?)?)?)?)?\d+|[a-h]{1,8})(?:\.sys)?$")).ToList();
            T.Check("        and the list of drivers in one of them has made-up names only", names.Count > 500 && real.Count == 0, names.Count + " names, " + real.Count + " real ones");
        }
        finally
        {
            TermSession.Line = own; TermSession.Raised = raised; TermSession.Exists = Directory.Exists; TermSession.Last = null;
            foreach (TermSession x in sessions) x.End();
        }
    }

    // test.exe as SessionChecks <folder>: holds a session whose shell runs a program and has started one without a console, writes down
    // who they are, and waits to be killed.
    public static int Aside(string[] a)
    {
        TermSession.Line = Bare; var s = new TermSession(new SynchronizationContext()); var tape = new Tape(); List<int> hosts = Hosts(me);
        if (s.Start("cmd", sys, 80, 25, tape.Add) != TermStart.Started || !T.Until(15000, () => Marks(s, tape).Count == 1)) return 4;
        int id = T.Get<int>(Now(s), "Id"); string log = T.P(a[0], "noconsole3.log");
        Do(s, tape, "start \"\" \"" + T.P(T.Files, "noconsole.exe") + "\" \"" + log + "\" wait=600000"); Do(s, tape, "start \"\" /b ping -t 127.0.0.1"); s.Write("ping -t 127.0.0.1\r");
        if (!T.Until(8000, () => Under(id).Count == 4 && File.Exists(log))) return 5;
        File.WriteAllLines(T.P(a[0], "host.tmp"), Named(Under(id).Concat(Hosts(me).Except(hosts))).Select(p => p.Key + " " + p.Value)); File.Move(T.P(a[0], "host.tmp"), T.P(a[0], "host.txt"));
        Thread.Sleep(Timeout.Infinite); return 0;
    }
}
