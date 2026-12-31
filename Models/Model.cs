using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;

// A model pack: one big file from Hugging Face, kept in the models folder. A download that was interrupted goes on
// from where it stopped, and the file is checked against the SHA-256 that Hugging Face publishes for it.
// Without a repository and file of its own it is the model that the settings name, whichever that is at the time.
class ModelPack
{
    public static string Host = "https://huggingface.co/";
    readonly Settings settings;
    readonly string repo, file, where;

    // What Hugging Face has of a file. Hash: its SHA-256, or null when Hugging Face gives none.
    public class Published { public long Size; public string Hash; }

    public ModelPack(string root, Settings settings, string repo = null, string file = null)
    {
        this.settings = settings;
        this.repo = repo;
        this.file = file;
    }

    ModelPack(Settings settings, string repo, string file, string where) : this(null, settings, repo, file) { this.where = where; }

    // A file of a repository on Hugging Face that is not Basalt's model, in a folder of its own: the speech model.
    public static ModelPack At(Settings settings, string repo, string file, string folder) { return new ModelPack(settings, repo, file, folder); }

    // What Hugging Face has of it now: its size and its SHA-256.
    public Published Offered() { return Remote(); }

    // The pack as the settings name it now. A job works on this, so that an edit of settings.json
    // while it downloads does not send the file to another name or folder.
    ModelPack Fixed() { return new ModelPack(settings, Repo, FileName, folder); }

    // It is the file that Basalt runs.
    bool InUse { get { return string.Equals(Path.GetFullPath(Location), Path.GetFullPath(Path.Combine(settings.Models, settings.ModelFile)), StringComparison.OrdinalIgnoreCase); } }

    string folder { get { return where ?? settings.Models; } }
    string Repo { get { return repo ?? settings.ModelRepo; } }
    string FileName { get { return file ?? settings.ModelFile; } }

    public string Location { get { return Path.Combine(folder, FileName); } }
    public bool Present { get { return File.Exists(Location); } }
    string Name { get { return Path.GetFileNameWithoutExtension(FileName); } }
    string Url { get { return Host + Repo + "/resolve/main/" + Uri.EscapeDataString(FileName); } }
    string NoteFile { get { return Location + ".sha256"; } }
    string[] Parts { get { return Directory.Exists(folder) ? Directory.GetFiles(folder, FileName + ".*.part") : new string[0]; } }

    // How much of it an interrupted download left here, in bytes.
    public long PartSize { get { return Parts.Select(p => new FileInfo(p).Length).DefaultIfEmpty(0).Max(); } }

    // The SHA-256 of the file here, when its download noted one. Null: not here, or not known.
    public string KnownHash { get { return Present ? Known() : null; } }

    // Removes the file and what belongs to it. The user asked for that.
    public void Delete()
    {
        foreach (string f in Parts.Concat(new[] { Location, NoteFile })) if (File.Exists(f)) File.Delete(f);
    }

    public static string GB(long bytes) { return (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture); }

    // The files of a repository on Hugging Face, with their sizes in bytes and, for the big ones, their SHA-256.
    public static Dictionary<string, Published> Listing(string repo)
    {
        var all = new Dictionary<string, Published>(StringComparer.OrdinalIgnoreCase);
        var files = Json.Read(Web.GetText(Host + "api/models/" + repo + "/tree/main")) as List<object> ?? new List<object>();
        foreach (object f in files)
        {
            var d = f as Dictionary<string, object>;
            if (Web.Value(d, "type") as string != "file" || !(Web.Value(d, "path") is string path)) continue;
            string hash = (Web.Value(Web.Value(d, "lfs") as Dictionary<string, object>, "oid") as string ?? "").ToLowerInvariant();
            all[path] = new Published { Size = Web.Long(Web.Value(d, "size")), Hash = IsHash(hash) ? hash : null };
        }
        return all;
    }

    public static Dictionary<string, long> Sizes(string repo)
    {
        return Listing(repo).ToDictionary(f => f.Key, f => f.Value.Size, StringComparer.OrdinalIgnoreCase);
    }
    static bool IsHash(string s) { return Regex.IsMatch(s, "^[0-9a-f]{64}$"); }

    // Downloads the pack when it is missing. With update, also replaces it when a newer one was published.
    public Outcome Prepare(Job job, bool update)
    {
        if (Present && !update) return new Outcome();
        try { return Fixed().Get(job); }
        catch (HttpRequestException e) { return new Outcome { Error = Lang.T("Getting the model from Hugging Face failed.") + " " + e.Message }; }
        catch (IOException e) { return new Outcome { Error = e.Message }; }
    }

    // Downloads it without asking: for a download that the user started by hand. Also replaces it by a newer one.
    public Outcome Download(Job job) { return Fixed().Unasked(job); }

    Outcome Unasked(Job job)
    {
        try
        {
            Published p = Remote();
            if (Present && Known() == p.Hash) return new Outcome { Message = Lang.T("The model {0} is here already.", Name) };
            Fetch(job, p);
            return new Outcome { Message = Lang.T("The model {0} was downloaded.", Name) };
        }
        catch (HttpRequestException e) { return new Outcome { Error = Lang.T("Getting the model from Hugging Face failed.") + " " + e.Message }; }
        catch (IOException e) { return new Outcome { Error = e.Message }; }
    }

    Outcome Get(Job job)
    {
        Published p = Remote();
        if (!Present)
        {
            string part = Part(p);
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (!job.Confirm(Lang.T("The model {0} is not in {1} yet.\n\nDownload it now? It is {2} GB.", Name, folder, GB(p.Size))
                + (have > 0 ? " " + Lang.T("{0} GB of it are here already.", GB(have)) : ""))) return new Outcome { Declined = true };
            Fetch(job, p);
            return new Outcome { Message = Lang.T("The model {0} was downloaded.", Name) };
        }
        string mine = Known();
        if (mine == null && new FileInfo(Location).Length == p.Size)
        {
            mine = Web.Sha256(Location, job, Web.Paced(n => job.Progress(Lang.T("Checking the model {0}%", n * 100 / p.Size))));
            Note(mine);
        }
        if (mine == p.Hash) return new Outcome();
        if (!job.Confirm(Lang.T("A newer {0} was published.\n\nDownload it now? It is {1} GB. Basalt keeps running until the download is complete, then restarts with the new one.",
            Name, GB(p.Size)))) return new Outcome { Declined = true };
        Fetch(job, p);
        return new Outcome { Message = Lang.T("The model {0} was updated.", Name) };
    }

    // What Hugging Face has. Its first answer carries the size and the SHA-256, and redirects to the file.
    Published Remote()
    {
        using (HttpResponseMessage a = Web.Ask(Url, HttpMethod.Head, 0, r => Web.Header(r, "X-Linked-Size") != null))
        {
            var p = new Published { Hash = (Web.Header(a, "X-Linked-ETag") ?? "").Trim('"').ToLowerInvariant() };
            if (!long.TryParse(Web.Header(a, "X-Linked-Size"), out p.Size) || p.Size <= 0 || !IsHash(p.Hash))
                throw new IOException(Lang.T("Hugging Face gave no size and checksum for {0}.", FileName));
            return p;
        }
    }

    // Named after what it will be, so that the part of an older pack is not continued with a newer one.
    string Part(Published p) { return Location + "." + p.Hash.Substring(0, 8) + ".part"; }

    void Fetch(Job job, Published p)
    {
        Directory.CreateDirectory(folder);
        string part = Part(p);
        foreach (string old in Parts)
            if (!string.Equals(old, part, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
        long have = File.Exists(part) ? new FileInfo(part).Length : 0, free = Free();
        if (free < p.Size - have + (1L << 30))
            throw new IOException(Lang.T("The model needs {0} GB, and the drive has {1} GB free.", GB(p.Size - have), GB(free)));

        Web.Download(Url, part, p.Size, job, Web.Paced(n =>
        {
            job.Progress(Lang.T("Model {0}%, {1} of {2} GB", n * 100 / p.Size, GB(n), GB(p.Size)));
            job.Amount(n, p.Size, true);
        }));
        job.Progress(Lang.T("Checking the model"));
        string got = Web.Sha256(part, job, Web.Paced(n => { job.Progress(Lang.T("Checking the model {0}%", n * 100 / p.Size)); job.Amount(n, p.Size, false); }));
        if (got != p.Hash)
        {
            File.Delete(part);
            throw new IOException(Lang.T("The downloaded model does not match its checksum, so it was deleted. Try again."));
        }
        if (Present)
        {
            if (InUse) job.StopServer();
            for (int i = 0; ; i++)
            {
                try { File.Replace(part, Location, null); break; }
                catch (IOException) when (i < 10) { job.Check(); Thread.Sleep(500); }      // a process of Basalt's may still be closing it
            }
        }
        else File.Move(part, Location);
        Note(p.Hash);
    }

    long Free()
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).AvailableFreeSpace; }
        catch (ArgumentException) { return long.MaxValue; }        // a network folder: not checked
    }

    // ---- what is known about the file here ----

    static string[] Lines(string file) { return File.Exists(file) ? File.ReadAllLines(file) : new string[0]; }

    // The hash goes with a size and a time, so it stops counting when the file is replaced by hand.
    void Note(string hash)
    {
        var f = new FileInfo(Location);
        File.WriteAllLines(NoteFile, new[] { hash, f.Length.ToString(), f.LastWriteTimeUtc.Ticks.ToString() });
    }

    // The SHA-256 of the pack here, when its download noted one: ours, or the hf tool's. Null when none did.
    string Known()
    {
        var f = new FileInfo(Location);
        string[] mine = Lines(NoteFile);
        if (mine.Length == 3 && IsHash(mine[0]) && mine[1] == f.Length.ToString() && mine[2] == f.LastWriteTimeUtc.Ticks.ToString()) return mine[0];
        // hf download: the commit, the hash, and when it was saved in seconds since 1970.
        string[] theirs = Lines(Path.Combine(folder, ".cache", "huggingface", "download", FileName + ".metadata"));
        double saved;
        if (theirs.Length >= 3 && IsHash(theirs[1]) && double.TryParse(theirs[2], NumberStyles.Float, CultureInfo.InvariantCulture, out saved)
            && f.LastWriteTimeUtc <= new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(saved + 1)) return theirs[1];
        return null;
    }
}
