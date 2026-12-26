using System; using System.Collections; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Reflection;
using System.Security.Cryptography; using System.Threading;
static class T
{
    static int bad; static string B, W;
    static readonly List<string> asked = new List<string>(), said = new List<string>(); static bool answer = true; static int stops;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string Http(string path) { using (var w = new WebClient()) return w.DownloadString(B + path); }
    static string[] Log() { return ((List<object>)Json.Read(Http("/log"))).Cast<string>().ToArray(); }
    static Job NewJob(string root) { var j = new Job(P(root, "logs", "update.log")); j.Confirm = q => { asked.Add(q); return answer; }; j.Progress = t => { lock (said) said.Add(t); }; j.StopServer = () => stops++; return j; }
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
        if (a[2] == "offline") Offline(); else if (a[2] == "model") Model(); else if (a[2] == "move") Move(); else if (a[2] == "leave") Leave(); else Basalt();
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
        Check("download removed, steps in update.log", Directory.GetFiles(P(r, "versions")).Length == 0 && Text(P(r, "logs", "update.log")).Contains("doctor: all checks passed") && Text(P(r, "logs", "update.log")).Contains("Checksum OK"), "");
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
        Check("wrong checksum: refused, nothing unpacked", o.Error != null && up.Installed == "v9.8.0" && !Directory.Exists(P(r, "versions", "v9.9.5")) && Directory.GetFiles(P(r, "versions")).Length == 0 && Text(P(r, "logs", "update.log")).Contains("Checksum mismatch"), o.Error);
        Http("/set?latest=v9.9.6"); Reset(); o = up.Prepare(NewJob(r), true);
        Check("failed doctor: old version stays", o.Error != null && up.Installed == "v9.8.0" && !File.Exists(P(r, "versions", "v9.9.6", ".install-complete")) && Text(P(r, "logs", "update.log")).Contains("doctor reported a problem"), o.Error);
        Reset(); o = up.Prepare(NewJob(r), true); log = Log();
        Check("failed doctor: the next try does not download it again, and the old version still stays", o.Error != null && up.Installed == "v9.8.0" && File.Exists(P(r, "current", "bin", "basalt.exe")) && !log.Any(l => l.Contains("/dl/") || l.Contains("/blob/")), string.Join("; ", log));
        Http("/set?latest=v9.8.0");

        r = Root("r2"); Directory.CreateDirectory(P(r, "current")); File.WriteAllText(P(r, "current", "mine.txt"), "x"); up = new Updater(r);
        Reset(); o = up.Prepare(NewJob(r), false);
        Check("a real folder named current is left alone", o.Error != null && File.Exists(P(r, "current", "mine.txt")) && Text(P(r, "logs", "update.log")).Contains("real folder"), o.Error);

        r = Root("r3"); up = new Updater(r); string path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", Environment.SystemDirectory); Tools.UserBin = P(W, "nowhere");
        Reset(); o = up.Prepare(NewJob(r), false); Environment.SetEnvironmentVariable("PATH", path);
        Check("without uv on the computer, it is downloaded here", o.Error == null && up.Installed == "v9.8.0" && File.Exists(P(r, "uv", "uv.exe")) && !File.Exists(P(r, "uv.zip")) && asked[0].Contains("uv, which") && Text(P(r, "logs", "update.log")).Contains("stand-in uv: sync"), o.Error ?? asked[0]);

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
    // From a folder that every program can write to into Program Files, which is a folder of the test here. The service is not real.
    static void Move()
    {
        Place.Programs = Root("pf"); Place.Mine = P(W, "mine"); string from = Root("old") + "\\", to = Place.Home, exe = P(from, "BasaltTray.exe"), elsewhere = Root("elsewhere");
        Environment.SetEnvironmentVariable("UV_INDEX_URL", "http://127.0.0.1:9/evil"); Environment.SetEnvironmentVariable("PYTHONPATH", "C:\\evil");
        var up = new Updater(from); Reset(); up.Prepare(NewJob(from), false); File.WriteAllText(exe, "the program"); File.WriteAllText(P(from, "mine.txt"), "x"); File.WriteAllText(P(from, "basalt.log"), "x");
        File.WriteAllText(P(from, "settings.json"), "{\"theme\":\"dark\",\"model\":{\"repo\":\"own/repo\",\"file\":\"pack.basalt\"},\"network\":{\"share\":true},\"overlay\":{\"show\":false}}"); File.WriteAllText(P(from, "basalt-args.txt"), "--port 18760\r\n"); File.WriteAllText(P(from, "api-key.txt"), "key-1\r\n");
        Directory.CreateDirectory(P(from, "models")); File.WriteAllText(P(from, "models", "pack.basalt"), "model"); Directory.CreateDirectory(P(from, "versions", "my notes"));
        string[] ran = null; int code = 0, halted = 0; Place.Run = (x, words) => { ran = new[] { x }.Concat(words).ToArray(); return code; }; Service.Halt = x => halted++;
        Func<string[]> all = () => Directory.GetFileSystemEntries(from, "*", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).OrderBy(x => x).ToArray(); string[] before = all();

        // It does not work out: nothing is missing in the old folder.
        Http("/set?latest=v9.9.6"); Reset(); string wrong = Mover.Carry(NewJob(to), exe, from, to, "v9.9.6", "S-1-5-21-1-2-3-1001");
        Check("Basalt cannot be installed there: said so, no service, and the old folder is as it was", wrong != null && wrong.Contains("v9.9.6") && ran == null && all().SequenceEqual(before) && up.Installed == "v9.8.0", wrong);
        code = 5; Reset(); wrong = Mover.Carry(NewJob(to), exe, from, to, "v9.8.0", "S-1-5-21-1-2-3-1001");
        Check("the service cannot be installed: said so", wrong != null && wrong.StartsWith("The service was not installed") && all().SequenceEqual(before), wrong);

        // It does.
        Directory.Delete(to, true); code = 0; halted = 0; Reset(); var shares = new List<double>(); Job carry = NewJob(to); carry.Share = shares.Add; wrong = Mover.Carry(carry, exe, from, to, "v9.8.0", "S-1-5-21-1-2-3-1001"); string[] log = Log(); var there = new Updater(to); string steps = Text(P(to, "logs", "update.log"));
        Check("moved: the program, and Basalt fetched anew in the version that was in use", wrong == null && Text(P(to, "BasaltTray.exe")) == "the program" && there.Installed == "v9.8.0" && log.Any(l => l.StartsWith("GET /blob/basalt-v9.8.0")) && asked.Count == 0, wrong);
        Check("        with a Python and a uv of its own, and nothing of the user's", File.Exists(P(to, "uv", "uv.exe")) && Directory.Exists(P(to, "python", "stand-in")) && steps.Contains("PATH=" + Environment.SystemDirectory + ";") && !steps.Contains("evil") && steps.Contains("UV_PYTHON_PREFERENCE=only-managed") && steps.Contains("UV_NO_CONFIG=1")
            && !steps.Contains("UV_PYTHON_DOWNLOADS=never") && steps.Contains("TEMP=" + P(to, "uv-cache")) && !Directory.Exists(P(to, "uv-cache")), steps);
        var s = Settings.Peek(to); Check("        the service has the model where it was, the options and the key", s.Models == P(from, "models") && s.ModelFile == "pack.basalt" && s.Share && Text(P(to, "basalt-args.txt")).Trim() == "--port 18760" && Text(P(to, "api-key.txt")).Trim() == "key-1", Text(P(to, "settings.json")));
        Check("        then the program there is told to install the service, for this user", halted == 1 && ran.SequenceEqual(new[] { P(to, "BasaltTray.exe"), "--install-service", "S-1-5-21-1-2-3-1001" }), string.Join(" ", ran ?? new string[0]));
        Check("        the bar was told how much of a download is here, and that nothing is known after it", shares.Count > 1 && shares.Any(x => x > 0) && shares.All(x => x >= 0 && x <= 1) && shares.Last() == 0, string.Join(" ", shares));
        var asService = new Server(to, Settings.Peek(to)) { Guarded = true }; string failed = asService.Start(), output = ""; for (int i = 0; i < 50 && !output.Contains("PYTHONPATH="); i++) { System.Threading.Thread.Sleep(100); using (var open = new StreamReader(new FileStream(asService.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) output = open.ReadToEnd(); } asService.Stop(500);
        Check("        the service runs Basalt with the search path that its check had, and nothing of the user's", failed == null && output.Contains("PATH=" + Tools.Search(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)) + " PYTHONPATH=") && !output.Contains("evil"), failed ?? output);
        Check("        and until the new tray runs the old folder is whole", all().SequenceEqual(before), string.Join(", ", all()));
        Check("one that is in Program Files already is not moved", Mover.Carry(NewJob(to), exe, to, to, null, "x").Contains("already"), "");

        // The new tray takes the settings, and clears the old folder.
        string data = Place.Open(to); bool took = Mover.Arrive(from, data); var mine = new Settings(data);
        Check("the new tray has the user's own settings, whole", took && mine.Theme == "dark" && !mine.Show && Text(P(data, "api-key.txt")) == "key-1\r\n", Text(P(data, "settings.json")));
        string bin = P(from, "versions", "v9.8.0", "basalt-v9.8.0-windows-x64", "bin", "basalt.exe"); List<string> left;
        using (File.OpenRead(bin)) left = Mover.Clear(from);
        Check("a program in the old Basalt still runs: that is said, and it is left whole", left.Count == 1 && left[0].EndsWith("v9.8.0") && File.Exists(bin) && File.Exists(P(from, "versions", "v9.8.0", "basalt-v9.8.0-windows-x64", "pyproject.toml")), string.Join(", ", left));
        left = Mover.Clear(from);
        Check("cleared: the program, the settings and Basalt. The models, the logs and the user's own files stay", left.Count == 0 && all().SequenceEqual(new[] { "basalt.log", "logs", "mine.txt", "models", "versions" }) && File.Exists(P(from, "models", "pack.basalt")) && Directory.GetFileSystemEntries(P(from, "versions")).Length == 1, string.Join(", ", all()) + " " + string.Join(", ", left));

        // Updates there. The tray asks, and hands them to a program with administrator rights.
        Service.Lock = x => true;       // that takes administrator rights
        var service = new Fake(to); var tray = new Updater(to); int handed = 0; string how = null; answer = true;
        tray.Hand = (j, tag, back) => { handed++; how = Mover.Renew(NewJob(to), to, tag, back, service); return how == null; };
        Http("/set?latest=v9.9.0"); answer = false; Reset(); Outcome o = tray.Prepare(NewJob(data), true);
        Check("update: asked first, and after a no Basalt goes on as it was", asked.Count == 1 && asked[0].StartsWith("Update Basalt from v9.8.0 to v9.9.0?") && handed == 0 && !o.Declined && !o.Updated && o.Error == null && tray.Installed == "v9.8.0", asked.FirstOrDefault());
        answer = true; Reset(); o = tray.Prepare(NewJob(data), true);
        Check("        after a yes: updated, the service stopped once and started again", o.Updated && tray.Installed == "v9.9.0" && tray.Previous == "v9.8.0" && service.stops == 1 && service.starts == 1 && service.Running, o.Error ?? o.Message);
        Reset(); o = tray.Rollback(NewJob(data));
        Check("        and back, without a download", o.Error == null && tray.Installed == "v9.8.0" && tray.Previous == null && Text(P(to, "skipped-version.txt")) == "v9.9.0" && service.starts == 2 && !Log().Any(l => l.Contains("/blob/")), o.Error ?? o.Message);
        Http("/set?latest=v9.9.6"); Reset(); o = tray.Prepare(NewJob(data), true);
        Check("        an update that fails its check: the service runs on with the old one", o.Error != null && tray.Installed == "v9.8.0" && service.Running, o.Error);

        // Files that someone moved there by hand.
        File.Delete(P(to, "versions", "v9.8.0", ".fetched-here")); File.WriteAllText(P(to, "versions", "v9.8.0", "planted.txt"), "x"); Reset(); wrong = Mover.Renew(NewJob(to), to, "v9.8.0", false, service);
        Check("a Basalt that was moved there and not fetched there is fetched anew", wrong == null && !File.Exists(P(to, "versions", "v9.8.0", "planted.txt")) && Log().Any(l => l.StartsWith("GET /blob/basalt-v9.8.0")) && tray.Installed == "v9.8.0", wrong);
        File.WriteAllText(P(to, "current", ".venv", "pyvenv.cfg"), "home = " + elsewhere + "\r\n");
        Check("a Basalt there with a Python from outside does not count as installed", tray.Installed == null && new Server(to, new Settings(data)).Start() == "Basalt is not installed.", tray.Installed);
    }
    // Out of Program Files, which is a folder of the test here, to a folder of the user's own, and from there to another one.
    static void Leave()
    {
        Place.Programs = Root("pf"); Place.Mine = Root("mine"); string root = Place.Home, data = Place.Mine + "\\", exe = P(root, "BasaltTray.exe"), to = Root("back"), third = Root("third"); Directory.CreateDirectory(root);
        var up = new Updater(root); Reset(); up.Prepare(NewJob(root), false); File.WriteAllText(exe, "the program"); File.WriteAllText(P(root, "mine.txt"), "x"); File.WriteAllText(P(root, "skipped-version.txt"), "v9.9.9"); File.WriteAllText(P(root, "previous-version.txt"), "v9.7.0"); Directory.CreateDirectory(P(root, "models")); File.WriteAllText(P(root, "models", "pack.basalt"), "model");
        File.WriteAllText(P(root, "settings.json"), "{}"); File.WriteAllText(P(root, "basalt-args.txt"), "--port 1"); File.WriteAllText(P(data, "settings.json"), "{\"theme\":\"dark\"}"); File.WriteAllText(P(data, "basalt-args.txt"), "--port 18760\r\n"); File.WriteAllText(P(data, "api-key.txt"), "key-1\r\n");
        foreach (string f in new[] { P(root, "logs", "service.log"), P(data, "logs", "overlay.log") }) File.WriteAllText(Place.Ready(f), "x");
        Func<string, string[]> all = f => Directory.GetFileSystemEntries(f).Select(Path.GetFileName).OrderBy(x => x).ToArray(); string[] before = all(root);
        Check("where it cannot go: a whole drive, Program Files, its own folders, and one that cannot be written to", Mover.Unfit(root, "D:\\").Contains("whole drive") && Mover.Unfit(root, Place.Programs + "\\x").Contains("already") && Mover.Unfit(to, root).Contains("tray menu") && Mover.Unfit(to, P(to, "x")).Contains(to) && Mover.Unfit(root, P(Place.Mine, "x")).Contains("outside") && Mover.Unfit(root, Environment.SystemDirectory) != null && Mover.Unfit(root, to) == null && all(to).Length == 0, Mover.Unfit(root, Environment.SystemDirectory));

        File.WriteAllText(P(to, "settings.json"), "{\"theme\":\"light\"}"); var was = new Dictionary<string, byte[]>();
        Reset(); string wrong = Mover.Bring(NewJob(to), exe, root, data, to, "v9.9.6", was);
        Check("Basalt does not work in the new folder: said so, and no program is there", wrong != null && wrong.Contains("v9.9.6") && was.Count == 0 && !File.Exists(P(to, "BasaltTray.exe")) && Text(P(to, "settings.json")).Contains("light"), wrong);
        var shares = new List<double>(); Job job = NewJob(to); job.Share = shares.Add; Reset(); wrong = Mover.Bring(job, exe, root, data, to, "v9.8.0", was); var there = new Updater(to);
        Check("moved: the same Basalt, without a download, and checked there", wrong == null && there.Installed == "v9.8.0" && !Log().Any(l => l.Contains("/blob/basalt")) && Text(P(to, "logs", "update.log")).Contains("doctor: all checks passed") && shares.Any(x => x > 0) && shares.Last() == 0, wrong ?? string.Join(", ", Log()));
        Check("        with a Python part of its own, and no mark of Program Files", Directory.Exists(P(to, "current", ".venv")) && Text(P(to, "current", ".venv", "pyvenv.cfg")) != Text(P(root, "current", ".venv", "pyvenv.cfg")) && !File.Exists(P(to, "versions", "v9.8.0", ".fetched-here")), Text(P(to, "current", ".venv", "pyvenv.cfg")));
        Check("        the program and the user's own settings, not the service's", Text(P(to, "BasaltTray.exe")) == "the program" && Text(P(to, "settings.json")).Contains("dark") && Text(P(to, "basalt-args.txt")).Contains("18760") && Text(P(to, "api-key.txt")) == "key-1\r\n" && Text(P(to, "skipped-version.txt")) == "v9.9.9" && there.Previous == null, "");
        Check("        and the old folder is whole", all(root).SequenceEqual(before) && up.Installed == "v9.8.0", string.Join(", ", all(root)));
        Mover.Undo(was); Check("a no to Windows: the new folder has its own settings again, and no program", Text(P(to, "settings.json")).Contains("light") && !File.Exists(P(to, "BasaltTray.exe")) && !File.Exists(P(to, "api-key.txt")), string.Join(", ", all(to)));
        was.Clear(); Reset(); wrong = Mover.Bring(NewJob(to), exe, root, data, to, "v9.8.0", was); Check("        the next try uses the Basalt that is there", wrong == null && there.Installed == "v9.8.0" && File.Exists(P(to, "BasaltTray.exe")), wrong);

        // With administrator rights.
        wrong = Mover.Empty(NewJob(to), root, () => 5); Check("the service cannot be removed: said so, and nothing is deleted", wrong != null && wrong.StartsWith("The service was not removed") && all(root).SequenceEqual(before), wrong);
        wrong = Mover.Empty(NewJob(to), root, () => 0);
        Check("cleared: only what is not BasaltTray's stays, and the program under another name until the PC restarts", wrong == null && all(root).SequenceEqual(new[] { "BasaltTray.removed.exe", "mine.txt", "models" }) && Mover.Rest(root).OrderBy(x => x).SequenceEqual(new[] { "mine.txt", "models" }), string.Join(", ", all(root)));
        Check("        and what was moved is whole", there.Installed == "v9.8.0" && File.Exists(P(to, "current", "bin", "basalt.exe")) && Mover.Settled(root, to), "");

        // On to a third folder.
        was.Clear(); Reset(); wrong = Mover.Bring(NewJob(third), P(to, "BasaltTray.exe"), to, to, third, "v9.8.0", was); bool ready = Mover.Settled(to, third), self = Mover.Settled(third, third); List<string> left = Mover.Clear(to);
        Check("from one folder to another: the same, and the old one is cleared but for its logs", wrong == null && ready && !self && left.Count == 0 && new Updater(third).Installed == "v9.8.0" && all(to).SequenceEqual(new[] { "logs" }) && !Log().Any(l => l.Contains("/blob/basalt")), wrong ?? string.Join(", ", all(to)));
        File.WriteAllText(P(to, "settings.json"), "other"); Check("        and one whose settings were not taken along is not cleared", !Mover.Settled(to, third), "");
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
class Fake : Service
{
    public int state = 4, starts, stops;
    public Fake(string root) : base(root) { }
    public override bool Here { get { return true; } }
    protected override int State { get { return state; } }
    public override string Start() { starts++; state = 4; return null; }
    public override void Stop() { stops++; state = 1; }
}
