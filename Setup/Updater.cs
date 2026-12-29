using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

class Outcome
{
    public bool Updated, Declined;      // Declined: the user said no to a download
    public string Message, Error, Link;
    public Renewal.Found Offer;         // a newer BasaltTray, to ask the user about
    public Action Then;                 // the tray closes, and this is what follows
    public bool Ends;                   // the user knows that what runs in the terminal ends with that
}

// Installs Basalt from its GitHub releases, keeps it up to date, and goes back a version.
// versions\<tag> holds each installed release, and "current" is a link to the one in use.
class Updater
{
    public static string Releases = "https://api.github.com/repos/jesdga95/basalt/releases/";
    const string Notes = "https://github.com/jesdga95/basalt/releases/tag/";
    readonly string root, versions;

    // Under Program Files the tray cannot install anything itself. This starts a program that can: which version, and whether it is
    // the one to go back to. False: Windows did not get the permission, or it went wrong. Null: the work is done here.
    public Func<Job, string, bool, bool> Hand;

    public Updater(string root)
    {
        this.root = root.TrimEnd('\\', '/');
        versions = Path.Combine(this.root, "versions");
    }

    string PreviousFile { get { return Path.Combine(root, "previous-version.txt"); } }
    string SkippedFile { get { return Path.Combine(root, "skipped-version.txt"); } }

    static string Read(string file)
    {
        string t = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        return IsTag(t) ? t : null;
    }

    // The tag goes into a path, so nothing else is accepted.
    static bool IsTag(string t) { return t != null && Regex.IsMatch(t, @"^v?\d+(\.\d+)+[0-9A-Za-z.-]*$"); }

    // A folder that has the name of a version.
    public static bool IsVersion(string folder) { return IsTag(Path.GetFileName(folder)); }

    public string Previous { get { return Read(PreviousFile); } }

    // "current" is a link into versions\<tag>\...
    public string Installed
    {
        get
        {
            Match m = Regex.Match(Native.FinalPath(Path.Combine(root, "current")) ?? "", @"[\\/]versions[\\/]([^\\/]+)", RegexOptions.RightToLeft);
            return m.Success && IsTag(m.Groups[1].Value) && Place.Sound(root) ? m.Groups[1].Value : null;
        }
    }

    // Makes this version the one in use, and notes what it takes the place of. back: that one is skipped from then on.
    public bool Put(Job job, string tag, bool back, Dictionary<string, object> release = null)
    {
        if (!IsTag(tag)) return false;
        if (Hand != null) return Hand(job, tag, back) && Installed == tag;
        string was = Installed;
        if (!Install(job, tag, release) || Installed != tag) return false;
        if (back && was != null && was != tag) File.WriteAllText(SkippedFile, was);
        if (back) File.Delete(PreviousFile);
        else if (was != null && was != tag) File.WriteAllText(PreviousFile, was);
        return true;
    }

    static bool Newer(string a, string b) { return Number(a) > Number(b); }
    static Version Number(string tag) { return new Version(Regex.Match(tag, @"\d+(\.\d+){1,3}").Value); }
    static string Tag(Dictionary<string, object> release) { return Web.Value(release, "tag_name") as string; }

    // The tag of the newest release on GitHub. Null when its answer names none.
    public static string NewestTag()
    {
        string tag = Tag(Web.GetJson(Releases + "latest"));
        return IsTag(tag) ? tag : null;
    }

    static bool WindowsX64(string name)
    {
        return name.EndsWith(".zip") && name.Contains("win") && !name.Contains("darwin") && Regex.IsMatch(name, "x64|x86_64|amd64") && !Regex.IsMatch(name, "arm64|aarch64");
    }

    // A version that was fetched into Program Files, and not moved there.
    const string Mark = ".fetched-here";
    static bool Made(string target) { return File.Exists(Path.Combine(target, Mark)); }

    string Marker(string tag) { return Path.Combine(versions, tag, ".install-complete"); }

    // Installs Basalt when it is missing. With update, also moves to a newer release.
    public Outcome Prepare(Job job, bool update)
    {
        string now = Installed;
        if (now != null && !update) return new Outcome();
        Dictionary<string, object> release = Latest(job);
        if (now == null) return First(job, release);
        string latest = Tag(release);
        if (latest == null) return new Outcome();           // offline: use what is there
        if (!Newer(latest, now) || latest == Read(SkippedFile)) return new Outcome();
        // Windows' own question comes with it, and should not come out of nowhere.
        if (Hand != null && !job.Confirm(Lang.T("Update Basalt from {0} to {1}?\n\nWindows asks for permission, because Basalt is in Program Files.", now, latest))) return new Outcome();
        job.Progress(Lang.T("Updating to {0}", latest));
        if (!Put(job, latest, false, release))
            return new Outcome { Error = Lang.T("Update to {0} failed, still on {1}. Details are in logs\\update.log.", latest, Installed ?? now) };
        return new Outcome { Updated = true, Message = Lang.T("Basalt was updated from {0} to {1}. Click to see what is new.", now, latest), Link = Notes + latest };
    }

    Outcome First(Job job, Dictionary<string, object> release)
    {
        // Without GitHub, a version that is complete here can still be put to use.
        string tag = Tag(release) ?? Complete().FirstOrDefault();
        if (tag == null) return new Outcome { Error = Lang.T("Basalt is not installed here, and GitHub could not be reached to download it.") };
        if (!File.Exists(Marker(tag)))
        {
            var asset = Web.Asset(release, WindowsX64);
            string size = asset == null ? "" : " (" + Web.Size(asset) / 1048576 + " MB)";
            string uv = Tools.FindUv(root) == null ? " " + Lang.T("uv, which it needs for its Python part, is downloaded too.") : "";
            if (!job.Confirm(Lang.T("Basalt is not installed in {0} yet.\n\nDownload Basalt {1} and install it here?", root, tag + size) + uv))
                return new Outcome { Declined = true };
        }
        if (!Put(job, tag, false, release))
            return new Outcome { Error = Lang.T("Basalt {0} could not be installed. Details are in logs\\update.log.", tag) };
        return new Outcome { Message = Lang.T("Basalt {0} is installed.", tag) };
    }

    // Takes a version along from another Basalt folder, so that it is not downloaded again. Its Python part belongs to the place
    // that it was made in, and is made anew here.
    public void Adopt(Job job, string from, string tag)
    {
        string there = Path.Combine(from, "versions", tag), target = Path.Combine(versions, tag);
        if (!IsTag(tag) || File.Exists(Marker(tag)) || !Directory.Exists(there)) return;
        var files = new List<FileInfo>();
        Collect(new DirectoryInfo(there), files);
        long all = Math.Max(1, files.Sum(f => f.Length)), done = 0;
        foreach (FileInfo f in files)
        {
            job.Check();
            string to = Path.Combine(target, Path.GetRelativePath(there, f.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            f.CopyTo(to, true);
            job.Share((double)(done += f.Length) / all);
        }
        job.Share(0);
        File.WriteAllText(Path.Combine(target, ".unpacked"), "");
        string uv = Path.Combine(from, "uv", "uv.exe"), own = Path.Combine(root, "uv");
        if (Tools.FindUv(root) != null || !File.Exists(uv)) return;
        Directory.CreateDirectory(own);
        File.Copy(uv, Path.Combine(own, "uv.exe"), true);
    }

    static void Collect(DirectoryInfo folder, List<FileInfo> files)
    {
        foreach (FileSystemInfo f in folder.EnumerateFileSystemInfos())
        {
            if ((f.Attributes & FileAttributes.ReparsePoint) != 0 || new[] { ".venv", Mark, ".install-complete", ".unpacked" }.Contains(f.Name)) continue;
            if (f is DirectoryInfo d) Collect(d, files); else files.Add((FileInfo)f);
        }
    }

    // The version left behind is skipped from then on, until a newer one comes out.
    public Outcome Rollback(Job job)
    {
        string back = Previous, bad = Installed;
        if (back == null) return new Outcome { Error = Lang.T("There is no previous version to go back to.") };
        if (!Put(job, back, true))
            return new Outcome { Error = Lang.T("Could not go back to {0}. Details are in logs\\update.log.", back) };
        return new Outcome { Message = Lang.T("Back on {0}. {1} will be skipped.", back, bad) };
    }

    // The versions that are completely installed here, newest first.
    IEnumerable<string> Complete()
    {
        if (!Directory.Exists(versions)) return new string[0];
        return Directory.GetDirectories(versions).Select(Path.GetFileName).Where(t => IsTag(t) && File.Exists(Marker(t))).OrderByDescending(Number);
    }

    // The newest release, or null when GitHub cannot be reached.
    Dictionary<string, object> Latest(Job job)
    {
        for (int i = 0; i < 3; i++)                         // right after sign-in the network may not be up yet
        {
            job.Check();
            try
            {
                Dictionary<string, object> d = Web.GetJson(Releases + "latest");
                return IsTag(Tag(d)) ? d : null;
            }
            catch (HttpRequestException e) { if (e.StatusCode != null) return null; Thread.Sleep(4000); }
            catch (JsonException) { return null; }          // not the JSON that was expected
        }
        return null;
    }

    // Makes the version the one in use. It is downloaded and installed first when it is not complete here.
    // release: what GitHub says about it, or null to ask when that is needed.
    bool Install(Job job, string tag, Dictionary<string, object> release)
    {
        job.Log("Installing " + tag);
        try
        {
            // Basalt is stopped once, and as late as can be.
            bool stopped = false;
            Action stop = () => { if (!stopped) job.StopServer(); stopped = true; };
            string target = Path.Combine(versions, tag), marker = Marker(tag), unpacked = Path.Combine(target, ".unpacked");
            bool complete = File.Exists(marker);
            string kept = Place.Kept(root) ? root : null;
            // Files that someone moved here have an unknown past, and a Python from outside. They are fetched anew.
            if (kept != null && Directory.Exists(target) && !Made(target))
            {
                stop();
                if (Native.IsLink(target)) Directory.Delete(target); else Directory.Delete(target, true);
                complete = false;
            }
            // A version that was unpacked but did not pass its check is not downloaded again for the next try.
            if (!complete && !File.Exists(unpacked))
            {
                var asset = Web.Asset(release ?? Web.GetJson(Releases + "tags/" + tag), WindowsX64);
                if (asset == null) throw new IOException(Lang.T("Release {0} does not have exactly one Windows x64 zip.", tag));
                Directory.CreateDirectory(versions);
                string zip = Path.Combine(versions, (string)asset["name"]);
                job.Progress(Lang.T("Downloading Basalt {0}", tag));
                Web.Fetch(asset, zip, job, p => job.Progress(Lang.T("Downloading Basalt {0} {1}%", tag, p)));
                job.Log("Checksum OK.");
                job.Progress(Lang.T("Unpacking Basalt {0}", tag));
                Tools.Unzip(zip, target, job);
                if (kept != null) File.WriteAllText(Path.Combine(target, Mark), "");
                File.WriteAllText(unpacked, "");
                File.Delete(zip);
            }
            // The zip may hold everything inside one subfolder.
            string app = new[] { target }.Concat(Directory.Exists(target) ? Directory.GetDirectories(target) : new string[0])
                .FirstOrDefault(d => File.Exists(Path.Combine(d, "bin", "basalt.exe")));
            if (app == null) throw new IOException(Lang.T("bin\\basalt.exe was not found in {0}.", target));
            if (!complete)
            {
                job.Progress(Lang.T("Installing Basalt {0}", tag));
                string uv = Tools.Uv(root, job);
                job.Progress(Lang.T("Installing Basalt {0}", tag));
                if (!Tools.Run(job, uv, "sync", app, 20, kept)) throw new IOException(Lang.T("uv sync failed. The active version was not changed."));
                // Basalt ran until here: the download and the Python part are the long steps, and need nothing of it.
                stop();
                job.Progress(Lang.T("Checking Basalt {0}", tag));
                if (!Tools.Run(job, Path.Combine(app, "bin", "basalt.exe"), "doctor", app, 5, kept))
                    throw new IOException(Lang.T("doctor reported a problem. The active version was not changed."));
                File.WriteAllText(marker, "");
            }
            if (kept != null)
            {
                try { if (Directory.Exists(Tools.Cache(root))) Directory.Delete(Tools.Cache(root), true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { job.Log(e.Message); }      // only space
            }
            stop();
            string current = Path.Combine(root, "current"), before = null;
            if (Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0)
                    throw new IOException(Lang.T("{0} is a real folder, not a link. Move it away first.", current));
                before = Native.FinalPath(current);
                Directory.Delete(current);      // removes only the link, not the version it points to
            }
            try { Native.MakeJunction(current, app); }
            catch (IOException)
            {
                // Without a link there would be no Basalt at all: back to the one that was in use.
                if (before != null) Native.MakeJunction(current, before.StartsWith(@"\\?\") ? before.Substring(4) : before);
                throw;
            }
            job.Log("Active version: " + tag);
            return true;
        }
        catch (Exception e)
        {
            if (e is OperationCanceledException) throw;
            job.Log(e.Message);
            return false;
        }
    }
}
