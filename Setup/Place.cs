using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Where things are. The Basalt folder is the one that the program is in. Under Program Files nothing can be changed without
// administrator rights, which is what a Windows service needs. A tray there keeps what changes day by day, its settings and
// logs, in a folder of its user, and asks Windows for permission when something changes for the service.
static class Place
{
    public static string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static string Mine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BasaltTray");

    // The files that hold the settings.
    public static readonly string[] Files = { "settings.json", "basalt-args.txt", "api-key.txt" };

    // The folder that a Basalt service belongs in.
    public static string Home { get { return Path.Combine(Programs, "BasaltTray") + "\\"; } }

    // Where a folder really is, with links followed.
    public static string Real(string folder)
    {
        string real = Native.FinalPath(folder.TrimEnd('\\')) ?? Path.GetFullPath(folder);
        return real.StartsWith(@"\\?\") ? real.Substring(4) : real;
    }

    // The folder is under Program Files, also when it is reached through a link.
    public static bool Kept(string root) { return Real(root).StartsWith(Programs.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }

    // Where the tray of this Basalt folder keeps its settings and logs.
    public static string Data(string root) { return Kept(root) ? Mine + "\\" : root; }

    // A log of this folder.
    public static string Log(string root, string name) { return Path.Combine(root, "logs", name); }

    // For who writes to it: its folder is there from now on.
    public static string Ready(string log) { Directory.CreateDirectory(Path.GetDirectoryName(log)); return log; }

    public static readonly string[] Logs = { "basalt.log", "update.log", "overlay.log", "service.log", "tray-errors.log" };

    // The logs that an older BasaltTray wrote beside its settings go to the others.
    public static void Gather(string root)
    {
        foreach (string name in Logs)
        {
            string old = Path.Combine(root, name), log = Log(root, name);
            try { if (File.Exists(old) && !File.Exists(log)) File.Move(old, Ready(log)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // in use: next time
        }
    }

    // For a tray that starts under Program Files: its user's folder is made, and takes the settings that lie beside the program
    // when it has none yet, as after someone moved them there.
    public static string Open(string root)
    {
        string data = Data(root);
        if (data == root) return root;
        Directory.CreateDirectory(data);
        if (!File.Exists(Path.Combine(data, Files[0])) && File.Exists(Path.Combine(root, Files[0]))) Copy(root, data);
        return data;
    }

    // Basalt in this folder is all of this folder: under Program Files its Python must not be one from outside, which any program
    // of its user could change.
    public static bool Sound(string root)
    {
        if (!Kept(root)) return true;
        try
        {
            string line = File.ReadLines(Path.Combine(root, "current", ".venv", "pyvenv.cfg")).FirstOrDefault(l => l.StartsWith("home")) ?? "";
            string python = Native.FinalPath(line.Substring(line.IndexOf('=') + 1).Trim()), here = Native.FinalPath(root.TrimEnd('\\'));
            return python != null && here != null && python.StartsWith(here + "\\", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    // Copies the settings from one folder to another.
    public static void Copy(string from, string to)
    {
        foreach (string f in Files) if (File.Exists(Path.Combine(from, f))) File.WriteAllBytes(Path.Combine(to, f), File.ReadAllBytes(Path.Combine(from, f)));
    }

    // Starts a program with administrator rights. Windows asks the user. Null when they said no, else what waits for it: so many ms
    // at most, -1 for as long as it takes. That gives the program's exit code, or -1 when it took longer.
    public static Func<string, string[], Func<int, int>> Begin = (exe, words) =>
    {
        var info = new ProcessStartInfo(exe) { Verb = "runas", UseShellExecute = true };
        foreach (string w in words) info.ArgumentList.Add(w);
        try
        {
            Process p = Process.Start(info);
            return ms => { using (p) return p != null && p.WaitForExit(ms) ? p.ExitCode : -1; };
        }
        catch (Win32Exception) { return null; }
    };

    // The same, and waits. -1: the user said no, or it took too long.
    public static int Raise(int wait, params string[] words)
    {
        Func<int, int> end = Begin(Environment.ProcessPath, words);
        return end == null ? -1 : end(wait);
    }

    // Starts a program with the rights that this one has, and leaves it to itself.
    public static Action<string, string[]> Start = (exe, words) =>
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        foreach (string w in words) info.ArgumentList.Add(w);
        Process.Start(info).Dispose();
    };

    // Runs a program with the rights that this one has, without a window. Its exit code, or -1.
    public static Func<string, string[], int> Run = (exe, words) =>
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string w in words) info.ArgumentList.Add(w);
        try
        {
            using (Process p = Process.Start(info)) return p.WaitForExit(300000) ? p.ExitCode : -1;
        }
        catch (Win32Exception) { return -1; }
    };
}
