using System; using System.Collections; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Reflection;
using System.Security.Cryptography; using System.Threading;
static class T
{
    static int bad; static string B, W;
    static readonly List<string> asked = new List<string>(), said = new List<string>(); static bool answer = true; static int stops;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string Http(string path) { using (var w = new WebClient()) return w.DownloadString(B + path); }
    static string[] Log() { return ((List<object>)Json.Read(Http("/log"))).Cast<string>().ToArray(); }
    static Job NewJob(string root) { var j = new Job(P(root, "update.log")); j.Confirm = q => { asked.Add(q); return answer; }; j.Progress = t => { lock (said) said.Add(t); }; j.StopServer = () => stops++; return j; }
    static void Reset() { asked.Clear(); lock (said) said.Clear(); stops = 0; Http("/log"); }
    static string P(params string[] parts) { return Path.Combine(parts); }
    static string Sha(string file) { using (var s = SHA256.Create()) using (var f = File.OpenRead(file)) return BitConverter.ToString(s.ComputeHash(f)); }
    static string Root(string name) { string r = P(W, name); Directory.CreateDirectory(r); return r; }
    static string Text(string file) { return File.Exists(file) ? File.ReadAllText(file) : ""; }

    static int Main(string[] a)
    {
        W = a[0]; B = a[1];
        Tools.UvRelease = B + "/uv/latest"; ModelPack.Host = B + "/hf/";
        Updater.Releases = a[2] == "offline" ? "http://127.0.0.1:9/" : B + "/gh/releases/";
        if (a[2] == "offline") Offline(); else if (a[2] == "model") Model(); else Basalt();
        Console.WriteLine(bad + " failed"); return bad;
    }

    static void Basalt()
    {
        string r = Root("r1"), app98 = P(r, "versions", "v9.8.0", "basalt-v9.8.0-windows-x64"); var up = new Updater(r);
        answer = false; Reset(); Outcome o = up.Prepare(NewJob(r), false);
        Check("asks first, and a no installs nothing", o.Declined && asked.Count == 1 && up.Installed == null && !Directory.Exists(P(r, "versions")) && !Log().Any(l => l.Contains("/dl/")), asked.FirstOrDefault());
        answer = true; Reset(); o = up.Prepare(NewJob(r), false); string[] log = Log();
        Check("first install", o.Error == null && up.Installed == "v9.8.0" && File.Exists(P(r, "current", "bin", "basalt.exe")) && File.Exists(P(r, "versions", "v9.8.0", ".install-complete")) && Directory.Exists(P(app98, ".venv")), o.Error ?? o.Message);
        if (Tools.FindUv(r) == null || Directory.Exists(P(r, "uv"))) Console.WriteLine("skip  there is no uv on this PC, so a stand-in was used");
        else Check("real uv made the environment", File.Exists(P(app98, ".venv", "Scripts", "python.exe")) && !Directory.Exists(P(r, "uv")) && !asked[0].Contains("uv, which"), "");
        Check("download removed, steps in update.log", Directory.GetFiles(P(r, "versions")).Length == 0 && Text(P(r, "update.log")).Contains("doctor: all checks passed") && Text(P(r, "update.log")).Contains("Checksum OK"), "");
        Check("took the x64 zip through a relative redirect", log.Any(l => l.StartsWith("GET /blob/basalt-v9.8.0-windows-x64.zip")) && !log.Any(l => l.Contains("arm64") || l.Contains("manifest")), "");
        Http("/set?latest=v9.9.0");
        Reset(); o = up.Prepare(NewJob(r), false); Check("no update unless asked for", up.Installed == "v9.8.0" && Log().Length == 0, "");
        Reset(); o = up.Prepare(NewJob(r), true);
        Check("update", o.Updated && up.Installed == "v9.9.0" && up.Previous == "v9.8.0" && asked.Count == 0 && stops == 1 && Text(P(r, "current", "VERSION")) == "v9.9.0", o.Error ?? o.Message);
        Check("the old version is still whole", File.Exists(P(app98, "bin", "basalt.exe")) && File.Exists(P(app98, "pyproject.toml")) && Directory.Exists(P(app98, ".venv")), "");
        Reset(); o = up.Rollback(NewJob(r));
        Check("going back downloads nothing", o.Error == null && up.Installed == "v9.8.0" && Log().Length == 0 && Text(P(r, "current", "VERSION")) == "v9.8.0", o.Error ?? o.Message);
        Reset(); o = up.Prepare(NewJob(r), true); Check("the version that was left is skipped", up.Installed == "v9.8.0" && !o.Updated && o.Error == null, "");
        Http("/set?latest=v9.9.5"); Reset(); o = up.Prepare(NewJob(r), true);
        Check("wrong checksum: refused, nothing unpacked", o.Error != null && up.Installed == "v9.8.0" && !Directory.Exists(P(r, "versions", "v9.9.5")) && Directory.GetFiles(P(r, "versions")).Length == 0 && Text(P(r, "update.log")).Contains("Checksum mismatch"), o.Error);
        Http("/set?latest=v9.9.6"); Reset(); o = up.Prepare(NewJob(r), true);
        Check("failed doctor: old version stays", o.Error != null && up.Installed == "v9.8.0" && !File.Exists(P(r, "versions", "v9.9.6", ".install-complete")) && Text(P(r, "update.log")).Contains("doctor reported a problem"), o.Error);
        Reset(); o = up.Prepare(NewJob(r), true); log = Log();
        Check("failed doctor: the next try does not download it again, and the old version still stays", o.Error != null && up.Installed == "v9.8.0" && File.Exists(P(r, "current", "bin", "basalt.exe")) && !log.Any(l => l.Contains("/dl/") || l.Contains("/blob/")), string.Join("; ", log));
        Http("/set?latest=v9.8.0");

        r = Root("r2"); Directory.CreateDirectory(P(r, "current")); File.WriteAllText(P(r, "current", "mine.txt"), "x"); up = new Updater(r);
        Reset(); o = up.Prepare(NewJob(r), false);
        Check("a real folder named current is left alone", o.Error != null && File.Exists(P(r, "current", "mine.txt")) && Text(P(r, "update.log")).Contains("real folder"), o.Error);

        r = Root("r3"); up = new Updater(r); string path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", Environment.SystemDirectory); Tools.UserBin = P(W, "nowhere");
        Reset(); o = up.Prepare(NewJob(r), false); Environment.SetEnvironmentVariable("PATH", path);
        Check("without uv on the computer, it is downloaded here", o.Error == null && up.Installed == "v9.8.0" && File.Exists(P(r, "uv", "uv.exe")) && !File.Exists(P(r, "uv.zip")) && asked[0].Contains("uv, which") && Text(P(r, "update.log")).Contains("stand-in uv: sync"), o.Error ?? asked[0]);

        try { Tools.Unzip(P(a0, "evil.zip"), P(W, "slip", "in"), NewJob(W)); Check("zip with a path outside its folder", false, "no error"); }
        catch (IOException e) { Check("zip with a path outside its folder is refused", !File.Exists(P(W, "slip", "evil.txt")), e.Message); }

        string target = P(W, "t\u00e4rget dir"), link = P(W, "a link"); Directory.CreateDirectory(target); File.WriteAllText(P(target, "f.txt"), "x");
        Native.MakeJunction(link, target);
        bool works = File.Exists(P(link, "f.txt")) && (Native.FinalPath(link) ?? "").EndsWith("rget dir"); Directory.Delete(link);
        Check("link with spaces and accents, removed without its target", works && !Directory.Exists(link) && File.Exists(P(target, "f.txt")), "");

        r = Root("r4"); File.WriteAllText(P(r, "settings.json"), "{\"model\":{\"repo\":\"../x\",\"file\":\"..\\\\..\\\\evil\"},\"overlay\":{\"show\":false}}");
        var s = new Settings(r); Check("model names that are not plain are not used", s.ModelRepo == "jesdga/Qwen4-35B-A3B-Basalt" && s.ModelFile == "Qwen4-35B-A3B-NVFP4.basalt" && !s.Show, s.ModelRepo + " " + s.ModelFile);
        s.Save(); var s2 = new Settings(r); Check("model settings are saved and read back", Text(P(r, "settings.json")).Contains("\"repo\": \"jesdga/Qwen4-35B-A3B-Basalt\"") && s2.ModelFile == s.ModelFile && !s2.Show, "");
        string args = new Server(r, s).Args(); Check("basalt-args.txt is made with the defaults", args.Contains("--port 11434") && Text(P(r, "basalt-args.txt")).Trim() == args, "");
    }
    static string a0 { get { return Environment.GetEnvironmentVariable("BASALT_TEST_FILES"); } }

    static void Offline()
    {
        string r = Root("r5"); var up = new Updater(r);
        Reset(); Outcome o = up.Prepare(NewJob(r), false); Check("offline and nothing here: says so", o.Error != null && o.Error.Contains("could not be reached") && asked.Count == 0, o.Error);
        Directory.CreateDirectory(P(r, "versions", "v9.1.0", "app", "bin")); File.WriteAllText(P(r, "versions", "v9.1.0", "app", "bin", "basalt.exe"), ""); File.WriteAllText(P(r, "versions", "v9.1.0", ".install-complete"), "");
        Directory.CreateDirectory(P(r, "versions", "v9.2.0", "app", "bin")); File.WriteAllText(P(r, "versions", "v9.2.0", "app", "bin", "basalt.exe"), "");
        Reset(); o = up.Prepare(NewJob(r), false); Check("offline: the newest complete version here is put to use", o.Error == null && up.Installed == "v9.1.0" && asked.Count == 0, o.Error ?? o.Message);
        Reset(); o = up.Prepare(NewJob(r), true); Check("offline with update on: keeps what is there", o.Error == null && !o.Updated && up.Installed == "v9.1.0", "");
    }

    static void Model()
    {
        string r = Root("m1"), models = P(r, "models"), m1 = P(a0, "model1.bin"), m2 = P(a0, "model2.bin");
        File.WriteAllText(P(r, "settings.json"), "{\"model\":{\"repo\":\"own/repo\",\"file\":\"pack.basalt\"},\"overlay\":{\"show\":false}}");
        var s = new Settings(r); var pack = new ModelPack(r, s); string note = pack.Location + ".sha256";
        Func<int> parts = () => Directory.Exists(models) ? Directory.GetFiles(models, "*.part").Length : 0;
        answer = false; Reset(); Outcome o = pack.Prepare(NewJob(r), false);
        Check("asks first, and a no downloads nothing", o.Declined && !pack.Present && parts() == 0 && asked[0].Contains("0.0 GB") && !Log().Any(l => l.Contains("/cdn/")), asked[0]);
        Http("/set?drops=2"); answer = true; Reset(); o = pack.Prepare(NewJob(r), false); string[] log = Log();
        Check("model arrives through two broken connections", o.Error == null && pack.Present && Sha(pack.Location) == Sha(m1) && parts() == 0 && File.Exists(note), o.Error ?? o.Message);
        Check("it continued, not restarted", log.Count(l => l.StartsWith("GET /cdn/") && l.EndsWith("bytes=3145728-")) == 1 && log.Count(l => l.StartsWith("GET /cdn/") && l.EndsWith("bytes=6291456-")) == 1, string.Join("; ", log.Where(l => l.Contains("/cdn/")).Select(l => l.Substring(l.LastIndexOf(' ')))));
        File.Delete(pack.Location); File.Delete(note);
        Job j = NewJob(r); int n = 0; j.Progress = t => { if (t.StartsWith("Model") && ++n == 2) j.Cancelled = true; };
        bool cancelled = false; try { pack.Prepare(j, false); } catch (OperationCanceledException) { cancelled = true; }
        long have = parts() == 1 ? new FileInfo(Directory.GetFiles(models, "*.part")[0]).Length : -1;
        Check("cancel stops the download and keeps what arrived", cancelled && have > 0 && have < new FileInfo(m1).Length && !pack.Present, have);
        Reset(); o = pack.Prepare(NewJob(r), false); log = Log();
        Check("next time it goes on from there", o.Error == null && Sha(pack.Location) == Sha(m1) && asked[0].Contains("are here already") && log.Any(l => l.EndsWith("bytes=" + have + "-")) && parts() == 0, asked[0]);
        Reset(); o = pack.Prepare(NewJob(r), true); log = Log();
        Check("up to date: no question, no download", o.Error == null && o.Message == null && asked.Count == 0 && log.Length == 1 && log[0].StartsWith("HEAD /hf/"), string.Join("; ", log));
        File.Delete(note); Directory.CreateDirectory(P(models, ".cache", "huggingface", "download"));
        string theirs = P(models, ".cache", "huggingface", "download", "pack.basalt.metadata"), hash = Sha(m1).Replace("-", "").ToLowerInvariant();
        File.WriteAllText(theirs, "0123abc\n" + hash + "\n" + (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n");
        Reset(); o = pack.Prepare(NewJob(r), true);
        Check("the hf tool's record counts: no full check", o.Error == null && asked.Count == 0 && !File.Exists(note) && !said.Any(t => t.StartsWith("Checking")), "");
        File.Delete(theirs); Reset(); o = pack.Prepare(NewJob(r), true);
        Check("without a record the file is checked once and noted", o.Error == null && asked.Count == 0 && File.ReadAllLines(note)[0] == hash, "");
        Http("/set?model=model2.bin"); answer = false; Reset(); o = pack.Prepare(NewJob(r), true);
        Check("newer model: asks, and a no keeps the old one", o.Declined && asked.Count == 1 && Sha(pack.Location) == Sha(m1) && stops == 0, asked[0]);
        answer = true; Reset(); o = pack.Prepare(NewJob(r), true);
        Check("newer model: replaced, server stopped only for the swap", o.Error == null && Sha(pack.Location) == Sha(m2) && stops == 1 && parts() == 0 && (o.Message ?? "").Contains("updated"), o.Error ?? o.Message);
        Http("/set?model=model2.bin&lie=1"); Reset(); o = pack.Prepare(NewJob(r), true);
        Check("download with a wrong checksum is deleted, model kept", o.Error != null && o.Error.Contains("checksum") && Sha(pack.Location) == Sha(m2) && parts() == 0 && stops == 0, o.Error);
        Http("/set?model=model1.bin&lie=0&huge=1"); Reset(); o = pack.Prepare(NewJob(r), true); log = Log();
        Check("too little disk space: says so before downloading", o.Error != null && o.Error.Contains("free") && !log.Any(l => l.StartsWith("GET /cdn/")), o.Error);
        Http("/set?huge=0&off=5000"); Reset(); var clock = System.Diagnostics.Stopwatch.StartNew(); o = pack.Prepare(NewJob(r), true); log = Log();
        Check("a file shorter than announced: one more try, then it gives up", o.Error != null && o.Error.Contains("size that was announced") && log.Count(l => l.StartsWith("GET /cdn/")) <= 5 && Sha(pack.Location) == Sha(m2) && parts() == 0, o.Error + " / " + log.Count(l => l.StartsWith("GET /cdn/")) + " requests, " + clock.ElapsedMilliseconds + " ms");
        Http("/set?off=-5000"); Reset(); o = pack.Prepare(NewJob(r), true); log = Log();
        Check("a file longer than announced: one more try, then it gives up", o.Error != null && o.Error.Contains("size that was announced") && log.Count(l => l.StartsWith("GET /cdn/")) <= 3 && Sha(pack.Location) == Sha(m2) && parts() == 0, o.Error + " / " + log.Count(l => l.StartsWith("GET /cdn/")) + " requests");
        Http("/set?off=0");
        File.WriteAllText(P(r, "settings.json"), "{\"model\":{\"repo\":\"own/repo\",\"file\":\"nope.basalt\"}}"); var other = new ModelPack(r, new Settings(r));
        Reset(); o = other.Prepare(NewJob(r), false); Check("a model that Hugging Face does not have", o.Error != null && o.Error.Contains("404") && asked.Count == 0, o.Error);
    }
}
