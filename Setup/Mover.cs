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
static class Mover
{
    public const int Cancelled = 10;        // exit code: the user stopped it
    const string Exe = "BasaltTray.exe";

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

    // ---- with administrator rights ----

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

    static void Dress(string language, string theme) { Lang.Use(language); Shell.Look(theme); }

    // ---- in the tray that starts in the new place ----

    // Takes the user's own settings along, whole. False when that did not work: nothing is cleared then.
    public static bool Arrive(string from, string data)
    {
        try
        {
            Place.Copy(from, data);
            return Place.Files.All(f => !File.Exists(Path.Combine(from, f)) || File.ReadAllBytes(Path.Combine(from, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(data, f))));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    // Removes from the old folder what is in the new one now: the program, the settings, and the installed Basalt. Nothing else:
    // the models, the logs and the user's own files stay. Returns what could not be removed.
    public static List<string> Clear(string from)
    {
        var left = new List<string>();
        Action<string, Action> drop = (name, how) =>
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
        };
        // Another name first: that fails as a whole while a program in there still runs, and nothing is missing then.
        Action<string> folder = f =>
        {
            string gone = f + ".removed";
            if (Directory.Exists(gone)) drop(gone, () => Directory.Delete(gone, true));
            drop(f, () => Directory.Move(f, gone));
            if (Directory.Exists(gone)) drop(gone, () => Directory.Delete(gone, true));
        };
        foreach (string f in new[] { Exe }.Concat(Place.Files).Concat(new[] { "previous-version.txt", "skipped-version.txt" }))
            if (File.Exists(Path.Combine(from, f))) drop(f, () => File.Delete(Path.Combine(from, f)));
        string current = Path.Combine(from, "current"), versions = Path.Combine(from, "versions"), uv = Path.Combine(from, "uv");
        if (Native.IsLink(current)) drop("current", () => Directory.Delete(current));
        if (Directory.Exists(versions) && !Native.IsLink(versions))
        {
            foreach (string v in Directory.GetDirectories(versions).Where(v => Updater.IsVersion(v) && !Native.IsLink(v))) folder(v);
            if (!Directory.EnumerateFileSystemEntries(versions).Any()) drop("versions", () => Directory.Delete(versions));
        }
        if (File.Exists(Path.Combine(uv, "uv.exe")) && !Native.IsLink(uv)) folder(uv);
        return left;
    }
}
