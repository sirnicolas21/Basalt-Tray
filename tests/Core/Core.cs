using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Reflection; using System.Security.AccessControl;
using System.Text.RegularExpressions; using System.Windows.Forms; using ComboBox = System.Windows.Controls.ComboBox;
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static int bad; static string W;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string P(params string[] parts) { return Path.Combine(parts); }
    static string Root(string name) { string r = P(W, name); Directory.CreateDirectory(r); return r; }
    static string Text(string file) { return File.Exists(file) ? File.ReadAllText(file) : ""; }
    static T Get<T>(object o, string f) { return (T)o.GetType().GetField(f, F).GetValue(o); }
    static string Wrong(SettingsWindow w) { var a = new object[] { null }; return (string)typeof(SettingsWindow).GetMethod("Wrong", F).Invoke(w, a); }
    // One of the window's parts, by its text.
    class Part
    {
        public object It; public Part(object it) { It = it; }
        public string Text { get { return Wpf.Text(It); } set { Wpf.Type(It, value); } }
        public bool On { get { return ((System.Windows.Controls.CheckBox)It).IsChecked == true; } set { ((System.Windows.Controls.CheckBox)It).IsChecked = value; } }
    }
    static Part Of(SettingsWindow w, string n) { return new Part(Get<object>(w, n)); }

    [STAThread] static int Main(string[] a)
    {
        W = a[0]; Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        // ---- the options line ----
        string mine = "--alias qwen4:35b-a3b --port 11434 --max-running 2 --kv int8 --max-context 262144 --ple-io direct --vision dynamic --idle-unload 900 --lazy";
        Options o = Options.Parse(mine);
        Func<string, string> context = text => { var f = Figure.Parse(text); return Figure.Context(n => { double v; return f.TryGetValue("basalt_" + n, out v) ? v : double.NaN; }); }; string two = "basalt_request_slots 2\nbasalt_max_context_tokens 262144\nbasalt_kv_cache_used_tokens 145000\nbasalt_kv_cache_capacity_tokens ";
        Check("the context: room for two conversations, less than that, one slot, and no figures", context(two + "524288") == "Context 145k / 2 \u00d7 262k" && context(two + "300000") == "Context 145k / 300k" && context(two.Replace("slots 2", "slots 1") + "262144") == "Context 145k / 262k" && context(two) == "Context 145k" && context("") == "", context(two + "524288"));
        // ---- the round comb ----
        var ring = new Comb(); ring.SetRound(new PointF(84, 84), 84, 576, 1); var dots = Enumerable.Range(0, ring.Count).Select(ring.Center).Concat(ring.Hole).ToArray(); Func<PointF, PointF, double> gapOf = (p, q) => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));
        double least = dots.SelectMany((p, i) => dots.Skip(i + 1).Select(q => gapOf(p, q))).Min(), most5 = dots.Max(p => gapOf(p, new PointF(84, 84)));
        Check("576 experts as a disc: a hole of 7 cells, none on another, all inside, and the same from both sides", ring.Count == 576 && ring.Hole.Count() == 7 && Math.Abs(least - ring.Wide - 1) < .01 && most5 + ring.High / 2 < 84.01 && dots.All(p => dots.Any(q => Math.Abs(168 - p.X - q.X) < .01 && Math.Abs(p.Y - q.Y) < .01)), "nearest " + least.ToString("0.00") + ", most5 " + most5.ToString("0.0"));
        var fill5 = new CombFill(); Func<float, int> fillTo = share => { fill5.Start(share); return Enumerable.Range(0, 576).Count(i => fill5.Has(ring, i)); }; int[] fulls = { fillTo(0), fillTo(.5f), fillTo(1) }; fill5.Start(.3f); double rim = Enumerable.Range(0, 576).Where(i => !fill5.Has(ring, i)).Max(i => gapOf(ring.Center(i), new PointF(84, 84))), core = Enumerable.Range(0, 576).Where(i => fill5.Has(ring, i)).Min(i => gapOf(ring.Center(i), new PointF(84, 84)));
        Check("        it fills from the rim inward, by as many cells as the share says", fulls[0] == 0 && Math.Abs(fulls[1] - 288) <= 1 && fulls[2] == 576 && core + .01 >= rim, string.Join(" ", fulls)); ring.Set(new RectangleF(0, 0, 200, 40), 10, 3, 8, 1);
        Check("        and laid out in rows again it is an ordinary comb", ring.Count == 30 && !ring.Hole.Any());
        // ---- the programs on the GPU ----
        Func<string, double, KeyValuePair<string, double>> row = (n, v) => new KeyValuePair<string, double>(n, v); string gpu = "luid_0x00000000_0x00016A80_phys_0", gpu2 = "luid_0x00000000_0x0001A179_phys_0";
        var rows = Enumerable.Range(1, 9).Select(i => row("pid_" + i + "_" + gpu, i * 100)).Concat(new[] { row("pid_9_" + gpu2, 99999), row("pid_10_" + gpu.ToLower(), 850), row("pid_x_" + gpu, 7), row("junk", 5), row("pid_11_" + gpu, 0) }).ToList();
        Holders h5 = Holders.Sort(rows, new[] { row(gpu2, 60), row(gpu, 6000) }.ToList(), 5900, i => i >= 9 ? "same" : "p" + i);
        Check("the programs on the GPU: Basalt's card only, one line for a program that runs twice, the largest five first, the rest summed up", string.Join(" ", h5.Top.Select(p => p.Name + "x" + p.Count + "=" + p.Bytes)) == "samex2=1750 p8x1=800 p7x1=700 p6x1=600 p5x1=500" && h5.Others.Count == 4 && h5.Others.Bytes == 1000 && h5.Used == 6000 && h5.Rest == 650, string.Join(" ", h5.Top.Select(p => p.Name + "x" + p.Count + "=" + p.Bytes)) + ", others " + h5.Others.Bytes + ", rest " + h5.Rest);
        Check("the options in use are read into their fields", o.Alias == "qwen4:35b-a3b" && o.Port == "11434" && o.Running == "2" && o.Kv == "int8" && o.Context == "262144" && o.Vision == "dynamic" && o.Idle == "900" && o.Lazy && o.Other == "--ple-io direct", o.Other);
        Check("and written back with nothing lost", string.Join(" ", o.ToString().Split(' ').OrderBy(x => x)) == string.Join(" ", mine.Split(' ').OrderBy(x => x)), o.ToString());
        o = Options.Parse("--port=9000 --alias \"my model\" --vision --image-dir \"C:\\my pics\" --idle-unload 0 --kv=nvfp4 --port 9001");
        Check("= form, quotes, an option without value, a repeat", o.Port == "9001" && o.Alias == "my model" && o.Kv == "nvfp4" && o.Other == "--vision --image-dir \"C:\\my pics\"" && !o.Lazy, o.Other);
        Check("written: quotes where needed, idle 0 left out", o.ToString() == "--alias \"my model\" --port 9001 --kv nvfp4 --vision --image-dir \"C:\\my pics\"", o.ToString());
        Check("an empty line", !Options.Parse("").Any && Options.Parse("").ToString() == "" && Options.Parse("--foo").Other == "--foo", "");

        // ---- settings.json ----
        string r = Root("s1");
        File.WriteAllText(P(r, "settings.json"), "{\"updateOnStart\": false, \"model\": {\"repo\": \"own/repo\", \"file\": \"pack.basalt\"}, \"overlay\": {\"show\": false, \"lines\": 1, \"opacity\": 60}}");
        var s = new Settings(r);
        Check("a 1.7 file without a key: not shared, models folder here", !s.Share && s.ModelFolder == "" && s.Models == P(r, "models"), "");
        File.WriteAllText(P(r, "api-key.txt"), "testkey-not-real");
        s = new Settings(r); Check("a 1.7 file with a key: shared, as before", s.Share, "");
        s.ModelFolder = @"D:\some where\models"; s.Share = false; s.Save(); var s2 = new Settings(r);
        Check("folder and sharing are saved and read back", s2.ModelFolder == @"D:\some where\models" && !s2.Share && s2.Models == @"D:\some where\models" && Text(P(r, "settings.json")).Contains("\"share\": false"), "");
        File.WriteAllText(P(r, "settings.json"), "{\"model\": {\"folder\": \"models\\\\sub\"}, \"network\": {\"share\": \"yes\"}}");
        s2 = new Settings(r); Check("a folder without its whole path, and a wrong kind of value, are not used", s2.ModelFolder == "" && s2.Share, "");
        string empty = Root("s2"); Settings peek = Settings.Peek(empty);
        Check("looking at another folder writes nothing there", Directory.GetFileSystemEntries(empty).Length == 0 && peek.ModelFile == "Qwen4-35B-A3B-NVFP4.basalt", "");

        // ---- server ----
        r = Root("s3"); s = new Settings(r); var server = new Server(r, s);
        Check("not shared: this PC only, no key sent", server.Command().Contains("--host 127.0.0.1") && !server.Shared && server.Key == "" && server.Port == 11434, server.Command());
        s.Share = true; Check("sharing without a key file stays off", !server.Shared && server.Command().Contains("--host 127.0.0.1"), "");
        server.SetKey(""); string key = Text(P(r, "api-key.txt"));
        Check("a new key is 64 hex characters", Regex.IsMatch(key, "^[0-9a-f]{64}$") && server.Shared && server.Command().Contains("--host 0.0.0.0 --api-key-file \"" + P(r, "api-key.txt") + "\""), "");
        server.SetKey(key); Check("a key that is there is kept", Text(P(r, "api-key.txt")) == key, "");
        s.Share = false; Check("a key file with sharing off: this PC only", !server.Shared && server.Key == "" && server.Command().Contains("--host 127.0.0.1"), "");
        s.ModelFolder = @"D:\else\models"; Check("the model is taken from the folder that is set", server.Command().StartsWith("serve \"D:\\else\\models\\Qwen4-35B-A3B-NVFP4.basalt\" "), "");
        server.SaveArgs("--alias x"); Check("no port in the options: Basalt's own 8080", server.Port == 8080, "");

        // ---- talking to Basalt: a listener here plays its part ----
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); int at = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
            string heard = ""; string reply = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 28\r\nConnection: close\r\n\r\n{\"loaded\":true,\"percent\":40}"; int stall = 0;
            var th = new System.Threading.Thread(() => { try { while (true) using (var c = l.AcceptTcpClient()) { var st = c.GetStream(); var buf = new byte[8192]; int n = st.Read(buf, 0, buf.Length); System.Threading.Thread.Sleep(80); if (st.DataAvailable) n += st.Read(buf, n, buf.Length - n);
                heard = System.Text.Encoding.UTF8.GetString(buf, 0, n); if (stall > 0) System.Threading.Thread.Sleep(stall); byte[] o2 = System.Text.Encoding.ASCII.GetBytes(reply); try { st.Write(o2, 0, o2.Length); } catch (IOException) { } } } catch (Exception) { } }) { IsBackground = true }; th.Start();
            string rr = Root("s4"); var ss = new Settings(rr); var sv = new Server(rr, ss); typeof(Server).GetField("port", F).SetValue(sv, at);
            var h = sv.AskHere().Health; string url = "http://127.0.0.1:" + at;
            Check("health is asked and read: a bool and a whole number", heard.StartsWith("GET /health HTTP/1.1") && !heard.Contains("Authorization") && h["loaded"] is bool && (bool)h["loaded"] && h["percent"] is int && (int)h["percent"] == 40, heard.Split('\r')[0]);
            ss.Share = true; File.WriteAllText(P(rr, "api-key.txt"), "testkey-not-real\r\n");
            string ans = Server.Send(url, sv.HereKey, "POST", "/unload", "{\"a\":\"\u00e9\"}");
            Check("a POST carries the key, the JSON type and the body", heard.StartsWith("POST /unload HTTP/1.1") && heard.Contains("Authorization: Bearer testkey-not-real\r\n") && heard.Contains("Content-Type: application/json\r\n") && heard.Contains("Content-Length: 10\r\n") && heard.EndsWith("{\"a\":\"\u00e9\"}") && ans.Contains("percent"), heard.Replace("\r\n", " | "));
            reply = "HTTP/1.1 503 Service Unavailable\r\nContent-Length: 4\r\nConnection: close\r\n\r\nbusy";
            try { Server.Send(url, sv.HereKey, "POST", "/unload", "{}"); Check("an error answer is thrown with its number", false, "no error"); }
            catch (System.Net.Http.HttpRequestException e) { Check("an error answer is thrown with its number", e.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable, e.Message); }
            stall = 3000; var clock = System.Diagnostics.Stopwatch.StartNew();
            try { Server.Send(url, sv.HereKey, "GET", "/metrics", null, 700); Check("an answer that takes too long is given up", false, "no error"); }
            catch (TimeoutException e) { Check("an answer that takes too long is given up", clock.ElapsedMilliseconds < 2500, e.Message + " after " + clock.ElapsedMilliseconds + " ms"); }
            l.Stop(); typeof(Server).GetField("port", F).SetValue(sv, 9);
            try { Server.Send("http://127.0.0.1:9", "", "GET", "/health", null); Check("no server at all", false, "no error"); }
            catch (System.Net.Http.HttpRequestException e) { Check("no server at all: an error without a number", e.StatusCode == null, e.Message); }
        }

        // ---- the firewall: looked at only ----
        Console.WriteLine("        rule for port 11434 on this PC: " + (Firewall.Open(11434) ? "there" : "not there"));
        Check("no rule for a port that has none", !Firewall.Open(18766), "");
        Console.WriteLine("        " + Firewall.Command(18766));

        // ---- the window ----
        Func<SettingsWindow, string> chosen = x => { object p = Get<object>(x, "chosen"); return p.GetType().GetField("Repo").GetValue(p) + "/" + p.GetType().GetField("File").GetValue(p); };
        string realReleases = Updater.Releases; Updater.Releases = "http://127.0.0.1:18766/";      // these windows ask nobody
        string from = Root("from"); Directory.CreateDirectory(P(from, "models")); File.WriteAllText(P(from, "models", "pack.basalt"), "x");
        File.WriteAllText(P(from, "settings.json"), "{\"updateOnStart\": false, \"model\": {\"repo\": \"own/repo\", \"file\": \"pack.basalt\"}, \"overlay\": {\"show\": false, \"lines\": 1, \"opacity\": 60, \"position\": \"top-right\"}}");
        File.WriteAllText(P(from, "basalt-args.txt"), "--port 18765 --alias test --max-context 4096 --lazy --ple-io ram\r\n"); File.WriteAllText(P(from, "api-key.txt"), "testkey-not-real");
        r = Root("w1"); s = new Settings(r); server = new Server(r, s);
        var w = new SettingsWindow(r, s, server, true, () => false);
        Func<string, Part> f = n => Of(w, n);
        Check("a new folder shows the defaults", f("folder").Text == P(r, "models") && chosen(w) == "jesdga/Qwen4-35B-A3B-Basalt/Qwen4-35B-A3B-NVFP4.basalt" && f("port").Text == "11434" && f("context").Text == "262144" && f("kv").Text == "int8"
            && f("vision").Text == "dynamic" && f("idle").Text == "900" && f("lazy").On && !f("share").On && f("other").Text == "--ple-io direct" && Wrong(w) == null, f("other").Text);
        var tries = new[] { "port=70000", "port=", "context=many", "running=0", "idle=-5", "idle=soon", "folder=models", "alias=a\"b", "other=--host 0.0.0.0", "other=--api-key-file=k.txt", "other=--port 5", "other=--lazy", "other=--image-dir \"C:\\a b", "kv=a b" };
        var said = new List<string>();
        foreach (string t in tries)
        {
            string name = t.Split('=')[0], was = f(name).Text; f(name).Text = t.Substring(name.Length + 1);
            string wrong = Wrong(w); if (wrong == null) said.Add("ACCEPTED " + t); else said.Add(wrong); f(name).Text = was;
        }
        Check("14 wrong entries are each refused with a reason", !said.Any(x => x.StartsWith("ACCEPTED")) && Wrong(w) == null, string.Join(" | ", said.Where(x => x.StartsWith("ACCEPTED"))));
        foreach (string x in said.Distinct()) Console.WriteLine("        " + x);
        f("context").Text = ""; f("running").Text = ""; f("kv").Text = ""; f("idle").Text = ""; f("alias").Text = ""; f("other").Text = "";
        Check("fields may be left empty, for Basalt's own defaults", Wrong(w) == null && typeof(SettingsWindow).GetMethod("Typed", F).Invoke(w, null).ToString() == "--port 11434 --vision dynamic --lazy", typeof(SettingsWindow).GetMethod("Typed", F).Invoke(w, null));
        typeof(SettingsWindow).GetMethod("Take", F).Invoke(w, new object[] { from });
        Check("another folder's settings are put into the fields", f("folder").Text == P(from, "models") && chosen(w) == "own/repo/pack.basalt" && f("model").Text == "pack" && f("port").Text == "18765" && f("alias").Text == "test" && f("context").Text == "4096"
            && f("kv").Text == "" && f("vision").Text == "off" && f("idle").Text == "0" && f("other").Text == "--ple-io ram" && f("share").On, f("folder").Text);
        Check("nothing is written before OK", !File.Exists(P(r, "api-key.txt")) && s.ModelRepo != "own/repo" && s.Show, "");
        w.Store(); s2 = new Settings(r);
        Check("OK saves them: model folder, options, key, and the overlay's look", s2.ModelFolder == P(from, "models") && s2.ModelRepo == "own/repo" && s2.Share && !s2.Show && !s2.TwoLines && s2.Opacity == 60 && !s2.UpdateOnStart
            && Text(P(r, "basalt-args.txt")).Trim() == "--alias test --port 18765 --max-context 4096 --lazy --ple-io ram" && Text(P(r, "api-key.txt")) == "testkey-not-real", Text(P(r, "basalt-args.txt")).Trim());
        Check("the other folder is untouched", Directory.GetFileSystemEntries(from).Length == 4 && Text(P(from, "basalt-args.txt")).StartsWith("--port 18765 --alias test"), "");
        w.Close();
        // this folder has the model itself: its own models folder stays
        r = Root("w2"); Directory.CreateDirectory(P(r, "models")); File.WriteAllText(P(r, "models", "pack.basalt"), "x"); s = new Settings(r); server = new Server(r, s);
        w = new SettingsWindow(r, s, server, false, () => true); f = n => Of(w, n);
        typeof(SettingsWindow).GetMethod("Take", F).Invoke(w, new object[] { from });
        w.Store(); Check("a folder that has the model keeps its own", f("folder").Text == P(r, "models") && new Settings(r).ModelFolder == "", f("folder").Text);
        w.Close();

        // ---- the API key ----
        r = Root("k1"); s = new Settings(r); server = new Server(r, s); string keyFile = P(r, "api-key.txt");
        Func<string, bool, string> save = (typed, on) => { var x = new SettingsWindow(r, s, server, false, () => false); if (typed != null) Of(x, "key").Text = typed; Of(x, "share").On = on; string no = Wrong(x); if (no == null) x.Store(); x.Close(); return no; };
        save("not-shared", false); bool noFile = !File.Exists(keyFile); save(" my-Own_key+1 ", true);
        Check("a key of the user's own is taken, and only when sharing is on", noFile && File.ReadAllText(keyFile) == "my-Own_key+1" && server.HereKey == "my-Own_key+1", noFile);
        w = new SettingsWindow(r, s, server, false, () => false); Check("it is shown again, covered until Show is ticked", Of(w, "key").Text == "my-Own_key+1" && !Get<Ui.Secret>(w, "key").Shown && Get<Ui.Secret>(w, "key").IsEnabled); Of(w, "show").On = true; Check("        and then to be read", Get<Ui.Secret>(w, "key").Shown);
        typeof(SettingsWindow).GetMethod("Take", F).Invoke(w, new object[] { from }); Check("another folder's key does not replace it", Of(w, "key").Text == "my-Own_key+1"); w.Close();
        save(null, true); bool kept = server.HereKey == "my-Own_key+1", refused = save("two words", true) != null && save("κλειδί", true) != null && server.HereKey == "my-Own_key+1"; save("", true);
        Check("left alone it stays, one that cannot be is refused, and emptied a new one is made", kept && refused && System.Text.RegularExpressions.Regex.IsMatch(server.HereKey, "^[0-9a-f]{64}$"), kept + " " + refused);
        File.WriteAllText(keyFile, "first-line\r\nsecond"); Check("of a key file with more lines the first is the key, as Basalt reads it", server.HereKey == "first-line");

        // ---- Basalt's own list of models ----
        string list = Environment.GetEnvironmentVariable("BASALT_TEST_LIST");        // models.json of an installed Basalt 0.11.0, else the one on GitHub
        string real = string.IsNullOrEmpty(list) ? Web.GetText(Catalog.Source + "v0.11.0/docs/models/models.json") : File.ReadAllText(list);
        Catalog cat = Catalog.Read(real);
        Catalog.Model q4 = cat.Find("jesdga/Qwen4-35B-A3B-Basalt", "Qwen4-35B-A3B-NVFP4.basalt"), g12 = cat.Find("jesdga/Gemma-4-Basalt", "Gemma-4-12B-it-F8.basalt");
        Console.WriteLine("        " + string.Join(", ", cat.Models.Select(m => m.Name)));
        Check("the installed Basalt's list: the 13 models that have files", cat.Models.Count == 13 && cat.Models.All(m => m.Packs.Length > 0 && m.Repo.Contains("/")), cat.Models.Count);
        Check("a model's repository, files and what Basalt recommends", q4 != null && q4.Packs.Length == 2 && string.Join(",", q4.Kv) == "int8,nvfp4" && q4.Context == 262144 && q4.Images, q4 == null ? "none" : q4.Name + " " + string.Join(",", q4.Kv) + " " + q4.Context);
        Check("models that share a repository are told apart by the file", g12 != null && g12.Context == 131072 && !g12.Images && string.Join(",", g12.Kv) == "fp8"
            && cat.Find("jesdga/gemma-4-basalt", "other.basalt") != null && cat.Find("jesdga/Gemma-4-Basalt", "other.basalt") != g12 && cat.Find("no/such", "x.basalt") == null, g12 == null ? "none" : g12.Name);
        Catalog odd = Catalog.Read("{\"models\":[{\"name\":\"a\",\"pack\":\"https://evil.example/x/y\",\"packs\":[\"a.basalt\"]},"
            + "{\"name\":\"b\",\"pack\":\"https://huggingface.co/o/r\",\"input\":\"image\",\"packs\":[\"..\\\\x.basalt\",\"sub/y.basalt\",\"ok.basalt\",7],\"recommend\":{\"kv\":[\"int8\",\"a b\"],\"context\":\"many\"}},"
            + "{\"name\":\"c\",\"pack\":\"https://huggingface.co/o/r/tree/main\",\"packs\":[\"c.basalt\"]},{\"pack\":\"https://huggingface.co/o/r2\",\"packs\":[\"d.basalt\"]},\"text\",{\"name\":\"e\",\"pack\":null,\"packs\":[]},"
            + "{\"name\":\"f\",\"pack\":\"https://huggingface.co/o/r3\",\"packs\":\"f.basalt\",\"recommend\":7}]}");
        Check("a list with odd entries: only what is plain is taken", odd.Models.Count == 1 && odd.Models[0].Name == "b" && string.Join(",", odd.Models[0].Packs) == "ok.basalt" && string.Join(",", odd.Models[0].Kv) == "int8" && odd.Models[0].Context == 0 && !odd.Models[0].Images,
            string.Join(" | ", odd.Models.Select(m => m.Name + ":" + m.Repo + ":" + string.Join(",", m.Packs))));
        bool threw = false; try { Catalog.Read("[1]"); } catch (System.Text.Json.JsonException) { threw = true; }
        r = Root("c1"); Directory.CreateDirectory(P(r, "current", "docs", "models"));
        bool none = Catalog.Local(r) == null; File.WriteAllText(P(r, "current", "docs", "models", "models.json"), "{\"models\": [");
        Check("no list, an empty one, a broken one", threw && Catalog.Read("{}").Models.Count == 0 && Catalog.Read("{\"models\": 5}").Models.Count == 0 && none && Catalog.Local(r) == null, "");

        // ---- the window with that list ----
        r = Root("w3"); Directory.CreateDirectory(P(r, "current", "docs", "models")); File.WriteAllText(P(r, "current", "docs", "models", "models.json"), real); Directory.CreateDirectory(P(r, "models"));
        s = new Settings(r); server = new Server(r, s); w = new SettingsWindow(r, s, server, true, () => false); f = n => Of(w, n);
        var model = (ComboBox)f("model").It; var kv = (ComboBox)f("kv").It; int files = cat.Models.Sum(m => m.Packs.Length);
        Func<string, object> entry = pack => model.Items.Cast<object>().First(x => (string)x.GetType().GetField("File").GetValue(x) == pack);
        Check("the window lists them, a line for each file, and shows the one that is set", model.Items.Count == files && files > 13 && model.SelectedItem == entry("Qwen4-35B-A3B-NVFP4.basalt") && string.Join(",", kv.Items.Cast<string>()) == "int8,nvfp4" && kv.Text == "int8"
            && f("context").Text == "262144" && Wrong(w) == null, model.SelectedItem + " / files " + model.Items.Count + " / kv " + string.Join(",", kv.Items.Cast<string>()));
        string[] names = model.Items.Cast<object>().Select(x => x.ToString()).ToArray();
        Check("no two lines read the same, and each has room in the box", names.Distinct().Count() == names.Length && names.All(x => TextRenderer.MeasureText(x, new Font("Segoe UI", 13, GraphicsUnit.Pixel)).Width < 280), string.Join(" | ", names));
        f("context").Text = "8192"; model.SelectedItem = entry("Gemma-4-12B-it-F8.basalt");
        Check("picking a model sets its file and recommended options", chosen(w) == "jesdga/Gemma-4-Basalt/Gemma-4-12B-it-F8.basalt" && kv.Text == "fp8" && f("context").Text == "131072" && f("vision").Text == "off"
            && f("port").Text == "11434" && f("other").Text == "--ple-io direct" && Wrong(w) == null, chosen(w) + " " + kv.Text + " " + f("context").Text + " " + f("vision").Text);
        Check("nothing is saved by picking", new Settings(r).ModelRepo == "jesdga/Qwen4-35B-A3B-Basalt" && !File.Exists(P(r, "basalt-args.txt")) || Text(P(r, "basalt-args.txt")).Contains("int8"), Text(P(r, "basalt-args.txt")));
        model.SelectedItem = entry("Qwen4-35B-A3B-NVFP4.basalt");
        Check("back to the first model: the options it had, also the one that was typed", kv.Text == "int8" && f("vision").Text == "dynamic" && f("context").Text == "8192", kv.Text + " " + f("vision").Text + " " + f("context").Text);
        var note = f("fileNote"); Func<int, string> wait = ms => { var until = DateTime.Now.AddMilliseconds(ms); while (note.Text == "" && DateTime.Now < until) { Application.DoEvents(); System.Threading.Thread.Sleep(50); } return note.Text; };
        string size = wait(20000); Check("REAL Hugging Face: the size of a file that is not there yet", size == "32.0 GB to download.", size);
        File.WriteAllText(P(r, "models", "Qwen4-35B-A3B-MXFP8.basalt"), new string('x', 2000)); f("context").Text = "65536"; model.SelectedItem = entry("Qwen4-35B-A3B-MXFP8.basalt");
        Check("another file of the same model keeps the options, and one that is in the folder is said to be there", f("context").Text == "65536" && kv.Text == "int8" && note.Text == "In the folder already, 0.0 GB.", f("context").Text + " " + note.Text);
        w.Store(); s2 = new Settings(r);
        Check("OK saves the picked file and the options", s2.ModelFile == "Qwen4-35B-A3B-MXFP8.basalt" && s2.ModelRepo == "jesdga/Qwen4-35B-A3B-Basalt" && Text(P(r, "basalt-args.txt")).Contains("--kv int8 --max-context 65536"), s2.ModelFile + " | " + Text(P(r, "basalt-args.txt")).Trim());
        w.Close();
        s.ModelRepo = "own/repo"; s.ModelFile = "pack.basalt"; w = new SettingsWindow(r, s, server, false, () => false); f = n => Of(w, n); model = (ComboBox)f("model").It; kv = (ComboBox)f("kv").It;
        Check("a model from the models window that is not in Basalt's list is shown by its file name and repository, takes any KV kind, and stays set", model.Items.Count == files + 1 && Wpf.Text(model) == "pack  ·  own/repo" && kv.Items.Count == 6 && Wrong(w) == null, Wpf.Text(model));
        f("context").Text = "5000"; f("vision").Text = "off"; object ours = model.SelectedItem; entry = pack => model.Items.Cast<object>().First(x => (string)x.GetType().GetField("File").GetValue(x) == pack);
        model.SelectedItem = entry("Gemma-4-12B-it-F8.basalt"); bool other = f("context").Text == "131072"; model.SelectedItem = ours;
        Check("        and gets its own options back after a look at another model", other && f("context").Text == "5000" && f("vision").Text == "off", f("context").Text + " " + f("vision").Text);
        w.Store(); Check("        and is saved as it was", new Settings(r).ModelRepo == "own/repo" && new Settings(r).ModelFile == "pack.basalt", new Settings(r).ModelFile);
        w.Close();

        // ---- no Basalt in the folder yet: the newest release's list ----
        r = Root("w4"); s = new Settings(r); server = new Server(r, s); w = new SettingsWindow(r, s, server, true, () => false); f = n => Of(w, n); model = (ComboBox)f("model").It;
        for (int i = 0; i < 40; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
        var part = new SettingsWindow(P(W, "w3"), new Settings(P(W, "w3")) { ModelRepo = "jesdga/Qwen4-35B-A3B-Basalt", ModelFile = "Qwen4-35B-A3B-OLD.basalt" }, server, false, () => false); Of(part, "context").Text = "7000";
        var parts = Get<ComboBox>(part, "model"); parts.SelectedItem = parts.Items.Cast<object>().First(x => x.ToString() == "Qwen4 35B A3B  ·  NVFP4");
        Check("from a file that the list has no more to another of the same model: the options stay", Of(part, "context").Text == "7000", Of(part, "context").Text); part.Close();
        Check("GitHub cannot be reached: the model that is set is the only one", model.Items.Count == 1 && Wpf.Text(model) == "Qwen4-35B-A3B-NVFP4" && Wrong(w) == null, model.Items.Count);
        w.Close();
        Updater.Releases = realReleases;
        w = new SettingsWindow(r, s, server, true, () => false); f = n => Of(w, n); model = (ComboBox)f("model").It;
        var end = DateTime.Now.AddSeconds(25); while (model.Items.Count == 1 && DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
        Check("REAL GitHub: the list of the newest release arrives and the model that is set is shown", model.Items.Count > 13 && Wpf.Text(model).StartsWith("Qwen4 35B A3B"), model.Items.Count + " / " + model.SelectedItem);
        w.Close();
        Dictionary<string, long> sizes = ModelPack.Sizes("jesdga/Qwen4-35B-A3B-Basalt");
        Check("REAL Hugging Face: the repository's files with their sizes", sizes.Count >= 2 && sizes["qwen4-35b-a3b-nvfp4.basalt"] == 34384266513L, sizes.Count);

        // ---- language and theme ----
        r = Root("l1"); File.WriteAllText(P(r, "settings.json"), "{\"language\": \"el\", \"theme\": \"dark\", \"overlay\": {\"lines\": 1}}"); s = new Settings(r);
        Check("language and theme are read from settings.json", s.Language == "el" && s.Theme == "dark" && !s.TwoLines, s.Language + " " + s.Theme);
        s.Save(); Check("and written to it", Text(P(r, "settings.json")).Contains("\"language\": \"el\",") && Text(P(r, "settings.json")).Contains("\"theme\": \"dark\",") && new Settings(r).Theme == "dark", "");
        File.WriteAllText(P(r, "settings.json"), "{\"language\": \"xx\", \"theme\": 5}"); s = new Settings(r);
        Check("a value that makes no sense, or none: as Windows is set", s.Language == "system" && s.Theme == "system" && new Settings(Root("l2")).Language == "system", s.Language + " " + s.Theme);
        Lang.Use("el");
        Check("Greek: a text, a text with a number in it, and one that has no translation", Lang.T("Start") == "Εκκίνηση" && Lang.T("Loading model {0}%", 40) == "Φόρτωση μοντέλου 40%" && Lang.T("no such text {0}", 1) == "no such text 1", Lang.T("Loading model {0}%", 40));
        Lang.Use("en"); Check("English", Lang.T("Start") == "Start" && Lang.T("Loading model {0}%", 40) == "Loading model 40%", "");
        Lang.Use("system"); Console.WriteLine("        Windows shows " + System.Globalization.CultureInfo.CurrentUICulture.Name + ", so \"system\" gives: " + Lang.T("Start"));
        foreach (string lang in new[] { "en", "el" })
        {
            Lang.Use(lang); var tight = new List<string>(); int seen = 0;
            foreach (bool first in new[] { true, false })
            {
                r = P(W, "w3"); s = new Settings(r); s.Language = lang; server = new Server(r, s); w = new SettingsWindow(r, s, server, first, () => false);
                w.Show(); for (int k = 0; k < 15; k++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                seen += Wpf.All<System.Windows.Controls.TextBlock>((System.Windows.DependencyObject)w.Content).Count(); string cut = Wpf.Tight(w); if (cut != "") tight.Add(cut); Wpf.Save(w, P(W, "window-" + lang + (first ? "-first" : "") + ".png"));
                if (!first)
                {
                    f = n => Of(w, n); var lg = (ComboBox)f("language").It; var th = (ComboBox)f("theme").It;
                    Check(lang + ": the window shows the language and theme that are set, and OK saves a change", lg.SelectedIndex == (lang == "en" ? 1 : 2) && th.SelectedIndex == 0 && (string)th.Items[2] == (lang == "en" ? "Dark" : "Σκούρο") && Wrong(w) == null, lg.SelectedIndex + " " + th.SelectedIndex);
                    var box1 = (ComboBox)f("kv").It; box1.SelectedItem = box1.Items[0]; string first1 = box1.Text; box1.Text = "own"; box1.IsDropDownOpen = true; Application.DoEvents(); bool stays = box1.Text == "own"; box1.SelectedItem = box1.Items[0]; box1.IsDropDownOpen = false; Check("        a kind that was typed over can be picked again", first1 != "" && stays && box1.Text == first1, first1 + " " + stays + " " + box1.Text);
                    th.SelectedIndex = 2; lg.SelectedIndex = 0; w.Store(); s2 = new Settings(r); Check("        saved", s2.Theme == "dark" && s2.Language == "system", s2.Theme + " " + s2.Language);
                    th.SelectedIndex = 0; w.Store();
                    if (lang == "el") { f("port").Text = "0"; Check("        a wrong entry is refused in Greek", Wrong(w) == "Η θύρα είναι αριθμός από 1 έως 65535.", Wrong(w)); }
                }
                w.Close();
            }
            Check(lang + ": all " + seen + " labels, boxes and buttons of the window have room for their text", tight.Count == 0, string.Join(" | ", tight));
        }
        Lang.Use("en");

        // ---- Basalt as a Windows service: the real class, on a PC that has no such service ----
        r = Root("v1"); var real0 = new Service(r);
        bool installed = real0.Elsewhere != null || real0.Here;     // the service of a Basalt that is in use here: it is left alone
        if (installed) Console.WriteLine("skip  Basalt is installed as a service on this PC, so the service is not tried");
        else Check("no service on this PC: not here, not elsewhere, not running", !real0.Here && real0.Elsewhere == null && !real0.Running, real0.Elsewhere);
        var tick = System.Diagnostics.Stopwatch.StartNew(); string cannot = installed ? "" : real0.Start(); if (!installed) real0.Stop();
        if (!installed) Check("starting and stopping it says why not, at once", cannot == "Windows does not let this account start or stop the Basalt service." && tick.ElapsedMilliseconds < 2000, cannot + " " + tick.ElapsedMilliseconds + " ms");
        File.WriteAllText(Place.Ready(P(r, "logs", "basalt.log")), "12:00:01 first\r\n12:00:02 [server] last words\r\n\r\n");
        Check("the last line of Basalt's log, without its time", real0.LastLine == "[server] last words" && new Service(Root("v0")).LastLine == "", real0.LastLine);
        Check("who may start and stop it: Windows' usual list and the one user", Service.Access("S-1-5-21-1-2-3-1001").EndsWith("(A;;CCLCSWLOCRRC;;;SU)(A;;CCLCSWRPWPLOCRRC;;;S-1-5-21-1-2-3-1001)") && Service.Access("x").StartsWith("D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)"), "");

        // ---- who else can change what the service runs ----
        r = Root("v3"); Directory.CreateDirectory(P(r, "current", "bin")); string exe3 = P(r, "current", "bin", "basalt.exe"), args3 = P(r, "basalt-args.txt"); File.WriteAllText(exe3, ""); File.WriteAllText(args3, "");
        var me3 = System.Security.Principal.WindowsIdentity.GetCurrent().User; var all3 = new System.Security.Principal.SecurityIdentifier("S-1-1-0"); string name3 = all3.Translate(typeof(System.Security.Principal.NTAccount)).Value;
        Action<string, FileSystemRights, bool> give = (path, right, others) =>
        {
            FileSystemSecurity x = Directory.Exists(path) ? new DirectorySecurity() : new FileSecurity(); x.SetAccessRuleProtection(true, false);
            var on = Directory.Exists(path) ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
            x.AddAccessRule(new FileSystemAccessRule(me3, FileSystemRights.FullControl, on, PropagationFlags.None, AccessControlType.Allow));
            if (others) x.AddAccessRule(new FileSystemAccessRule(all3, right, on, PropagationFlags.None, AccessControlType.Allow));
            if (x is DirectorySecurity ds) new DirectoryInfo(path).SetAccessControl(ds); else new FileInfo(path).SetAccessControl((FileSecurity)x);
        };
        // The test program stands for BasaltTray.exe, and its own folder's rights are not this test's.
        string me4 = me3.Translate(typeof(System.Security.Principal.NTAccount)).Value, programs = Place.Programs, home = Place.Mine; Place.Programs = W;
        Func<string[]> writers = () => { var own = new List<string>(); typeof(Service).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { own, new FileInfo(Environment.ProcessPath) }); return Service.Writers(r).Except(own.Where(n => n != name3 && n != me4)).ToArray(); };
        foreach (string x in new[] { r, P(r, "current", "bin"), exe3, args3 }) give(x, 0, false);
        Check("a folder that this user can write to: named, as the service would have more rights than the user's programs", writers().SequenceEqual(new[] { me4 }), string.Join(", ", writers()));
        give(r, FileSystemRights.ReadAndExecute, true); Check("        others who can only read it are not", writers().SequenceEqual(new[] { me4 }), string.Join(", ", writers()));
        give(r, FileSystemRights.Modify, true); Check("        others who can change it are, once", writers().OrderBy(n => n).SequenceEqual(new[] { me4, name3 }.OrderBy(n => n)), string.Join(", ", writers()));
        give(r, 0, false); give(exe3, FileSystemRights.Write, true); Check("        and so are those who can change only Basalt's program", writers().Contains(name3), string.Join(", ", writers()));
        give(exe3, 0, false); give(r, FileSystemRights.Modify, true); string inner = P(r, "inner"); Directory.CreateDirectory(inner); give(inner, 0, false);
        Check("        and those who can change a folder above it", Service.Writers(inner).Contains(name3), string.Join(", ", Service.Writers(inner)));

        // ---- where a Basalt with more rights looks for CUDA ----
        Place.Programs = programs; string common = P(programs, "Common Files"), windows = Environment.SystemDirectory + ";" + Environment.GetFolderPath(Environment.SpecialFolder.Windows); Native.MakeJunction(P(r, "to-common"), common);
        string found5 = Tools.Search(string.Join(";", r, " \"" + common + "\\\" ", ".", "", "x:bad|", P(programs, "not there"), P(r, "to-common"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), P(common, "..", "..", "Users")));
        Check("search path: Windows, and folders under Program Files, where they really are. None that the user can write to", found5 == windows + ";" + common, found5); Directory.Delete(P(r, "to-common"));
        Place.Programs = W; Check("        nor one under Program Files that others can change", Place.Kept(inner) && Tools.Search(inner) == windows, Tools.Search(inner));

        Place.Programs = programs; string own5 = Tools.Search(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? ""); Check("        what is left of this PC's own", own5.StartsWith(windows) && own5.Substring(windows.Length).Split(';', StringSplitOptions.RemoveEmptyEntries).All(x => Place.Kept(x)), own5.Substring(windows.Length)); Place.Programs = W;

        // ---- logs ----
        string old5 = Root("v6"); File.WriteAllText(P(old5, "basalt.log"), "one"); File.WriteAllText(P(old5, "overlay.log"), "old"); File.WriteAllText(P(old5, "mine.log"), "x"); Place.Ready(Place.Log(old5, "overlay.log")); File.WriteAllText(P(old5, "logs", "overlay.log"), "new");
        using (new FileStream(P(old5, "update.log"), FileMode.Create, FileAccess.Write, FileShare.Read)) Place.Gather(old5); bool held = File.Exists(P(old5, "update.log")); Place.Gather(old5);
        Check("logs that lie beside the settings go into their folder, one in use the next time, and no other file does", held && Text(P(old5, "logs", "basalt.log")) == "one" && File.Exists(P(old5, "logs", "update.log")) && Text(P(old5, "logs", "overlay.log")) == "new" && File.Exists(P(old5, "mine.log")) && !File.Exists(P(old5, "basalt.log")), string.Join(", ", Directory.GetFiles(old5, "*", SearchOption.AllDirectories).Select(Path.GetFileName)));

        // ---- Program Files, with a folder of the test in its place ----
        string pf = Root("pf"); Place.Programs = pf; Place.Mine = P(Root("v4"), "mine"); r = Place.Home; Directory.CreateDirectory(r); string outside = Root("v5");
        Native.MakeJunction(P(outside, "to-pf"), r.TrimEnd('\\')); Directory.CreateDirectory(pf + "x\\BasaltTray");
        Check("a folder is under Program Files: itself, through a link, and not by a like name", r == P(pf, "BasaltTray") + "\\" && Place.Kept(r) && Place.Kept(P(outside, "to-pf")) && !Place.Kept(outside) && !Place.Kept(pf) && !Place.Kept(pf + "x\\BasaltTray"), r);
        Check("        only there the tray's own files are apart", Place.Data(r) == Place.Mine + "\\" && Place.Data(outside) == outside, Place.Data(r));
        File.WriteAllText(P(r, "settings.json"), "{\"theme\": \"dark\"}"); File.WriteAllText(P(r, "basalt-args.txt"), "--port 18770"); string data = Place.Open(r);
        File.WriteAllText(P(r, "settings.json"), "{\"theme\": \"light\"}"); Place.Open(r);
        Check("        settings that someone moved there are taken once, and the user's own stay after that", new Settings(data).Theme == "dark" && Text(P(data, "basalt-args.txt")) == "--port 18770", Text(P(data, "settings.json")));
        Check("the service is not installed from another folder, and service.log says why", Service.Setup(new[] { "--install-service", "S-1-5-21-1-2-3-1001" }, outside) == 4 && Text(P(outside, "logs", "service.log")).Contains("has to be in Program Files"), Text(P(outside, "logs", "service.log")).Trim());
        Native.MakeJunction(P(r, "in"), data.TrimEnd('\\')); Directory.CreateDirectory(P(r, "real")); Native.MakeJunction(P(r, "real", "fine"), P(r, "real"));
        Check("        nor with a link in it that leads out of it. One inside is fine", Service.Astray(r).SequenceEqual(new[] { P(r, "in") }) && !Service.Lock(r) && Text(P(r, "logs", "service.log")).Contains("remove this link first: " + P(r, "in")) && !Text(P(r, "logs", "service.log")).Contains("icacls"), string.Join(", ", Service.Astray(r)));
        Directory.Delete(P(r, "in")); Directory.Delete(P(r, "real", "fine"));
        if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            Check("        and rights that could not be set are not taken for set", !Service.Lock(r) && Text(P(r, "logs", "service.log")).Contains("/setowner") && !Text(P(r, "logs", "service.log")).Contains(": done"), Text(P(r, "logs", "service.log")).Trim());
        var unfit = new[] { "--config x.json", "--port 1 --vision-exe=C:\\x.exe", "--port 1\r\n--config x", "\"--vision-exe\" x", "--vis\"ion-exe\" x", "--ENGINE-BIN x", "--port 1\t--config" }; var fit = new[] { "", "--port 11434 --vision dynamic", "--alias my--config", "--alias x --configure" };
        Check("options that name a program are seen, however they are written", unfit.All(u => Service.Unfit(u) != null) && fit.All(u => Service.Unfit(u) == null), string.Join(" | ", unfit.Where(u => Service.Unfit(u) == null).Concat(fit.Where(u => Service.Unfit(u) != null))));

        // The service under Program Files has settings of its own, and the tray has to ask to change them.
        File.WriteAllText(P(data, "settings.json"), "{\"model\":{\"repo\":\"own/repo\",\"file\":\"pack.basalt\",\"folder\":" + System.Text.Json.JsonSerializer.Serialize(outside) + "},\"network\":{\"share\":true},\"servers\":{\"list\":[{\"name\":\"other\",\"address\":\"http://10.0.0.9:1\",\"key\":\"far-key\"}]}}");
        File.WriteAllText(P(data, "basalt-args.txt"), "--port 18771\r\n"); File.WriteAllText(P(data, "api-key.txt"), "here-key"); s = new Settings(data); var far = new Fake(r); var apart = new Server(r, s, far);
        string first4 = apart.Give(); var kept4 = Settings.Peek(r);
        Check("the service gets the model, the options and the key, and nothing else of the tray's", first4 == null && far.taken == 1 && kept4.Models == outside && kept4.ModelFile == "pack.basalt" && kept4.ModelRepo == "own/repo" && kept4.Share && Text(P(r, "basalt-args.txt")).Trim() == "--port 18771" && Text(P(r, "api-key.txt")).Trim() == "here-key" && !Text(P(r, "settings.json")).Contains("10.0.0.9"), Text(P(r, "settings.json")));
        s.Theme = "light"; s.Save(); Check("        a change that is not its business: Windows is not asked again", apart.Give() == null && far.taken == 1, far.taken);
        apart.SaveArgs("--port 18772"); far.allow = false; string no4 = apart.Give();
        Check("        a no to Windows: said so, and it keeps what it had", no4 != null && no4.StartsWith("The service still has its old settings") && Text(P(r, "basalt-args.txt")).Trim() == "--port 18771", no4);
        far.allow = true; Check("        a yes: it has the new ones", apart.Give() == null && Text(P(r, "basalt-args.txt")).Trim() == "--port 18772", Text(P(r, "basalt-args.txt")));
        s.Share = false; s.Save(); Check("        sharing turned off: its key goes too", apart.Give() == null && !File.Exists(P(r, "api-key.txt")) && !Settings.Peek(r).Share, "");
        int before4 = far.taken; apart.SaveArgs("--port 18772 --vision-exe C:\\x.exe"); no4 = apart.Give();
        Check("        an option that names a program: no4 before Windows is asked", no4 != null && no4.Contains("--vision-exe") && far.taken == before4, no4);
        Check("        logs: the service's beside the program, the tray's own in the user's folder", apart.LogFile == P(r, "logs", "basalt.log") && apart.OverlayLog == P(data, "logs", "overlay.log"), apart.LogFile);
        Directory.Delete(P(outside, "to-pf")); Place.Programs = programs; Place.Mine = home;

        // ---- the job that ends Basalt with the tray ----
        int loose; IntPtr job3 = Native.KillOnCloseJob(new IntPtr(0x7ffffff0), out loose); Native.CloseHandle(job3);
        Check("a process that cannot be put into the job is told, with Windows' error", loose == 6, loose);
        using (var p3 = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false }))
        {
            job3 = Native.KillOnCloseJob(p3.Handle, out loose); bool alive = !p3.HasExited; Native.CloseHandle(job3);
            bool ended = p3.WaitForExit(5000); if (!ended) p3.Kill();
            Check("        and one that can ends when the job is closed", loose == 0 && alive && ended, loose);
        }

        // ---- the tray's side of it, with a stand-in for the service ----
        r = Root("v2"); s = new Settings(r); var fake = new Fake(r); var sv2 = new Server(r, s, fake); sv2.SaveArgs("--port 18777"); var gone = new List<string>(); sv2.Exited += l => gone.Add(l);
        Check("installed as a service: said so, not running yet", sv2.AsService && !sv2.Running, "");
        Check("        start: Basalt has to be installed first, and the service is not asked", sv2.Start() == "Basalt is not installed." && fake.starts == 0, fake.starts);
        Directory.CreateDirectory(P(r, "current", "bin")); File.Copy(P(Environment.GetEnvironmentVariable("BASALT_TEST_FILES"), "basalt.exe"), P(r, "current", "bin", "basalt.exe"));
        Check("        and the model has to be there", sv2.Start().StartsWith("The model ") && fake.starts == 0, "");
        Directory.CreateDirectory(P(r, "models")); File.WriteAllText(P(r, "models", s.ModelFile), "x");
        fake.problem = "The Basalt service did not start. (stand-in)";
        Check("        a service that does not start: its reason is passed on", sv2.Start() == fake.problem && fake.starts == 1 && !sv2.Running, "");
        fake.problem = null; string started = sv2.Start();
        Check("        start goes to the service, and no process of the tray's own is made", started == null && fake.starts == 2 && sv2.Running && System.Diagnostics.Process.GetProcessesByName("basalt").All(p => { try { return !p.MainModule.FileName.StartsWith(r); } catch { return true; } }), started);
        sv2.Watch(); sv2.Leave(); sv2.Refresh();
        Check("        the tray exits: the service goes on", sv2.Running && fake.stops == 0, fake.stops);
        fake.state = 1; sv2.Refresh(); sv2.Watch(); sv2.Refresh(); sv2.Watch();
        Check("        the service goes away by itself: said once, with Basalt's last line", gone.Count == 1 && gone[0] == "last words" && !sv2.Running, string.Join("|", gone));
        fake.state = 4; sv2.Refresh(); sv2.Watch();
        Check("        Windows starts it again: seen as running", sv2.Running && gone.Count == 1, "");
        sv2.Stop(); sv2.Watch();
        Check("        stop goes to the service, and is not taken for a crash", fake.stops == 1 && !sv2.Running && gone.Count == 1, fake.stops + " " + gone.Count);
        fake.here = false; sv2.Refresh();
        Check("the service removed: not a service any more, nothing running", !sv2.AsService && !sv2.Running, "");
        string own = sv2.Start(); System.Threading.Thread.Sleep(800); bool ran = sv2.Running; int asked = fake.starts;
        sv2.Watch(); sv2.Leave(); System.Threading.Thread.Sleep(300);
        Check("        start then makes the tray's own server, which ends with the tray", own == null && ran && asked == 2 && !sv2.Running && Text(P(r, "logs", "basalt.log")).Contains("stand-in started"), own + " " + ran + " | " + Text(P(r, "logs", "basalt.log")).Trim());
        Console.WriteLine(bad + " failed"); return bad;
    }
}
class Fake : Service
{
    public bool here = true; public int state = 1, starts, stops, taken; public bool allow = true; public string problem; readonly string at;
    public Fake(string root) : base(root) { at = root; }
    public override bool Take(string from) { taken++; return allow && Settle(from, at); }
    public override bool Here { get { return here; } }
    protected override int State { get { return here ? state : 0; } }
    protected override int Code { get { return 1067; } }       // it ended by itself. Not asked of Windows: this PC may have the real service
    public override string Start() { starts++; if (problem == null) state = 4; return problem; }
    public override void Stop() { stops++; state = 1; }
    public override string LastLine { get { return "last words"; } }
}
