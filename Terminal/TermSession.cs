using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// How a start went. Raised: this program has administrator rights. NoHost: this Windows has no console without a window.
enum TermStart { Started, Raised, NoHost, Failed }

// A shell on a console without a window, for the terminal beside Quick ask. It does not look at what the shell shows: the bytes go
// as they come to the one who started it. Write is the only way in, and nobody else writes to the shell.
sealed class TermSession
{
    const int Most = 256 * 1024;            // bytes that may wait to be typed

    // For the tests: whether this program has administrator rights, and the command line for a shell of the list and its nonce.
    public static Func<bool> Raised = () => Environment.IsPrivilegedProcess;
    public static Func<string, string, string> Line = Command;
    // The folder of the last shell, as the one who reads its marks wrote it down here. The next shell starts there. Only in memory.
    public static string Last { get; set; }

    public Action Ended = () => { };        // the shell ended by itself. On the thread that made the session.
    public string Shell { get; private set; }       // "powershell" or "cmd": the one that was started last
    public string Nonce { get; private set; }       // what its marks carry
    public volatile bool Dropped;           // more came than the shell took, and some of it was left out
    public long Written { get { return Interlocked.Read(ref written); } }      // bytes that Write ever took

    readonly SynchronizationContext ui;
    readonly object gate = new object();    // what a shell shows is handed on under it, so that nothing of it comes after End
    Run now;
    int turn;                               // counts the starts and ends: what belongs to an earlier one is dropped
    long written;

    // One shell with what belongs to it. It is cleared away on a thread of its own, while the session may have the next one already.
    sealed class Run
    {
        public IntPtr Console, Process, Job;
        public int Id;
        public FileStream To, From;
        public Thread Reader, Writer;
        public readonly ManualResetEvent Leave = new ManualResetEvent(false);
        public readonly Queue<byte[]> Queue = new Queue<byte[]>();
        public int Waiting;                 // bytes in the queue and on their way
        public bool Closed, Shut;           // the console is closed; the writer shall end
        public volatile bool Over;          // the shell has ended, or is being ended
        public volatile bool Cleared;       // nothing of it is left
    }

    // Waits for a process by a handle that stays the session's to close.
    sealed class Exit : WaitHandle
    {
        public Exit(IntPtr process) { SafeWaitHandle = new SafeWaitHandle(process, false); }
    }

    // ui: the thread that starts and ends shells here, and that is told when one ended.
    public TermSession(SynchronizationContext ui) { this.ui = ui; }

    // The command line for a shell of the list, or null for any other name. The shell is named by its full path in Windows' own
    // folder: a name alone would also be looked for in the folder of this program and on PATH.
    //
    // Both shells get a prompt that says, around the prompt that they show, that the shell waits and where it is:
    //   ESC ] 133 ; D ; <result> ; <nonce> ESC \      the command before has ended. 0: it went well, 1: it failed, nothing: cmd does not say
    //   ESC ] 9 ; 9 ; <folder> ESC \
    //   ESC ] 133 ; A ; <nonce> ESC \                 the prompt begins
    //   ESC ] 133 ; B ; <nonce> ESC \                 the prompt has ended, and what is typed follows
    // They come in this order, but the console may put sequences of its own between them, such as one for the colour.
    // The nonce is new for each shell. It keeps text that a program only prints, from a file or a web page, from passing for a mark.
    // It does not guard against a program in the shell: that can read the nonce there.
    public static string Command(string shell, string nonce)
    {
        string system = Environment.SystemDirectory;
        if (shell == "cmd")
            return "\"" + Path.Combine(system, "cmd.exe") + "\" /k prompt $e]133;D;;" + nonce + "$e\\$e]9;9;$P$e\\$e]133;A;" + nonce + "$e\\$P$G$e]133;B;" + nonce + "$e\\";
        if (shell != "powershell") return null;
        // PowerShell first runs the user's profile, as in any terminal, and then this. The prompt that is there by then is kept, inside
        // the marks. How the command went is read before anything else changes it, and an error that nobody sees says it again to the
        // kept prompt, which may show it too. The script has no double quote, so it stays one argument as it is, and it is not given
        // encoded: virus scanners take that for an attack.
        string script = "$global:BasaltTrayPrompt = $function:prompt; function global:prompt { $ok = $?; $e = [string][char]27; $n = '" + nonce + "'; "
            + "try { if (-not $ok) { Write-Error 'failed' -ErrorAction Ignore }; $p = -join @(& $global:BasaltTrayPrompt) } catch { $p = 'PS> ' }; "
            + "$e + ']133;D;' + [int](-not $ok) + ';' + $n + $e + '\\' + $e + ']9;9;' + $pwd.ProviderPath + $e + '\\' + $e + ']133;A;' + $n + $e + '\\' + $p + $e + ']133;B;' + $n + $e + '\\' }";
        return "\"" + Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe") + "\" -NoLogo -NoExit -Command \"" + script + "\"";
    }

    // Starts a shell in place of the one before: in this folder, or where the last one was, or in the user's own folder.
    // got is given what the shell shows, as it comes and on a thread of its own. It must not wait for the window. Nothing more is
    // read while it works, so a shell that floods is slowed down by itself.
    public TermStart Start(string shell, string folder, int cols, int rows, Action<byte[], int> got)
    {
        End();
        // A shell that this program starts has its rights. With an administrator's, so would have every command that is put there.
        if (Raised()) return TermStart.Raised;
        string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), line = Line(shell, nonce);
        if (line == null) return TermStart.Failed;

        SafeFileHandle theirIn = null, ourIn = null, ourOut = null, theirOut = null;
        IntPtr console = IntPtr.Zero, job = IntPtr.Zero, list = IntPtr.Zero, jobs = IntPtr.Zero, process = IntPtr.Zero;
        bool listed = false, kept = false;
        try
        {
            if (!Pty.CreatePipe(out theirIn, out ourIn, IntPtr.Zero, 0) || !Pty.CreatePipe(out ourOut, out theirOut, IntPtr.Zero, 0)) return TermStart.Failed;
            try { if (Pty.CreatePseudoConsole(Fit(cols, rows), theirIn, theirOut, 0, out console) != 0) return TermStart.NoHost; }
            catch (EntryPointNotFoundException) { return TermStart.NoHost; }        // Windows before 10 1809
            // The console has its own copies of its two ends. With these open too, its output would never end.
            theirIn.Dispose(); theirOut.Dispose();

            // The job is there before the shell, and the shell is in it from its first moment: nothing that it starts gets away.
            job = Native.KillOnCloseJob(out int loose);
            if (job == IntPtr.Zero || loose != 0) return TermStart.Failed;

            IntPtr size = IntPtr.Zero;
            Pty.InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
            list = Marshal.AllocHGlobal(size);
            jobs = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(jobs, job);
            if (!Pty.InitializeProcThreadAttributeList(list, 2, 0, ref size)) return TermStart.Failed;
            listed = true;
            if (!Pty.UpdateProcThreadAttribute(list, 0, Pty.Console, console, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)
                || !Pty.UpdateProcThreadAttribute(list, 0, Pty.Jobs, jobs, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) return TermStart.Failed;

            // Its input and output are named, as none, and nothing is handed down. Left unnamed, a shell whose host has its own output
            // in a file or a pipe writes there and not on the console.
            var info = new Pty.StartInfo { Size = Marshal.SizeOf(typeof(Pty.StartInfo)), Flags = Pty.UseStdHandles, List = list };
            // A program that is started takes over whether its parent ignores Ctrl+C, and the shell passes that on to all it runs.
            Native.HeedCtrlC();
            Pty.Made made;
            if (!Pty.CreateProcessW(null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, Pty.WithList | Pty.UnicodeEnvironment, IntPtr.Zero, Where(folder), ref info, out made))
                return TermStart.Failed;
            process = made.Process;
            Native.CloseHandle(made.Thread);

            var s = new Run { Console = console, Process = process, Job = job, Id = made.ProcessId };
            s.To = new FileStream(ourIn, FileAccess.Write, 1, false);
            s.From = new FileStream(ourOut, FileAccess.Read, 1, false);
            int mine;
            lock (gate) mine = ++turn;
            if (got == null) got = (b, n) => { };
            s.Reader = new Thread(() => Read(s, mine, got)) { IsBackground = true, Name = "Terminal output" };
            s.Writer = new Thread(() => Type(s)) { IsBackground = true, Name = "Terminal input" };
            now = s; Shell = shell; Nonce = nonce; Dropped = false; kept = true;
            s.Reader.Start();
            s.Writer.Start();
            new Thread(() => Keep(s, mine)) { IsBackground = true, Name = "Terminal end" }.Start();
            return TermStart.Started;
        }
        finally
        {
            if (listed) Pty.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(jobs);
            if (!kept)
            {
                if (console != IntPtr.Zero) Pty.ClosePseudoConsole(console);
                if (job != IntPtr.Zero) { Native.TerminateJobObject(job, 1); Native.CloseHandle(job); }
                if (process != IntPtr.Zero) Native.CloseHandle(process);
                foreach (SafeFileHandle end in new[] { theirIn, ourIn, ourOut, theirOut }) if (end != null) end.Dispose();
            }
        }
    }

    // Types this at the shell. It never waits: when the shell does not take what it was given, more is left out, and Dropped says so.
    public void Write(string text)
    {
        Run s = now;
        if (s == null || s.Over || string.IsNullOrEmpty(text)) return;
        byte[] b = Encoding.UTF8.GetBytes(text);
        lock (s.Queue)
        {
            if (s.Waiting + b.Length > Most) { Dropped = true; return; }
            s.Queue.Enqueue(b);
            s.Waiting += b.Length;
            Monitor.Pulse(s.Queue);
        }
        Interlocked.Add(ref written, b.Length);
    }

    public void Resize(int cols, int rows)
    {
        Run s = now;
        if (s == null) return;
        lock (s) { if (!s.Closed) Pty.ResizePseudoConsole(s.Console, Fit(cols, rows)); }
    }

    // Ends the shell and all it started, without waiting for it: that is done on a thread of the shell's own.
    // Nothing of this shell comes any more once this has returned. For that it waits for the piece that got has in its hands just then,
    // so the caller must not hold what got waits for.
    public void End()
    {
        Run s = now;
        lock (gate) turn++;
        now = null;
        if (s != null) { s.Over = true; s.Leave.Set(); }
    }

    static Pty.Size Fit(int cols, int rows)
    {
        return new Pty.Size { Columns = (short)Math.Max(20, Math.Min(300, cols)), Rows = (short)Math.Max(5, Math.Min(120, rows)) };
    }

    static string Where(string folder)
    {
        foreach (string f in new[] { folder, Last }) if (!string.IsNullOrEmpty(f) && Directory.Exists(f)) return f;
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    // The only thing this thread does with what it reads is to hand it on.
    void Read(Run s, int mine, Action<byte[], int> got)
    {
        var b = new byte[8192];
        try
        {
            int n;
            while ((n = s.From.Read(b, 0, b.Length)) > 0)
                lock (gate) { if (mine == turn) got(b, n); }
        }
        catch (IOException) { }                 // the console is gone
        catch (ObjectDisposedException) { }     // and its pipe was closed here
    }

    // The one place that writes to the shell.
    void Type(Run s)
    {
        while (true)
        {
            byte[] b;
            lock (s.Queue)
            {
                while (s.Queue.Count == 0 && !s.Shut) Monitor.Wait(s.Queue);
                if (s.Shut) return;
                b = s.Queue.Dequeue();
            }
            try { s.To.Write(b, 0, b.Length); s.To.Flush(); }
            catch (IOException) { return; }                 // the console is gone
            catch (ObjectDisposedException) { return; }     // and its pipe was closed here
            lock (s.Queue) s.Waiting -= b.Length;
        }
    }

    // Lives as long as the shell and what belongs to it, and is the only one that closes any of it, so that each is closed once.
    void Keep(Run s, int mine)
    {
        using (var exit = new Exit(s.Process))
        {
            if (WaitHandle.WaitAny(new WaitHandle[] { exit, s.Leave }) == 0)
            {
                // The shell ended by itself. Its output does not end with it, only when the console is closed. What the shell started
                // with a window of its own lives on until the session ends, as it would after a terminal's own shell.
                s.Over = true;
                Close(s);
                s.Reader.Join(2000);
                ui.Post(x => { if (mine == turn) Ended(); }, null);
                s.Leave.WaitOne();
            }
        }
        // Closing the console ends what is on it. The job is for what did not end in time, and for what has no console.
        Close(s);
        s.Reader.Join(2000);
        Native.TerminateJobObject(s.Job, 1);
        lock (s.Queue) { s.Shut = true; Monitor.PulseAll(s.Queue); }
        s.Writer.Join(2000);
        s.To.Dispose();
        s.From.Dispose();
        Native.CloseHandle(s.Process);
        Native.CloseHandle(s.Job);
        s.Leave.Dispose();
        s.Cleared = true;
    }

    // Resize is kept away from a console that is being closed.
    static void Close(Run s)
    {
        lock (s) { if (s.Closed) return; s.Closed = true; }
        Pty.ClosePseudoConsole(s.Console);
    }
}
