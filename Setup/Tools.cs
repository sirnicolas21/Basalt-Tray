using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

static class Tools
{
    public static string UvRelease = "https://api.github.com/repos/astral-sh/uv/releases/latest";
    public static string UserBin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin");

    // Runs a program without a window, its output into the job's log. False when it failed or took too long.
    // kept: the Basalt folder, when that is under Program Files. The program then has administrator rights.
    public static bool Run(Job job, string exe, string args, string folder, int minutes, string kept = null)
    {
        var info = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        if (kept != null) Seclude(info, kept);
        job.Log("> " + Path.GetFileName(exe) + " " + args);
        using (var p = new Process { StartInfo = info })
        {
            DataReceivedEventHandler add = (s, e) => { if (e.Data != null) job.Log(e.Data); };
            p.OutputDataReceived += add;
            p.ErrorDataReceived += add;
            p.Start();
            // The job ends what the program started too, also when this program ends first.
            IntPtr children = Native.KillOnCloseJob(p.Handle, out int loose);
            if (loose != 0 && !p.HasExited) job.Log("This program may keep running if BasaltTray ends first (Windows error " + loose + ").");
            try
            {
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                var clock = Stopwatch.StartNew();
                while (!p.WaitForExit(200))
                {
                    job.Check();
                    if (clock.Elapsed.TotalMinutes < minutes) continue;
                    job.Log("Gave up after " + minutes + " minutes.");
                    return false;
                }
                p.WaitForExit(5000);        // drains the output, but does not wait for a child that keeps it open
                return p.ExitCode == 0;
            }
            finally
            {
                Native.TerminateJobObject(children, 1);
                Native.CloseHandle(children);
            }
        }
    }

    // With administrator rights nothing is used that a program without them could have changed: not the user's programs, settings
    // for uv and Python, or files that uv keeps for all. The Python that uv gets comes into the Basalt folder too.
    static void Seclude(ProcessStartInfo info, string root)
    {
        Guard(info);
        var words = info.EnvironmentVariables;
        words["UV_PYTHON_INSTALL_DIR"] = Path.Combine(root, "python");
        words["UV_PYTHON_PREFERENCE"] = "only-managed";
        words["UV_CACHE_DIR"] = Cache(root);
        words["UV_LINK_MODE"] = "copy";
        words["UV_NO_CONFIG"] = "1";
        words["UV_PYTHON_INSTALL_REGISTRY"] = words["UV_PYTHON_INSTALL_BIN"] = "0";      // this Python is for Basalt alone
        string temp = Path.Combine(Cache(root), "temp");
        Directory.CreateDirectory(temp);
        words["TEMP"] = words["TMP"] = temp;
    }

    // For Basalt with more rights than the user's programs have, at its check and as the service. It is the same for both, so that
    // what the check finds is there for the service too.
    public static void Guard(ProcessStartInfo info)
    {
        var words = info.EnvironmentVariables;
        foreach (string name in words.Keys.Cast<string>().Where(n => new[] { "UV_", "PIP_", "PYTHON", "VIRTUAL_ENV", "CONDA" }.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase))).ToList()) words.Remove(name);
        words["PATH"] = Search(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "");
    }

    // What is left of this PC's search path: Windows itself, and the folders under Program Files that only administrators can
    // change. Basalt looks there for CUDA and FFmpeg, and would load a file of that name from any other folder just as well.
    public static string Search(string path)
    {
        var folders = new List<string> { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) };
        foreach (string p in path.Split(';').Select(p => p.Trim().Trim('"')))
            if (Path.IsPathFullyQualified(p) && Directory.Exists(p) && Service.Closed(p)) folders.Add(Place.Real(p));
        return string.Join(";", folders.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    // What uv keeps while it works under Program Files. It is not needed afterwards.
    public static string Cache(string root) { return Path.Combine(root, "uv-cache"); }

    // uv makes the Python environment that Basalt's server runs in. Null when it is not on this computer.
    // Under Program Files only the folder's own counts.
    public static string FindUv(string root)
    {
        string own = Path.Combine(root, "uv");
        var places = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(p => p.Trim().Trim('"')).ToList();
        places.Add(UserBin);
        if (Place.Kept(root)) places.Clear();
        places.Add(own);
        foreach (string p in places)
        {
            try { if (p.Length > 0 && File.Exists(Path.Combine(p, "uv.exe"))) return Path.Combine(p, "uv.exe"); }
            catch (ArgumentException) { }
        }
        return Directory.Exists(own) ? Directory.GetFiles(own, "uv.exe", SearchOption.AllDirectories).FirstOrDefault() : null;
    }

    // An installed uv is used. Without one, a copy is downloaded into the uv folder here.
    public static string Uv(string root, Job job)
    {
        string found = FindUv(root);
        if (found != null) return found;
        job.Progress(Lang.T("Downloading uv"));
        var asset = Web.Asset(Web.GetJson(UvRelease), n => n == "uv-x86_64-pc-windows-msvc.zip");
        if (asset == null) throw new IOException(Lang.T("The latest uv release has no Windows x64 download."));
        string zip = Path.Combine(root, "uv.zip");
        Web.Fetch(asset, zip, job, p => job.Progress(Lang.T("Downloading uv {0}%", p)));
        // Unpacked beside its place first: a uv folder is then always a complete one.
        string fresh = Path.Combine(root, "uv.new"), home = Path.Combine(root, "uv");
        if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
        Unzip(zip, fresh, job);
        if (Directory.Exists(home)) Directory.Delete(home, true);
        Directory.Move(fresh, home);
        File.Delete(zip);
        found = FindUv(root);
        if (found == null) throw new IOException(Lang.T("uv.exe was not in the download."));
        return found;
    }

    // Unpacks files of a .tar.bz2 by their names, with the tar that Windows brings along: it knows that packing, and .NET does
    // not. archive and folder lie in the same folder. strip: so many folders at the front of each name are left out.
    public static void Untar(string archive, string folder, int strip, string[] wanted, Job job, bool must = true)
    {
        string tar = Path.Combine(Environment.SystemDirectory, "tar.exe"), name = Path.GetFileName(archive);
        if (!File.Exists(tar)) throw new IOException(Lang.T("This Windows has no tar.exe to unpack {0} with.", name));
        // By their names from the folder that both are in: tar reads what it is started with in the PC's own letters.
        var info = new ProcessStartInfo(tar) { WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(archive)), UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (string word in new[] { "-xf", name, "-C", Path.GetFileName(folder.TrimEnd('\\')), "--strip-components", strip.ToString() }.Concat(wanted)) info.ArgumentList.Add(word);
        var said = new StringBuilder();
        using (var p = new Process { StartInfo = info })
        {
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (said) if (said.Length < 4000) said.AppendLine(e.Data); };
            p.Start();
            // It ends with this program, and does not go on unpacking when the tray is closed.
            IntPtr children = Native.KillOnCloseJob(p.Handle, out int loose);
            try
            {
            p.BeginErrorReadLine();
            while (!p.WaitForExit(200))
            {
                if (!job.Cancelled) continue;
                try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
                job.Check();
            }
            p.WaitForExit();
            }
            finally { if (children != IntPtr.Zero) Native.CloseHandle(children); }
            // must false: what was wanted need not be in the archive, and the caller looks at what came out of it.
            if (p.ExitCode == 0 || !must) return;
            lock (said) throw new IOException((Lang.T("{0} could not be unpacked.", name) + " " + said.ToString().Trim()).Trim());
        }
    }

    // Files that are there already are replaced.
    public static void Unzip(string zip, string folder, Job job)
    {
        string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry e in archive.Entries)
            {
                job.Check();
                string to = Path.GetFullPath(Path.Combine(root, e.FullName));
                if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException(Lang.T("The archive has a file outside its folder: {0}", e.FullName));
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(to); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using (Stream s = e.Open())
                using (var f = new FileStream(to, FileMode.Create, FileAccess.Write)) s.CopyTo(f);
                File.SetLastWriteTime(to, e.LastWriteTime.DateTime);
            }
        }
    }
}
