using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

// A newer BasaltTray: looks for one on GitHub, and puts it in the place of this one.
//
// That takes no second program. Windows does not let a program that runs be overwritten, but it lets it be renamed. The tray
// closes as with Exit, and its process then gives its own file another name, puts the new one in its place and starts it. It
// waits until the new tray says that it is up. When that one ends before, the old file goes back and is started again.
// Under Program Files the files are changed by this same program with administrator rights, and Windows asks the user.
static class Renewal
{
    public const string Tell = "tell", OnStart = "start", Off = "off";       // what the settings can ask for
    const string Name = "BasaltTray.exe", Fresh = "BasaltTray.new.exe", Old = Mover.Gone + ".exe";

    // GitHub's list of the releases of the repository that the project file names. Empty: there is none to look at.
    public static string Releases = AboutWindow.Home.StartsWith("https://github.com/") ? "https://api.github.com/repos/" + AboutWindow.Home.Substring(19).TrimEnd('/') + "/releases" : "";

    public static Version Own = Full(typeof(Renewal).Assembly.GetName().Version);

    // Only the program as one whole file can be replaced: not a debug build, nor any other that has its .dll beside it.
    // The service, and what puts the old file back, know it under Program Files by its usual name alone.
    public static bool Able = Releases.Length > 0 && !File.Exists(Path.ChangeExtension(Environment.ProcessPath, ".dll"))
        && (!Place.Kept(AppContext.BaseDirectory) || string.Equals(Path.GetFileName(Environment.ProcessPath), Name, StringComparison.OrdinalIgnoreCase));

    public sealed class Found
    {
        public readonly string Tag;
        public readonly Version Number;
        public readonly Dictionary<string, object> Release;
        public Found(string tag, Dictionary<string, object> release) { Tag = tag; Number = Full(Version.Parse(tag.TrimStart('v'))); Release = release; }
        public string Name { get { return Tag.TrimStart('v'); } }
        public string Page { get { return AboutWindow.Home + "/releases/tag/" + Tag; } }
    }

    // 0.1 and 0.1.0.0 are the same version.
    static Version Full(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }

    static Dictionary<string, object> Asset(Dictionary<string, object> release) { return Web.Asset(release, n => n == "basalttray.exe"); }

    // The newest release that is newer than this program, or null. Those that are marked as a pre-release count too, which GitHub's
    // own "latest" leaves out: so far every release is one. One without the program in it is not finished yet.
    public static Found Newest()
    {
        var all = Json.Read(Web.GetText(Releases + "?per_page=30")) as List<object> ?? throw new JsonException("The JSON is not a list.");
        return all.OfType<Dictionary<string, object>>()
            .Where(r => Web.Value(r, "tag_name") is string tag && Regex.IsMatch(tag, @"^v?\d{1,9}(\.\d{1,9}){1,3}\z") && !Equals(Web.Value(r, "draft"), true) && Asset(r) != null)
            .Select(r => new Found((string)Web.Value(r, "tag_name"), r)).Where(f => f.Number > Own).OrderByDescending(f => f.Number).FirstOrDefault();
    }

    // What can go wrong with that.
    public static bool Lost(Exception e) { return e is HttpRequestException || e is JsonException || e is IOException; }

    // The same for the start of the tray: right after sign-in the network may not be up yet.
    public static Found Newest(Job job)
    {
        for (int i = 0; ; i++)
        {
            job.Check();
            try { return Newest(); }
            catch (HttpRequestException e) when (e.StatusCode == null && i < 2) { Thread.Sleep(4000); }
        }
    }

    // Downloads it, checked, into the folder. It has to be BasaltTray in the version that its release has: one that calls itself
    // older would be replaced again at every start.
    public static string Fetch(Job job, Found f, string folder)
    {
        string file = Path.Combine(folder, Fresh);
        job.Progress(Lang.T("Downloading BasaltTray {0}", f.Name));
        Web.Fetch(Asset(f.Release), file, job, p => { });
        FileVersionInfo v = FileVersionInfo.GetVersionInfo(file);
        if (v.ProductName != "Basalt Tray" || !Version.TryParse(v.FileVersion, out Version says) || Full(says) != f.Number)
        {
            File.Delete(file);
            throw new IOException(Lang.T("The file in release {0} is not BasaltTray {1}, so it was not installed.", f.Tag, f.Name));
        }
        job.Log("Downloaded BasaltTray " + f.Name + ". Checksum OK.");
        return file;
    }

    static string Aside(string exe) { return Path.Combine(Path.GetDirectoryName(exe), Old); }

    // An antivirus program may still look at a file that is new, or a program that ran from it may still be ending.
    static void Patiently(Action what)
    {
        for (int i = 0; ; i++)
        {
            try { what(); return; }
            catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && i < 20) { Thread.Sleep(250); }
        }
    }

    // Puts the new file in the place of the program, which may run. That one has the other name from then on.
    public static void Swap(string exe, string fresh)
    {
        string old = Aside(exe);
        if (File.Exists(old))
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Basalt as a service still runs from it.
                int i = 2;
                while (File.Exists(Numbered(old, i))) i++;
                File.Move(old, Numbered(old, i));
                Native.DeleteAtRestart(Numbered(old, i));
            }
        }
        Patiently(() => File.Move(exe, old));
        try { Patiently(() => File.Move(fresh, exe)); }
        catch (Exception) { File.Move(old, exe); throw; }
    }

    static string Numbered(string old, int i) { return Path.ChangeExtension(old, null) + "-" + i + ".exe"; }

    // The program that was there before is in its place again.
    public static void Back(string exe)
    {
        Patiently(() => File.Delete(exe));
        Patiently(() => File.Move(Aside(exe), exe));
    }

    // Removes what an update left behind. Under Program Files Windows does that when the PC starts the next time.
    public static void Tidy(string folder)
    {
        if (Place.Kept(folder)) return;
        foreach (string f in Directory.GetFiles(folder, Mover.Gone + "*.exe"))
            try { Patiently(() => File.Delete(f)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // in use: at the next start
    }

    // ---- in the process of the tray that has closed ----

    // fresh: the new file. Null: it is in its place already, under Program Files.
    public static void Go(string exe, string fresh, string tag, string log, string language, string theme)
    {
        var job = new Job(log);
        bool there = fresh == null;
        try
        {
            if (!there) Swap(exe, fresh);
            there = true;
            if (Comes(exe, "--updated", Own.ToString())) return;
            job.Log("BasaltTray " + tag + " ended before it was up, so " + Own + " goes back.");
            if (fresh != null) Back(exe);
            else if (!Ask(exe, tag, language, theme)) return;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { job.Log((there ? "Putting it back: " : "Replacing the file: ") + e.Message); }
        Place.Start(exe, new[] { "--not-updated", tag });
    }

    static bool Ask(string exe, string tag, string language, string theme)
    {
        return WorkWindow.Do(Lang.T("Updating BasaltTray"), null, job =>
        {
            job.Progress(Lang.T("BasaltTray {0} did not start. Windows asks for permission to put {1} back.", tag.TrimStart('v'), Own));
            Func<int, int> end = Place.Begin(Aside(exe), new[] { "--renew-back" });
            return end != null && end(-1) == 0 ? null : Lang.T("The old BasaltTray was not put back. It is {0}, and has to be named BasaltTray.exe again.", Aside(exe));
        }) == 0;
    }

    public static string Signal = @"Local\BasaltTray.Up", Single = "BasaltTray.SingleInstance";

    // Starts the new tray and waits until it is up. False: Windows did not start it, or it ended before.
    public static bool Comes(string exe, params string[] words)
    {
        using (var up = new EventWaitHandle(false, EventResetMode.ManualReset, Signal))
        {
            up.Reset();
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
            foreach (string w in words) info.ArgumentList.Add(w);
            Process p;
            try { p = Process.Start(info); }
            catch (Win32Exception) { return false; }
            using (p)
                // As long as it takes: without the .NET that it needs, Windows shows a message that the user has to close.
                while (!up.WaitOne(200))
                    if (p.HasExited)
                    {
                        // It also ends when a BasaltTray runs already, that the user started meanwhile.
                        if (!Mutex.TryOpenExisting(Single, out Mutex other)) return up.WaitOne(0);
                        other.Dispose();
                        return true;
                    }
            return true;
        }
    }

    // ---- in the new tray ----

    // Tells the old one, which waits for it, that this one is up.
    public static void Up()
    {
        if (EventWaitHandle.TryOpenExisting(Signal, out EventWaitHandle up)) using (up) up.Set();
    }

    // ---- with administrator rights ----

    // --renew <tag> <language> <theme>
    public static int Raised(string[] args, string root)
    {
        if (args.Length != 4 || !Place.Kept(root)) return 1;
        Mover.Dress(args[2], args[3]);
        return WorkWindow.Do(Lang.T("Updating BasaltTray"), Place.Log(root, "update.log"), job => Renew(job, Environment.ProcessPath, root, args[1]));
    }

    // Null when the new file is in its place, else what went wrong. It is fetched here once more, as what a tray without these
    // rights has fetched could have been changed. The service runs on from the old file until it is started the next time.
    public static string Renew(Job job, string exe, string root, string tag)
    {
        Found f = Newest(job);
        if (f == null || f.Tag != tag) return Lang.T("Release {0} was not found.", tag);
        string fresh = Fetch(job, f, root);
        if (!Service.Lock(root))
        {
            File.Delete(fresh);
            return Lang.T("The rights of {0} could not be set. Details are in logs\\service.log.", root.TrimEnd('\\'));
        }
        job.Check();
        Swap(exe, fresh);
        Native.DeleteAtRestart(Aside(exe));
        job.Log("BasaltTray " + f.Name + " is in its place.");
        return null;
    }

    // --renew-back: this is the old program, under its other name.
    public static int Undo(string[] args, string root)
    {
        if (args.Length != 1 || !Place.Kept(root)) return 1;
        try { Back(Path.Combine(root, Name)); return 0; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 2; }
    }
}
