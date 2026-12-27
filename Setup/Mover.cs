using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;

// Moves BasaltTray and its settings into Program Files, where a Windows service belongs: it has every right on this PC, and
// what it runs must not be a file that any program can change. Basalt is not taken along but fetched there anew, with a Python
// of its own, as its files here could have been changed already. The models stay where they are: they are not programs.
//
// Three programs take part, one after the other. The tray closes as with Exit, and its process then asks Windows for permission.
// A second one, with administrator rights, fills the new folder. The first then starts the tray there, which takes over the
// user's settings and clears the old folder. When something goes wrong, the old tray starts again, and nothing is missing there.
//
// To any other folder it goes much the same way (Leave), only that Basalt is taken along. Administrator rights are needed for
// that only when the old folder is in Program Files: the service is removed then, and the folder there is cleared.
static class Mover
{
    public const int Cancelled = 10;        // exit code: the user stopped it
    public const string Gone = "BasaltTray.removed";       // a program file that is out of use, and may still run
    const string Exe = "BasaltTray.exe", Previous = "previous-version.txt", Skipped = "skipped-version.txt";

    // ---- in the process of the tray that has closed ----

    // tag: the Basalt that was in use, or null.
    public static void Go(string root, string tag, string language, string theme)
    {
        string self = Environment.ProcessPath, user = WindowsIdentity.GetCurrent().User.Value;
        Func<int, int> end = null;
        // A window in front: Windows shows its question behind the others when nobody is there who asks.
        WorkWindow.Do(Lang.T("Moving BasaltTray"), null, job =>
        {
            job.Progress(Lang.T("BasaltTray is closed. Windows asks for permission to write to {0}.", Place.Home.TrimEnd('\\')));
            end = Place.Begin(self, new[] { "--move", user, tag ?? "-", language, theme });
            return null;
        });
        bool moved = end != null && end(-1) == 0;
        Place.Start(moved ? Path.Combine(Place.Home, Exe) : self, new[] { moved ? "--moved-from" : "--not-moved", root });
    }

    // To a folder of the user's own, from wherever it is. data: where the settings are. tag: the Basalt that is in use, or null.
    public static void Leave(string root, string data, string to, string tag, string language, string theme)
    {
        string self = Environment.ProcessPath;
        var was = new Dictionary<string, byte[]>();
        bool moved = WorkWindow.Do(Lang.T("Moving BasaltTray"), Place.Log(to, "update.log"), job => Bring(job, self, root, data, to, tag, was)) == 0;
        if (moved && Place.Kept(root))
        {
            // All is ready in the new folder. It is the one in use from the moment that the service is gone.
            bool had = new Service(root).Here;
            Func<int, int> end = null;
            WorkWindow.Do(Lang.T("Moving BasaltTray"), null, job =>
            {
                job.Progress(Lang.T("BasaltTray is closed. Windows asks for permission to clear {0}.", root.TrimEnd('\\')));
                end = Place.Begin(self, new[] { "--leave", language, theme });
                return null;
            });
            moved = end != null && end(-1) == 0 || had && !new Service(root).Here;
            if (moved) Forget(data);
        }
        if (!moved) Undo(was);
        Place.Start(moved ? Path.Combine(to, Exe) : self, new[] { moved ? "--moved-from" : "--not-moved", root });
    }

    // Null when all is in the new folder, else what went wrong. was: what lay there under the names that were written, null for
    // nothing.
    public static string Bring(Job job, string exe, string root, string data, string to, string tag, Dictionary<string, byte[]> was)
    {
        try
        {
            if (tag != null)
            {
                var basalt = new Updater(to);
                job.Progress(Lang.T("Copying Basalt {0}", tag));
                basalt.Adopt(job, root, tag);
                if (!basalt.Put(job, tag, false)) return Lang.T("Basalt {0} could not be installed. Details are in logs\\update.log.", tag);
            }
            job.Check();
            job.Progress(Lang.T("Copying BasaltTray"));
            foreach (string f in new[] { Exe, Skipped }.Concat(Place.Files).Select(f => Path.Combine(to, f))) was[f] = File.Exists(f) ? File.ReadAllBytes(f) : null;
            File.Copy(exe, Path.Combine(to, Exe), true);
            Place.Copy(data, to);
            if (File.Exists(Path.Combine(root, Skipped))) File.Copy(Path.Combine(root, Skipped), Path.Combine(to, Skipped), true);
            return null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { job.Log(e.ToString()); return e.Message; }
    }

    // The new folder's program and settings are again what they were. A Basalt that was taken there stays, for the next try.
    public static void Undo(Dictionary<string, byte[]> was)
    {
        foreach (var f in was)
            try { if (f.Value == null) File.Delete(f.Key); else File.WriteAllBytes(f.Key, f.Value); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    // The settings and logs that a tray in Program Files kept in its user's folder. They are in the new one now.
    static void Forget(string data)
    {
        var left = new List<string>();
        foreach (string f in Place.Files) Drop(left, f, () => File.Delete(Path.Combine(data, f)));
        Logs(left, data);
        if (!Directory.EnumerateFileSystemEntries(data).Any()) Drop(left, data, () => Directory.Delete(data));
    }

    // Why BasaltTray cannot move to this folder, or null.
    public static string Unfit(string root, string to)
    {
        if (Path.GetPathRoot(to).TrimEnd('\\') == to.TrimEnd('\\')) return Lang.T("Pick a folder, not a whole drive.");
        if (Place.Kept(to)) return Place.Kept(root) ? Lang.T("BasaltTray is in Program Files already.")
            : Lang.T("To move to Program Files, turn on “Run Basalt as a Windows service” in the tray menu.");
        foreach (string own in new[] { root.TrimEnd('\\'), Place.Mine })
            if ((Place.Real(to) + "\\").StartsWith(Place.Real(own) + "\\", StringComparison.OrdinalIgnoreCase)) return Lang.T("Pick a folder outside {0}.", own);
        try { using (File.Create(Path.Combine(to, ".basalttray"), 1, FileOptions.DeleteOnClose)) return null; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
    }

    // ---- with administrator rights ----

    // --leave <language> <theme>: BasaltTray has moved out of Program Files.
    public static int Vacate(string[] args, string root)
    {
        if (args.Length != 3 || !Place.Kept(root)) return 1;
        Dress(args[1], args[2]);
        bool service = new Service(root).Here;
        return WorkWindow.Do(Lang.T("Moving BasaltTray"), null, job => Empty(job, root, () => service ? Service.Setup(new[] { "--remove-service" }, root) : 0));
    }

    // Null when the service is gone, else what went wrong. What is not of BasaltTray stays in the folder.
    public static string Empty(Job job, string root, Func<int> remove)
    {
        job.Progress(Lang.T("Removing the Windows service"));
        if (remove() != 0) return Lang.T("The service was not removed. Details are in logs\\service.log.");
        job.Progress(Lang.T("Clearing {0}", root.TrimEnd('\\')));
        var left = new List<string>();
        Clear(left, root, Place.Files);
        foreach (string f in new[] { "python", "uv-cache" }.Select(f => Path.Combine(root, f))) if (Directory.Exists(f) && !Native.IsLink(f)) Folder(left, f);
        Logs(left, root);
        // This program runs from there and cannot delete itself, so Windows does that when the PC starts the next time. Under
        // another name, as BasaltTray may have moved back by then.
        string gone = Path.Combine(root, Gone + ".exe");
        for (int i = 2; File.Exists(gone); i++) gone = Path.Combine(root, Gone + "-" + i + ".exe");
        Drop(left, Exe, () => File.Move(Path.Combine(root, Exe), gone));
        Native.DeleteAtRestart(gone);
        Native.DeleteAtRestart(root.TrimEnd('\\'));       // only when it is empty then
        return null;
    }

    // What of BasaltTray is still in the folder in Program Files that it has left.
    public static List<string> Rest(string root)
    {
        if (!Directory.Exists(root)) return new List<string>();
        return Directory.EnumerateFileSystemEntries(root).Select(Path.GetFileName).Where(f => !f.StartsWith(Gone)).ToList();
    }

    // --move <user> <tag or -> <language> <theme>
    public static int Move(string[] args, string from)
    {
        if (args.Length != 5) return 1;
        Dress(args[3], args[4]);
        return WorkWindow.Do(Lang.T("Moving BasaltTray"), Place.Log(Place.Home, "update.log"), job => Carry(job, Environment.ProcessPath, from, Place.Home, args[2] == "-" ? null : args[2], args[1]));
    }

    // Null when all is done, else what went wrong. What was fetched by then stays, for the next try.
    public static string Carry(Job job, string exe, string from, string to, string tag, string user)
    {
        if (Place.Kept(from)) return Lang.T("BasaltTray is in Program Files already.");
        if (Native.IsLink(to.TrimEnd('\\'))) return Lang.T("{0} is only a link to another folder. Remove it first.", to.TrimEnd('\\'));
        bool fresh = !Directory.Exists(to);
        try
        {
            Directory.CreateDirectory(to);
            Place.Gather(to);
            job.Progress(Lang.T("Copying BasaltTray"));
            Service.Halt(to);
            for (int i = 0; ; i++)
            {
                job.Check();
                try { File.Copy(exe, Path.Combine(to, Exe), true); break; }
                catch (IOException) when (i < 20) { Thread.Sleep(500); }        // the service that ran it is still ending
            }
            if (!Service.Settle(from, to)) return Lang.T("settings.json could not be read.");
            job.Confirm = question => true;         // the user was asked before
            var basalt = new Updater(to);
            string wrong = tag == null ? basalt.Prepare(job, false).Error : basalt.Put(job, tag, false) ? null : Lang.T("Basalt {0} could not be installed. Details are in logs\\update.log.", tag);
            if (wrong != null) return wrong;
            job.Check();
            job.Progress(Lang.T("Installing the Windows service"));
            return Place.Run(Path.Combine(to, Exe), new[] { "--install-service", user }) == 0 ? null : Lang.T("The service was not installed. Details are in logs\\service.log.");
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { job.Log(e.ToString()); return e.Message; }
        catch (OperationCanceledException)
        {
            // The user does not want it after all.
            try { if (fresh) Directory.Delete(to, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            throw;
        }
    }

    // --basalt <tag> <up or back> <language> <theme>: puts this version of Basalt to use in Program Files.
    public static int Basalt(string[] args, string root)
    {
        if (args.Length != 5 || !Place.Kept(root)) return 1;
        Dress(args[3], args[4]);
        return WorkWindow.Do("Basalt " + args[1], Place.Log(root, "update.log"), job => Renew(job, root, args[1], args[2] == "back", new Service(root)));
    }

    public static string Renew(Job job, string root, string tag, bool back, Service service)
    {
        bool stopped = false;
        job.StopServer = () => { if (service.Here && service.Running) { stopped = true; service.Stop(); } job.Check(); };
        try
        {
            if (!new Updater(root).Put(job, tag, back)) return Lang.T("Basalt {0} could not be installed. Details are in logs\\update.log.", tag);
            return Service.Lock(root) ? null : Lang.T("The rights of {0} could not be set. Details are in logs\\service.log.", root.TrimEnd('\\'));
        }
        finally { if (stopped) service.Start(); }
    }

    public static void Dress(string language, string theme) { Lang.Use(language); Shell.Look(theme); }

    // ---- in the tray that starts in the new place ----

    // Takes the user's own settings along, whole. False when that did not work: nothing is cleared then.
    public static bool Arrive(string from, string data)
    {
        try
        {
            Place.Copy(from, data);
            return Same(from, data);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    // The new folder has the settings of the old one already, as Leave put them there.
    public static bool Settled(string from, string root)
    {
        if (string.Equals(Place.Real(from), Place.Real(root), StringComparison.OrdinalIgnoreCase)) return false;
        try { return File.Exists(Path.Combine(root, Place.Files[0])) && (Place.Kept(from) || Same(from, root)); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    static bool Same(string from, string to)
    {
        return Place.Files.All(f => !File.Exists(Path.Combine(from, f)) || File.Exists(Path.Combine(to, f))
            && File.ReadAllBytes(Path.Combine(from, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(to, f))));
    }

    // Removes from the old folder what is in the new one now: the program, the settings, and the installed Basalt. Nothing else:
    // the models, the logs and the user's own files stay. Returns what could not be removed.
    public static List<string> Clear(string from)
    {
        var left = new List<string>();
        Clear(left, from, new[] { Exe }.Concat(Place.Files));
        return left;
    }

    static void Drop(List<string> left, string name, Action how)
    {
        for (int i = 0; ; i++)
        {
            try { how(); return; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (i == 20) { left.Add(name); return; }
                Thread.Sleep(500);      // the program that ran there is still ending
            }
        }
    }

    // Another name first: that fails as a whole while a program in there still runs, and nothing is missing then.
    static void Folder(List<string> left, string f)
    {
        string gone = f + ".removed";
        if (Directory.Exists(gone)) Drop(left, gone, () => Directory.Delete(gone, true));
        Drop(left, f, () => Directory.Move(f, gone));
        if (Directory.Exists(gone)) Drop(left, gone, () => Directory.Delete(gone, true));
    }

    static void Logs(List<string> left, string root)
    {
        string logs = Path.Combine(root, "logs");
        if (!Directory.Exists(logs) || Native.IsLink(logs)) return;
        foreach (string f in Place.Logs) Drop(left, f, () => File.Delete(Path.Combine(logs, f)));
        if (!Directory.EnumerateFileSystemEntries(logs).Any()) Drop(left, logs, () => Directory.Delete(logs));
    }

    // These files, and the Basalt that is installed there.
    static void Clear(List<string> left, string from, IEnumerable<string> files)
    {
        foreach (string f in files.Concat(new[] { Previous, Skipped }))
            if (File.Exists(Path.Combine(from, f))) Drop(left, f, () => File.Delete(Path.Combine(from, f)));
        string current = Path.Combine(from, "current"), versions = Path.Combine(from, "versions"), uv = Path.Combine(from, "uv");
        if (Native.IsLink(current)) Drop(left, "current", () => Directory.Delete(current));
        if (Directory.Exists(versions) && !Native.IsLink(versions))
        {
            foreach (string v in Directory.GetDirectories(versions).Where(v => Updater.IsVersion(v) && !Native.IsLink(v))) Folder(left, v);
            if (!Directory.EnumerateFileSystemEntries(versions).Any()) Drop(left, "versions", () => Directory.Delete(versions));
        }
        if (File.Exists(Path.Combine(uv, "uv.exe")) && !Native.IsLink(uv)) Folder(left, uv);
    }
}
