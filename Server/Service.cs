using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

// Basalt as a Windows service: the server then starts with the PC, before anyone signs in, and goes on when the tray exits.
// Windows starts this same program with --service, and it runs the server the way the tray does, without a window.
// The tray starts and stops the service in place of a server of its own.
// Installing and removing the service needs administrator rights: the tray starts this program once more,
// with --install-service or --remove-service, and Windows asks the user.
class Service
{
    public const string Name = "BasaltServer";
    const int Stopped = 1, Starting = 2, Stopping = 3, Up = 4;
    readonly string root;

    public Service(string root) { this.root = root; }

    static string Exe { get { return Environment.ProcessPath; } }
    static string LogFile(string root) { return Place.Log(root, "service.log"); }

    // ---- what the tray asks and does, without special rights ----

    // The program that the service runs, or null when there is no such service.
    static string Program
    {
        get
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Name))
                {
                    string image = k == null ? null : k.GetValue("ImagePath") as string;
                    // Removed, and only still listed until every program lets go of it.
                    if (image == null || Convert.ToInt32(k.GetValue("DeleteFlag", 0)) != 0) return null;
                    return image.StartsWith("\"") ? image.Split('"')[1] : image.Split(' ')[0];
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException || e is IOException || e is UnauthorizedAccessException || e is InvalidCastException || e is FormatException) { return null; }
        }
    }

    // The service is installed, and it is this program, in this folder, that it runs.
    public virtual bool Here { get { return string.Equals(Program, Exe, StringComparison.OrdinalIgnoreCase); } }

    // The other program that the service runs now. Null when there is no service, or it runs this one.
    public virtual string Elsewhere { get { return Here ? null : Program; } }

    // 0 when Windows does not say, else its number for the state: 1 stopped, 2 starting, 3 stopping, 4 running.
    protected virtual int State
    {
        get
        {
            Status s = default(Status);
            return Open(4, service => QueryServiceStatus(service, out s)) == 0 ? s.State : 0;       // 4: to ask for the status
        }
    }

    // Windows' error number for how the service ended: 0 when it was stopped as asked. -1 when Windows does not say.
    protected virtual int Code
    {
        get
        {
            Status s = default(Status);
            return Open(4, service => QueryServiceStatus(service, out s)) == 0 ? s.ExitCode : -1;
        }
    }

    // 0: it is not stopped, or Windows does not say. 1: someone stopped it. 2: it went away by itself, or did not start.
    public int Ended { get { return State != Stopped ? 0 : Code == 0 ? 1 : 2; } }

    public bool Running { get { int s = State; return s == Starting || s == Up; } }

    // Null when the service runs, else what is wrong.
    public virtual string Start()
    {
        int error = 0;
        for (int i = 0; i < 25; i++)
        {
            error = Open(0x14, service => StartServiceW(service, 0, IntPtr.Zero));       // to start, and to ask
            if (error != 1056 || State != Stopped) break;
            Thread.Sleep(200);      // stopped, and "runs already": the program of its last run is still ending
        }
        if (error == 5 || error == 1060) return Lang.T("Windows does not let this account start or stop the Basalt service.");
        if (error != 0 && error != 1056) return Lang.T("The Basalt service did not start (Windows error {0}).", error);     // 1056: it runs already
        for (int i = 0; i < 100; i++)
        {
            int s = State;
            if (s == Up) return null;
            if (s == Stopped) return Lang.T("The Basalt service did not start.") + " " + Last(LogFile(root));
            Thread.Sleep(100);
        }
        return null;        // still starting: the tray's own look at it says the rest
    }

    public virtual void Stop()
    {
        for (int i = 0; i < 50; i++)
        {
            Status s;
            int error = Open(0x24, service => ControlService(service, 1, out s));       // to stop, and to ask
            if (error == 0) break;
            if (error == 5 || error == 1060) return;        // not allowed, or no such service
            // While it starts or stops, Windows refuses a stop, and under more than one number (seen: 1062, then 1052).
            int state = State;
            if (error != 1061 && state != Starting && state != Stopping) return;      // not running
            Thread.Sleep(200);              // it is asked again
        }
        for (int i = 0; i < 200 && State > Stopped; i++) Thread.Sleep(100);
    }

    // What Basalt wrote last, for when it went away by itself.
    public virtual string LastLine { get { return Last(Place.Log(root, "basalt.log")); } }

    // The accounts and groups that can change what the service would run, apart from the administrators and Windows itself.
    // The folders above count too: whoever may change one of those could put another folder in this one's place.
    public static List<string> Writers(string root)
    {
        List<string> found = Above(root.TrimEnd('\\'));
        string current = Path.Combine(root, "current", "bin");
        if (Directory.Exists(current)) Add(found, new DirectoryInfo(Native.FinalPath(current) ?? current));
        foreach (string file in new[] { Exe, Path.Combine(current, "basalt.exe"), Path.Combine(root, "settings.json"), Path.Combine(root, "basalt-args.txt") })
            if (File.Exists(file)) Add(found, new FileInfo(file));
        return found.Distinct().ToList();
    }

    // The same for one folder and those above it.
    static List<string> Above(string folder)
    {
        var found = new List<string>();
        for (string at = folder; at != null && Place.Kept(at); at = Path.GetDirectoryName(at)) Add(found, new DirectoryInfo(at));
        return found;
    }

    // The folder is under Program Files, and only administrators can put a file there.
    public static bool Closed(string folder) { return Place.Kept(folder) && Above(Place.Real(folder)).Count == 0; }

    static void Add(List<string> found, FileSystemInfo place)
    {
        try
        {
            var kind = typeof(SecurityIdentifier);
            FileSystemSecurity rights = place is DirectoryInfo d ? d.GetAccessControl() : ((FileInfo)place).GetAccessControl();
            // The owner may change the rights, whatever they are.
            var who = new List<IdentityReference> { rights.GetOwner(kind) };
            foreach (FileSystemAccessRule r in rights.GetAccessRules(true, true, kind))
                if (r.AccessControlType == AccessControlType.Allow && ((int)r.FileSystemRights & Changing) != 0) who.Add(r.IdentityReference);
            foreach (SecurityIdentifier s in who.OfType<SecurityIdentifier>())
                if (!Trusted.Contains(s.Value)) found.Add(NameOf(s));
        }
        // Not known is not the same as safe.
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SystemException) { found.Add("unknown"); }
    }

    // To write, add, delete, or change the rights or the owner; and "all" and "write" as an old rule may have them.
    const int Changing = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | 0x10000000 | 0x40000000;

    // The system, the administrators, whoever makes a file (that takes a right to add one), and Windows' own installer.
    static readonly string[] Trusted = { "S-1-5-18", "S-1-5-32-544", "S-1-3-0", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" };

    static string NameOf(SecurityIdentifier s)
    {
        try { return s.Translate(typeof(NTAccount)).Value; }
        catch (Exception e) when (e is IdentityNotMappedException || e is SystemException) { return s.Value; }      // an account that is gone
    }

    // Windows asks the user. True when the service then runs this program.
    public virtual bool Install() { return Place.Raise(300000, "--install-service", WindowsIdentity.GetCurrent().User.Value) == 0 && Here; }

    // Windows asks the user. True when there is no service any more.
    public virtual bool Remove() { return Place.Raise(90000, "--remove-service") == 0 && Program == null; }

    // Windows asks the user. True when the service then has the settings that are in this folder.
    public virtual bool Take(string from) { return Place.Raise(90000, "--take-settings", from) == 0; }

    // Opens the service with the rights asked for and does the work. 0, or Windows' error number.
    static int Open(int rights, Func<IntPtr, bool> work)
    {
        IntPtr manager = OpenSCManagerW(null, null, 1);     // 1: to connect
        if (manager == IntPtr.Zero) return Marshal.GetLastWin32Error();
        try
        {
            IntPtr service = OpenServiceW(manager, Name, rights);
            if (service == IntPtr.Zero) return Marshal.GetLastWin32Error();
            try { return work(service) ? 0 : Marshal.GetLastWin32Error(); }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    static void Note(string root, string text)
    {
        try { File.AppendAllText(Place.Ready(LogFile(root)), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    // The last line of a log, without its time.
    static string Last(string file)
    {
        try
        {
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new StreamReader(s))
            {
                string line = r.ReadToEnd().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                return Regex.Replace(line, @"^(\d{4}-\d\d-\d\d )?\d\d:\d\d:\d\d ", "");
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
    }

    // ---- with administrator rights: installing and removing ----

    // Who may do what with the service: Windows' usual list, and this user may also start and stop it.
    public static string Access(string user)
    {
        return "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)(A;;CCLCSWRPWPLOCRRC;;;" + user + ")";
    }

    // Copies what the service needs of the settings in one folder into its own. False when they cannot be read.
    public static bool Settle(string from, string to)
    {
        Settings s = Settings.Peek(from);
        if (s.Unread) return false;
        string args = Path.Combine(from, "basalt-args.txt"), key = Path.Combine(from, "api-key.txt"), kept = Path.Combine(to, "api-key.txt");
        s.Hand(to);
        if (File.Exists(args)) File.WriteAllText(Path.Combine(to, "basalt-args.txt"), File.ReadAllText(args).Trim() + Environment.NewLine);
        if (s.Share && File.Exists(key)) File.WriteAllText(kept, Server.KeyIn(key)); else File.Delete(kept);
        return true;
    }

    // --take-settings <folder>
    public static int Take(string[] args, string root)
    {
        if (args.Length != 2 || !Place.Kept(root)) return 1;
        try { return Settle(args[1], root) ? 0 : 2; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Note(root, e.Message); return 3; }
    }

    // Stops the service, whichever folder it runs.
    public static Action<string> Halt = root =>
    {
        if (Program == null) return;
        Sc(root, "stop", Name);
        Settled(root);
    };

    static void Settled(string root) { var service = new Service(root); for (int i = 0; i < 200 && service.State > Stopped; i++) Thread.Sleep(100); }

    // Options that name a program, or a file that can name one. The service would run it with every right on this PC, from
    // wherever it is. Returns the first of them in the line, or null.
    public static string Unfit(string args)
    {
        // Without the quotes, which may stand anywhere in a word.
        Match m = Regex.Match(args.Replace("\"", ""), @"(?:^|\s)(--(?:config|vision-exe|engine-bin))(?=[\s=]|$)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string Refuse(string option) { return Lang.T("The Windows service does not take the option {0}, which can name a program anywhere on this PC. Remove it from the options in the settings first.", option); }

    // The links in a folder that lead out of it.
    public static List<string> Astray(string root)
    {
        string here = Native.FinalPath(root.TrimEnd('\\'));
        return new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) != 0,
            ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0
        }.Where(link => !(Native.FinalPath(link) ?? "").StartsWith(here + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // Nobody but administrators may change what is in this folder. A file that was moved here keeps the rights that it had, and
    // whoever owns a file may always change them.
    public static Func<string, bool> Lock = root =>
    {
        string at = root.TrimEnd('\\');
        // icacls goes through links, whatever it is told, and would change the rights of what is there.
        List<string> leading = Astray(root);
        if (leading.Count > 0) { Note(root, "Nothing may lead out of this folder, so remove this link first: " + string.Join(", ", leading)); return false; }
        // Without /C: with it, icacls calls it a success also when it could change nothing.
        return Tool(root, "icacls.exe", at, "/setowner", "*S-1-5-32-544", "/T", "/L", "/Q") == 0
            && Tool(root, "icacls.exe", at, "/reset", "/T", "/L", "/Q") == 0;
    };

    // 0, or the number of the step that failed. Every step is written to service.log.
    public static int Setup(string[] args, string root)
    {
        if (args[0] == "--remove-service")
        {
            Sc(root, "stop", Name);
            Settled(root);
            int deleted = Sc(root, "delete", Name);
            return deleted == 0 || deleted == 1060 ? 0 : 2;       // 1060: there was none
        }
        // The user who asked for it, as Windows numbers users. Nothing else is taken from the command line.
        string user = args.Length > 1 ? args[1] : "";
        // An account of this PC or its domain, or a Microsoft Entra one.
        if (!Regex.IsMatch(user, @"^S-1-(5-21|12-1)(-\d{1,10}){3,5}\z")) { Note(root, "No user was named, so nothing was installed."); return 1; }
        // It has every right on this PC, so it runs only what nobody can change without the user's permission.
        if (!Place.Kept(root)) { Note(root, "Not installed: BasaltTray has to be in Program Files for that."); return 4; }
        if (!Lock(root)) return 5;
        List<string> writers = Writers(root);
        if (writers.Count > 0) { Note(root, "Not installed: this folder can also be changed by " + string.Join(", ", writers) + "."); return 6; }
        string run = "\"" + Exe + "\" --service";
        int made;
        if (Program == null) made = Sc(root, "create", Name, "binPath=", run, "start=", "auto", "DisplayName=", "Basalt server");
        else
        {
            // It ran another folder's program: it is moved here.
            Halt(root);
            made = Sc(root, "config", Name, "binPath=", run, "start=", "auto");
        }
        if (made != 0) return 2;
        Sc(root, "description", Name, "Runs the Basalt server of " + root.TrimEnd('\\') + ". Installed by BasaltTray, which also starts and stops it.");
        // Basalt went away by itself: Windows starts it again after a minute. After the listed actions
        // Windows repeats the last one, so it does that each time, not only twice.
        Sc(root, "failure", Name, "reset=", "86400", "actions=", "restart/60000/restart/60000");
        return Sc(root, "sdset", Name, Access(user)) == 0 ? 0 : 3;
    }

    // Runs Windows' own sc.exe. Its exit code is Windows' error number.
    static int Sc(string root, params string[] words) { return Tool(root, "sc.exe", words); }

    static int Tool(string root, string name, params string[] words)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, name)) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string w in words) info.ArgumentList.Add(w);
        int code = -1;
        try
        {
            using (Process p = Process.Start(info)) if (p.WaitForExit(120000)) code = p.ExitCode;
        }
        catch (Win32Exception) { }
        Note(root, Path.GetFileNameWithoutExtension(name) + " " + string.Join(" ", words) + ": " + (code == 0 ? "done" : code == -1 ? "did not run" : "Windows error " + code));
        return code;
    }

    // ---- run by Windows, as the service ----

    static string folder;
    static Server server;
    static IntPtr handle;
    // Kept here, so that they live as long as Windows may call them.
    static readonly MainProc main = Begin;
    static readonly Handler handler = Control;

    // Returns when the service has stopped. 0, or Windows' error number: 1063 when it was not Windows that started this.
    public static int Host(string root)
    {
        folder = root;
        return StartServiceCtrlDispatcherW(new[] { new Entry { Name = Name, Main = main }, new Entry() }) ? 0 : Marshal.GetLastWin32Error();
    }

    static void Begin(int count, IntPtr words)
    {
        handle = RegisterServiceCtrlHandlerExW(Name, handler, IntPtr.Zero);
        Report(Starting, 0);
        string problem;
        try
        {
            // Settings are read, never written, here: the tray is where they are changed.
            Settings settings = Settings.Peek(folder);
            for (int i = 0; i < 6 && settings.Unread && !settings.Broken; i++) { Thread.Sleep(500); settings = Settings.Peek(folder); }
            server = new Server(folder, settings) { Guarded = true };
            // Ending without a word to Windows makes it start the service again, as it was told at install.
            server.Exited += line => { Note(folder, "Basalt stopped by itself. " + line); Environment.Exit(1); };
            // With the defaults in place of the user's settings, Basalt could be open to the network against their wish.
            string unfit = Unfit(server.Args());
            problem = settings.Unread ? "settings.json could not be read, so Basalt was not started."
                : unfit != null ? "A service does not take " + unfit + " in basalt-args.txt, so Basalt was not started." : server.Start();
        }
        catch (Exception e) { problem = e.Message; }
        if (problem != null) Note(folder, problem);
        Report(problem == null ? Up : Stopped, problem == null ? 0 : 1);
    }

    static int Control(int control, int type, IntPtr data, IntPtr context)
    {
        if (control == 4) return 0;                         // asked how it is
        if (control != 1 && control != 5) return 120;       // 1: stop, 5: Windows shuts down. Nothing else is done here.
        Report(Stopping, 0);
        try { if (server != null) server.Stop(control == 5 ? 3000 : 10000); }      // when Windows shuts down it waits for no one long
        catch (Exception e) { Note(folder, "Stopping: " + e.Message); }      // stopped is reported whatever happens, or Windows would start it again
        Report(Stopped, 0);
        return 0;
    }

    // failure: a number of this program's own, for a start that did not work. The reason is in service.log.
    static void Report(int state, int failure)
    {
        var s = new Status { Type = 0x10, State = state, Accepts = state == Up ? 1 | 4 : 0,      // its own process; takes stop and shutdown
            ExitCode = failure == 0 ? 0 : 1066, OwnExitCode = failure, WaitHint = state == Starting || state == Stopping ? 20000 : 0 };
        SetServiceStatus(handle, ref s);
    }

    // ---- Windows ----

    delegate void MainProc(int count, IntPtr words);
    delegate int Handler(int control, int type, IntPtr data, IntPtr context);

    [StructLayout(LayoutKind.Sequential)]
    struct Status { public int Type, State, Accepts, ExitCode, OwnExitCode, CheckPoint, WaitHint; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry { [MarshalAs(UnmanagedType.LPWStr)] public string Name; public MainProc Main; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenSCManagerW(string machine, string database, int rights);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr OpenServiceW(IntPtr manager, string name, int rights);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool QueryServiceStatus(IntPtr service, out Status status);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool StartServiceW(IntPtr service, int count, IntPtr words);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool ControlService(IntPtr service, int control, out Status status);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool StartServiceCtrlDispatcherW([In] Entry[] table);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr RegisterServiceCtrlHandlerExW(string name, Handler handler, IntPtr context);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetServiceStatus(IntPtr handle, ref Status status);
}
