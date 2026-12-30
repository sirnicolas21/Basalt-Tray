using System; using System.Collections; using System.Collections.Generic; using System.ComponentModel; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Net.Http; using System.Reflection; using System.Threading.Tasks; using System.Windows.Forms; using System.Windows.Threading;
using Button = System.Windows.Controls.Button; using TextBlock = System.Windows.Controls.TextBlock; using TextBox = System.Windows.Controls.TextBox;
// Following Basalt on another PC, and the servers window. test.exe <prepared folder> <language> <theme> [scan]
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static int bad, faults;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen + "]")); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } }
    static bool Until(int ms, Func<bool> done) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); if (done()) return true; System.Threading.Thread.Sleep(15); } return done(); }
    static readonly HttpClient http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
    static string Web(string url) { return Task.Run(() => http.GetStringAsync(url)).Result; }
    static void Set(int port, string q) { Web("http://127.0.0.1:" + port + "/set?" + q); }
    static Dictionary<string, object> Seen(int port) { return Json.Object(Web("http://127.0.0.1:" + port + "/seen")); }
    const int A = 18801, B = 18802, Other = 18803, Dead = 18809;
    static string At(int port) { return "http://127.0.0.1:" + port; }
    static string pics;
    static Action<ServerDialog> fill;
    static void Shot(Overlay o, string name) { using (Bitmap b = Wpf.Picture(o)) b.Save(pics + name + ".png", ImageFormat.Png); }
    static void Shot(Ui.Pane w, string name) { Wpf.Save(w, pics + name + ".png"); }

    [STAThread] static int Main(string[] a)
    {
        string folder = a[0].TrimEnd('\\') + "\\", lang = a[1], theme = a[2]; pics = folder + "pics\\"; Directory.CreateDirectory(pics);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        // An error that leaves a callback on the tray's thread would show Windows Forms' own window, with Quit on it.
        Application.ThreadException += (s, e) => { faults++; Console.WriteLine("note  on the tray's thread: " + e.Exception.GetType().Name + ": " + e.Exception.Message + " in " + e.Exception.TargetSite); };
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(1100000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        foreach (int p in new[] { A, B }) Set(p, "loaded=0&loading=0&percent=-1&paused=0&running=0&starting=0&busy503=0&hostdeny=0&slow=0&hostile=0&nomap=0&plain200=0&redirect=0&big=0&holdgpu=0&nofigs=0");

        // ---- addresses ----
        var forms = new Dictionary<string, string> { { "192.168.1.20", "http://192.168.1.20:11434" }, { " pc-name:8080 ", "http://pc-name:8080" }, { "http://PC-Name/", "http://pc-name:11434" },
            { "https://basalt.example.com", "https://basalt.example.com:443" }, { "https://h:8443", "https://h:8443" }, { "[::1]:9000", "http://[::1]:9000" }, { "http://10.0.0.5:11434", "http://10.0.0.5:11434" } };
        var wrongForms = forms.Where(f => Settings.Address(f.Key) != f.Value).Select(f => f.Key + " -> " + Settings.Address(f.Key)).ToList();
        Check("addresses as people type them are kept in one form, with 11434 when no port is given", wrongForms.Count == 0, string.Join(" | ", wrongForms));
        var refused = new[] { "", "   ", "a b", "http://user:pw@host", "host/path", "host?x=1", "host#x", "ftp://host", "http://", "host:99999", "\"host\"" }.Where(t => Settings.Address(t) != null).ToList();
        Check("what cannot be an address is refused: a path, a name with a password, a query, another scheme", refused.Count == 0, string.Join(" | ", refused.Select(r => r + " -> " + Settings.Address(r))));

        var odd = new[] { "host:8080/.", "\uff11\uff19\uff12.168.1.1", "pc\u200bname", "a\u202e.b", new string('a', 190) + ".example", "h\\x" }.Where(t => Settings.Address(t) != null).ToList();
        Check("an address that would not read back as itself is refused: a dot as a path, digits and marks that only look plain, a name too long to keep", odd.Count == 0, string.Join(" | ", odd.Select(r => r.Length + " chars -> " + Settings.Address(r))));
        Check("        and every address that is taken reads back as itself", forms.Values.All(v => Settings.Address(v) == v));

        // ---- what may answer at an address ----
        Func<string, Server.Look> ask = q => { Set(A, q); return Server.Ask(At(A)); };
        Server.Look l1 = ask("starting=1"), l2 = ask("starting=0&busy503=1&loading=1&percent=30"), l3 = ask("busy503=0&loading=0&percent=-1&hostdeny=1"), l4 = ask("hostdeny=0&plain200=1"), l5 = ask("plain200=0&redirect=" + Other);
        int pointedTo = Convert.ToInt32(Seen(Other)["requests"]);
        Server.Look l6 = ask("redirect=0&big=1"), l7 = ask("big=0"), l8 = Server.Ask(At(Dead)), l9 = Server.Ask(At(Other));
        Check("asked how it is, a Basalt that still starts says so (503), and is no stranger", l1.Starting && l1.Health == null && l1.Why == Lang.T("Starting"), l1.Why);
        Check("        one that answers 503 while its model loads is taken as it is", l2.Health != null && Json.Percent(l2.Health) == 30, l2.Why);
        Check("        one that turns the address away is told apart, with its own words for it (403)", l3.Refused && l3.Said != null && l3.Said.Contains("not allowed") && l3.Why == Lang.T("It refuses this address"), l3.Why + " | " + l3.Said);
        Check("        an answer without Basalt's marks, one that points elsewhere, one that is far too long, and another program: no Basalt",
            new[] { l4, l5, l6, l9 }.All(l => l.Health == null && !l.Silent && !l.Starting && !l.Refused && l.Why == Lang.T("Not a Basalt server")), string.Join(" | ", new[] { l4, l5, l6, l9 }.Select(l => l.Why)));
        Check("        the address that an answer points to is not asked", pointedTo == 0, pointedTo);
        Check("        nothing there is No answer, and a plain Basalt answers with the time it took", l8.Silent && l8.Why == Lang.T("No answer") && l7.Health != null && l7.Ms >= 0 && l7.Why == null, l8.Why + " | " + l7.Ms);
        Check("        none of them was sent a key", Convert.ToInt32(Seen(A)["auth_headers"]) == 0 && Convert.ToInt32(Seen(Other)["auth_headers"]) == 0);
        var many = Figure.Parse(string.Join("\n", Enumerable.Range(0, 9000).Select(i => "basalt_x" + i + " 1")));
        var few = Figure.Parse("basalt_a 1e30\nbasalt_b nan\nbasalt_c -1e12\nbasalt_d inf\n");
        Check("figures: thousands of names are not all kept, and a value that is no figure is left out", many.Count == 2000 && few.Count == 1 && few.ContainsKey("basalt_c"), many.Count + ", " + string.Join(",", few.Keys));
        string cellsOf = string.Join(",", Enumerable.Repeat("\"x\"", 576)), nums = string.Join(",", Enumerable.Repeat("1", 5000));
        var oddMap = ExpertMap.Read("{\"experts_map\": {\"kind\": \"experts\", \"tier\": [" + cellsOf + "], \"routed\": [" + cellsOf + "], \"recent\": [" + cellsOf + "]}, \"requests\": [{\"hit_rate\": \"high\"}], \"best\": {\"decode\": {\"tok_s\": [1]}}}");
        var hugeMap = ExpertMap.Read("{\"experts_map\": {\"kind\": \"experts\", \"tier\": [" + nums + "], \"routed\": [" + nums + "], \"recent\": [" + nums + "]}}");
        Check("a map with words where numbers belong is a map of zeros and no error, and one with thousands of cells is none", oddMap != null && oddMap.Rate.All(v => v == 0) && oddMap.Tier.All(v => v == 0) && oddMap.Best == 0 && hugeMap == null);
        Func<string, int> pc = j => Json.Percent(Json.Object(j));
        Check("a percent that is no number is none, and one beyond 100 is 100", pc("{\"percent\": \"40%\"}") == -1 && pc("{\"percent\": [1]}") == -1 && pc("{\"percent\": null}") == -1 && pc("{}") == -1 && pc("{\"percent\": 1e99}") == 100 && pc("{\"percent\": -3}") == 0 && pc("{\"percent\": 55.4}") == 55);
        var numbers = ((Task<Dictionary<string, string>>)typeof(Discover).GetMethod("Numbers", F).Invoke(null, new object[] { new[] { "http://localhost:18801", "http://10.1.2.3:11434", "https://localhost:443" } })).Result;
        Check("a server that the list has by name is known under its number too", numbers.Count == 1 && numbers.ContainsKey(At(A)) && numbers[At(A)] == "http://localhost:18801", string.Join(",", numbers.Keys));
        Check("this PC is known by its names and numbers", Discover.Own("localhost") && Discover.Own("127.0.0.1") && Discover.Own("[::1]") && Discover.Own(Environment.MachineName.ToLower()) && !Discover.Own("192.0.2.7") && !Discover.Own("example.com")
            && Discover.Own(Environment.MachineName.ToLower() + ".local") && Discover.Own(Environment.MachineName + ".lan") && !Discover.Own("x" + Environment.MachineName) && !Discover.Own(Environment.MachineName + "x.local"));

        string odder = "\u03ba\u03bb\u03b5\u03b9\u03b4\u03af-\u00f1-key", through = null, why8 = null; int turned = 0;
        Set(B, "rekey=" + Uri.EscapeDataString(odder));
        try { through = Server.Send(At(B), odder, "GET", "/metrics?format=prometheus", null); } catch (Exception e) { why8 = e.GetType().Name + ": " + e.Message; }
        try { Server.Send(At(B), odder.Insert(3, "\u200b"), "GET", "/metrics?format=prometheus", null); } catch (HttpRequestException e) { turned = e.StatusCode == null ? -1 : (int)e.StatusCode; }
        Set(B, "rekey=key-for-b");
        Set(B, "nofigs=1"); var lostOne = Probe.Ask(At(B), "key-for-b", true, false); Set(B, "nofigs=0");
        var gotOne = Probe.Ask(At(B), "key-for-b", true, false); var unasked = Probe.Ask(At(B), "key-for-b", false, false); var wrongOne = Probe.Ask(At(B), "wrong", true, false);
        Check("a look says whether the figures were asked for, and whether they then did not come for another reason than the key",
            lostOne.Asked && lostOne.Lost && lostOne.Figures == null && gotOne.Asked && !gotOne.Lost && gotOne.Figures != null && !unasked.Asked && !unasked.Lost && wrongOne.Asked && !wrongOne.Lost && wrongOne.BadKey,
            lostOne.Asked + " " + lostOne.Lost + " | " + gotOne.Asked + " " + gotOne.Lost + " | " + unasked.Asked + " | " + wrongOne.Lost + " " + wrongOne.BadKey);
        Check("a key with letters outside ASCII is sent the way Basalt reads it, and a wrong one of that kind is turned away as wrong", through != null && through.Contains("basalt_") && turned == 401, why8 + " | " + turned);

        // ---- the list in settings.json ----
        var s0 = new Settings(folder); s0.UpdateOnStart = false; s0.Language = lang; s0.Theme = theme; s0.Show = true; s0.Place = 7; s0.TwoLines = true;
        s0.Monitor = Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).First().DeviceName;
        var ra = new Settings.Remote("Workshop PC", At(A), "key-for-a");
        s0.Servers = new List<Settings.Remote> { ra, new Settings.Remote("Den", At(B), "nope"), new Settings.Remote("NAS box", At(Other), "secret-key-for-nobody"), new Settings.Remote("Laptop", At(Dead), "") };
        s0.Following = At(A); s0.Save();
        string file = File.ReadAllText(folder + "settings.json");
        Check("the keys are not in settings.json as they were typed", !file.Contains("key-for-a") && !file.Contains("secret-key-for-nobody") && !file.Contains("nope") && file.Contains("Workshop PC"));
        var s1 = new Settings(folder);
        Check("read again, the servers and their keys are back, and the one that is followed", s1.Servers.Count == 4 && s1.Servers[0].Key == "key-for-a" && s1.Servers[2].Key == "secret-key-for-nobody" && s1.Servers[3].Key == "" && s1.Active != null && s1.Active.Name == "Workshop PC", s1.Servers.Count);
        Directory.CreateDirectory(folder + "x");
        string typedFile = "{\"servers\": {\"use\": \"http://9.9.9.9:1\", \"list\": [{\"name\": \"One\", \"address\": \"pc1\", \"key\": \"typed-by-hand\"}, {\"name\": \"Twice\", \"address\": \"http://pc1:11434\"}, {\"address\": \"bad address\"}, 5, {\"name\": \"\", \"address\": \"pc2:1\"}]}}";
        File.WriteAllText(folder + "x\\settings.json", typedFile);
        var sx = Settings.Peek(folder + "x");
        Check("another folder's settings: a server named twice counts once, a bad entry is left out, an unknown one is not followed, and the file is left as it is",
            sx.Servers.Count == 2 && sx.Servers[0].Key == "typed-by-hand" && sx.Servers[0].Name == "One" && sx.Servers[1].Name == "pc2" && sx.Following == "" && sx.Active == null && !sx.Broken && sx.Stray == "http://9.9.9.9:1"
            && File.ReadAllText(folder + "x\\settings.json") == typedFile, sx.Servers.Count + " " + sx.Following + " " + sx.Stray);
        Directory.CreateDirectory(folder + "y");
        string foreign = Settings.Sealed + new string('A', 64);
        File.WriteAllText(folder + "y\\settings.json", "{\"servers\": {\"use\": \"pc9\", \"list\": [{\"name\": \"Mine\", \"address\": \"pc1\", \"key\": \"typed-by-hand\"}, {\"name\": \"Theirs\", \"address\": \"pc2\", \"key\": \"" + foreign + "\"}]}}");
        var sy = new Settings(folder + "y"); string fy = File.ReadAllText(folder + "y\\settings.json");
        Check("a key typed into this folder's settings.json is taken, and kept hidden from then on", sy.Servers.Count == 2 && sy.Servers[0].Key == "typed-by-hand" && !fy.Contains("typed-by-hand") && fy.Contains("\"Mine\""), fy.Length);
        sy.Opacity = 50; sy.Save(); fy = File.ReadAllText(folder + "y\\settings.json");
        Check("a key that only another Windows account can read is empty here, and stays in the file through a save", sy.Servers[1].Key == "" && sy.Servers[1].Kept == foreign && fy.Contains(foreign) && new Settings(folder + "y").Servers[0].Key == "typed-by-hand");
        Check("a server to follow that the list does not have is told apart from none", sy.Stray == "pc9" && sy.Following == "");
        string typedOdd = null, threwOdd = null, typedOwn = "x";
        { var oddOne = new ServerDialog(sy, null, "", "", "http://127.0.0.1:70000"); Get<TextBox>(oddOne, "address").Text = "192.168.77.7"; try { typedOdd = (string)Call(oddOne, "Typed"); } catch (Exception e) { threwOdd = (e.InnerException ?? e).GetType().Name; } oddOne.Close(); }
        { var mine = new ServerDialog(sy, null, "", "", "http://127.0.0.1:18791"); Get<TextBox>(mine, "address").Text = Environment.MachineName.ToLower() + ".local:18791"; typedOwn = (string)Call(mine, "Typed"); mine.Close(); }
        Check("the dialog: a port of this PC's own Basalt that is no port does not keep a server from being added, and this PC under a longer name is not added", typedOdd == "http://192.168.77.7:11434" && typedOwn == null, threwOdd + " | " + typedOwn);
        Directory.CreateDirectory(folder + "w"); string fw = folder + "w\\settings.json";
        File.WriteAllText(fw, "{\"servers\": {\"list\": [{\"name\": \"Mine\", \"address\": \"pc1\", \"key\": \"typed-by-hand\"}]}}");
        File.SetAttributes(fw, FileAttributes.ReadOnly);
        var sw = new Settings(folder + "w"); var warned = new List<string>(); sw.Warn = t => warned.Add(t);
        bool news = sw.Reload(); int said1 = warned.Count; sw.Reload(); sw.Reload(); int said2 = warned.Count; bool still = File.ReadAllText(fw).Contains("typed-by-hand");
        File.SetAttributes(fw, FileAttributes.Normal); sw.Reload(); string later = File.ReadAllText(fw);
        Check("a typed key in a file that cannot be written is taken, that is said once, and the key is put away as soon as the file can be written",
            sw.Servers.Count == 1 && sw.Servers[0].Key == "typed-by-hand" && !news && said1 == 1 && said2 == 1 && still && !later.Contains("typed-by-hand") && later.Contains("\"Mine\"")
            && new Settings(folder + "w").Servers[0].Key == "typed-by-hand", said1 + " " + said2 + " " + still + " | " + string.Join(" / ", warned));
        var sz = Settings.Peek(folder + "nowhere"); sz.CopyLook(sy);
        Check("the look of another folder brings its servers along where there are none yet", sz.Servers.Count == 2 && sz.Servers[0].Key == "typed-by-hand" && sz.Following == "");
        Directory.CreateDirectory(folder + "z"); File.WriteAllText(folder + "z\\settings.json", "{\"language\": \"\\ud83d\"}");
        bool threw = false; Settings half = null; try { half = Settings.Peek(folder + "z"); } catch (Exception) { threw = true; }
        Check("half of a character in settings.json is a mistake in the file, and no error of the program", !threw && half != null && half.Broken);

        // ---- the tray follows another PC's Basalt ----
        var asked = new List<string>(); Func<string, bool> decide = t => true;
        var answers = new Timer { Interval = 150 }; answers.Tick += (s, e) => Answer.Questions(t => decide(t), (t, y) => asked.Add((y ? "yes: " : "no: ") + t)); 
        answers.Tick += (s, e) => { if (fill == null) return; ServerDialog sd = System.Windows.Application.Current.Windows.OfType<ServerDialog>().FirstOrDefault(x => x.IsVisible); if (sd == null) return; Action<ServerDialog> f = fill; fill = null; f(sd); };
        var tray = new Tray(folder); answers.Start();
        var status = Get<Ui.Entry>(tray, "status"); var icon = Get<NotifyIcon>(tray, "icon"); var server = Get<Server>(tray, "server"); var overlay = Get<Overlay>(tray, "overlay"); var settings = Get<Settings>(tray, "settings");
        Func<Process> own = () => Get<Process>(server, "process");
        Func<object> stats = () => overlay.GetType().GetField("stats", F).GetValue(overlay);
        var omap = Get<Ui.MapView>(overlay, "map").Map;
        bool ok = Until(6000, () => status.Text == Lang.T("Ready, GPU free") && stats() != null);
        Check("started while another PC is followed: its state shows, under its name, with its figures on the overlay, and no Basalt is started here",
            ok && icon.Text.StartsWith("Workshop PC: ") && !server.Running && own() == null && server.Remote && server.Answers(server.Far), status.Text + " | " + icon.Text + " | figures " + (stats() != null));
        Shot(overlay, "overlay-remote-idle");
        Set(A, "loading=1&percent=40");
        ok = Until(6000, () => status.Text == Lang.T("Loading model {0}%", 40) && omap.Loading);
        Check("it loads its model: the percent shows here and the overlay's comb fills", ok, status.Text + ", comb " + omap.Loading);
        Set(A, "loading=0&percent=-1&loaded=1&running=1");
        ok = Until(8000, () => status.Text == Lang.T("Ready, model on GPU") && omap.HasData && !omap.Loading);
        Check("its model is loaded and it answers a request: the overlay has its expert map", ok, status.Text + ", map " + omap.HasData); Pump(1500); Shot(overlay, "overlay-remote-busy");

        var menu = Get<Ui.TrayMenu>(tray, "menu"); menu.Fill();
        Func<string, bool> there = n => Get<Ui.Entry>(tray, n).Shown;
        Check("the menu leaves out what is only about this PC's own Basalt, and keeps the rest",
            !there("startStop") && !there("restart") && !there("log") && !there("asService") && !there("autoupdate") && !there("rollback") && there("copyKey") && there("farItem") && there("open") && there("pause") && there("manage")
            && Get<Ui.Entry>(tray, "version").Text == Lang.T("Basalt on {0}", "Workshop PC") && Get<Ui.Entry>(tray, "open").Enabled, Get<Ui.Entry>(tray, "version").Text);
        Call(tray, "TogglePause");
        ok = Until(7000, () => status.Text == Lang.T("Paused, GPU free"));
        var posts = (List<object>)Seen(A)["posts"];
        Check("Pause in the menu pauses the other PC's Basalt, with its key", ok && posts.Contains("/pause"), status.Text + " | " + string.Join(",", posts));
        Call(tray, "TogglePause"); ok = Until(7000, () => status.Text == Lang.T("Ready, GPU free"));
        Check("        and resumes it", ok && ((List<object>)Seen(A)["posts"]).Contains("/wake"), status.Text);
        typeof(Tray).GetField("forgetPause", F).SetValue(tray, 8000);      // the tray looks every 3 s, and two looks apart is not away
        Set(A, "loaded=1&holdgpu=1"); Until(7000, () => status.Text == Lang.T("Ready, model on GPU"));
        Call(tray, "TogglePause"); ok = Until(7000, () => status.Text == Lang.T("Pausing, finishing a request"));
        Func<int> pauses = () => ((List<object>)Seen(A)["posts"]).Count(p => (string)p == "/pause");
        int p0 = pauses(); Pump(4500); int p1 = pauses();
        Set(A, "hostdeny=1"); bool away = Until(9000, () => status.Text == Lang.T("It refuses this address")); Pump(10000);
        int p2 = pauses(); Set(A, "hostdeny=0"); bool again = Until(9000, () => status.Text == Lang.T("Paused, model on GPU")); Pump(4500); int p3 = pauses();
        Check("a pause asked for here is asked again while a request there holds the GPU, and is that PC's own matter once it was out of reach for long",
            ok && p1 > p0 && away && again && p3 == p2, p0 + " " + p1 + " " + p2 + " " + p3 + " | " + status.Text);
        typeof(Tray).GetField("forgetPause", F).SetValue(tray, 120000);
        Set(A, "holdgpu=0&paused=0&loaded=0"); Until(7000, () => status.Text == Lang.T("Ready, GPU free"));
        Set(A, "loaded=1&running=1");
        Check("the key is not sent with the question that only asks who is there", Convert.ToInt32(Seen(A)["health_with_key"]) == 0 && Convert.ToInt32(Seen(A)["health"]) > 3, Seen(A)["health"]);

        Until(7000, () => status.Text == Lang.T("Ready, model on GPU"));
        Set(A, "starting=1"); ok = Until(9000, () => status.Text == Lang.T("Starting"));
        Check("the one that is followed restarts: Starting, and it is asked for no figures meanwhile", ok && !server.Answers(server.Far), status.Text);
        Set(A, "starting=0&busy503=1&loading=1&percent=30&loaded=0"); ok = Until(9000, () => status.Text == Lang.T("Loading model {0}%", 30));
        Check("        it answers 503 while its model loads: the percent shows all the same", ok, status.Text);
        Set(A, "busy503=0&loading=0&percent=-1&loaded=1&hostdeny=1"); ok = Until(9000, () => status.Text == Lang.T("It refuses this address"));
        Check("        it turns the address away: the tray says so", ok, status.Text);
        Set(A, "hostdeny=0"); Until(9000, () => status.Text == Lang.T("Ready, model on GPU"));
        var texts = new List<string>(); var watch = new Timer { Interval = 100 }; watch.Tick += (s, e) => { if (texts.Count == 0 || texts[texts.Count - 1] != status.Text) texts.Add(status.Text); }; watch.Start();
        Set(A, "slow=1"); Pump(11000);
        Check("one answer that comes too late changes nothing", !texts.Contains(Lang.T("No answer")) && status.Text == Lang.T("Ready, model on GPU") && server.Answers(server.Far), string.Join(" > ", texts));
        texts.Clear(); Set(A, "slow=5"); ok = Until(20000, () => status.Text == Lang.T("No answer"));
        Check("        two in a row are No answer", ok && !server.Answers(server.Far), string.Join(" > ", texts));
        Set(A, "slow=0"); ok = Until(15000, () => status.Text == Lang.T("Ready, model on GPU")); watch.Stop();
        Check("        and it is followed again when it answers", ok, status.Text);
        Set(A, "hostile=1&loading=1&loaded=0"); Pump(7000);
        Check("a percent in words and a model name of 40,000 characters: the tray shows what it can, and nothing ends", faults == 0 && status.Text == Lang.T("Loading model"), status.Text + ", errors " + faults);
        Set(A, "loading=0&loaded=1&running=1"); Pump(6000);
        Check("        a speed far below zero, a temperature far above any, a map of words: the same", faults == 0 && status.Text == Lang.T("Ready, model on GPU"), status.Text + ", errors " + faults);
        var shown = stats() as Dictionary<string, double>;
        Check("        what is no figure is left out, and the bar shows the rest", shown != null && shown.ContainsKey("basalt_requests_running") && !shown.ContainsKey("basalt_decode_tokens_per_second")
            && !shown.ContainsKey("basalt_gpu_temperature_celsius") && !shown.ContainsKey("basalt_gpu_memory_used_bytes") && !shown.ContainsKey("basalt_kv_cache_used_tokens") && !shown.ContainsKey("basalt_request_slots")
            && overlay.Jobs == Lang.T("Requests") + ": 1" && overlay.Heat == "" && overlay.Work == "" && overlay.Card == "" && overlay.Memory == "" && overlay.Context == "",
            shown == null ? "none" : string.Join(",", shown.Keys) + " | " + overlay.Jobs);
        Shot(overlay, "overlay-hostile"); Set(A, "hostile=0"); Pump(2500);
        int soFar = Convert.ToInt32(Seen(B)["requests"]);
        bool lone = false; try { server.Request(settings.Servers[1], "GET", "/metrics", null); } catch (HttpRequestException e) { lone = e.StatusCode == null; }
        Check("a request for a server that is not the one followed is not sent at all", lone && Convert.ToInt32(Seen(B)["requests"]) == soFar, soFar + " before, " + Seen(B)["requests"] + " after");

        Settings.Remote rb = settings.Servers[1], ro = settings.Servers[2], rd = settings.Servers[3];
        string said = (string)Call(tray, "Follow", rb);
        ok = Until(7000, () => status.Text == Lang.T("The API key is not accepted"));
        Pump(2500);
        Check("another one, with a wrong key: it says so, and the overlay drops the last one's figures and asks for none", ok && said == Lang.T("The tray follows Basalt on {0} now.", "Den") && icon.Text.StartsWith("Den: ") && stats() == null && !server.Answers(server.Far) && !omap.HasData && settings.Following == At(B), status.Text + " | " + said);
        int before = Convert.ToInt32(Seen(B)["refused"]); Pump(4500); int after = Convert.ToInt32(Seen(B)["refused"]);
        Check("        the refused key is tried again only by the tray's own look, not by the overlay every second", after - before <= 2, before + " -> " + after);
        Call(tray, "Follow", ro);
        ok = Until(7000, () => status.Text == Lang.T("Not a Basalt server")); Pump(3000);
        Check("a server that is not Basalt: it says so, and that server is never sent the key", ok && Convert.ToInt32(Seen(Other)["auth_headers"]) == 0, status.Text + ", requests with a key: " + Seen(Other)["auth_headers"]);
        Call(tray, "Follow", rd);
        ok = Until(12000, () => status.Text == Lang.T("No answer"));
        Check("a PC that is off: No answer", ok && icon.Text.StartsWith("Laptop: "), status.Text);

        said = (string)Call(tray, "Follow", new object[] { null });
        ok = Until(9000, () => server.Running && own() != null && status.Text != Lang.T("Starting") && status.Text != Lang.T("Stopped"));
        Process local = own(); int localId = local == null ? 0 : local.Id;
        Check("back to this PC: its own Basalt is started and followed", ok && !server.Remote && settings.Following == "" && icon.Text.StartsWith("Basalt: ") && said == Lang.T("The tray follows Basalt on this PC now."), status.Text + " | " + icon.Text);
        menu.Fill();
        Check("        and the menu has everything again", there("startStop") && there("restart") && there("log") && there("asService"));

        decide = t => false; asked.Clear();
        said = (string)Call(tray, "Follow", ra); Pump(800);
        Check("following another PC while Basalt runs here asks first, and No changes nothing", said == null && asked.Count == 1 && asked[0].StartsWith("no: ") && asked[0].Contains("Workshop PC") && server.Running && !server.Remote && settings.Following == "", string.Join(" | ", asked));
        decide = t => true; asked.Clear();
        said = (string)Call(tray, "Follow", ra);
        ok = Until(8000, () => status.Text == Lang.T("Ready, model on GPU"));
        bool gone = false; try { gone = Process.GetProcessById(localId).HasExited; } catch (ArgumentException) { gone = true; }
        Check("        Yes stops this PC's Basalt and follows the other", ok && said != null && own() == null && !server.Running && gone && server.Remote, status.Text + ", local gone " + gone);

        // The settings file is edited by hand.
        var hand = new Settings(folder); hand.Following = ""; hand.Save();
        ok = Until(12000, () => !server.Remote && server.Running);
        Check("settings.json edited to follow this PC: the tray turns to it by itself", ok, "remote " + server.Remote + ", running " + server.Running);
        hand = new Settings(folder); hand.Following = At(A); hand.Save();
        ok = Until(12000, () => server.Remote && !server.Running && status.Text == Lang.T("Ready, model on GPU"));
        Check("        and edited back: it follows the other PC again and stops its own", ok, status.Text);

        string modelWas = settings.ModelFile;
        said = (string)Call(tray, "Use", settings.ModelRepo, "Other-Model.basalt", null); Pump(400);
        Check("another model is chosen while another PC is followed: it is saved for this PC's own Basalt, and none is started for it",
            said == Lang.T("Basalt on this PC uses {0} when it starts the next time.", "Other-Model.basalt") && settings.ModelFile == "Other-Model.basalt" && !server.Running && server.Remote, said);
        Call(tray, "Use", settings.ModelRepo, modelWas, null); Pump(300);
        // A job runs here, and the tray is turned back to this PC meanwhile.
        Call(tray, "Work", "Testing", (Func<Job, Outcome>)(j => { System.Threading.Thread.Sleep(2500); return new Outcome(); }), false); Pump(300);
        Call(tray, "Follow", new object[] { null }); Pump(600);
        Check("turned back to this PC while a job runs here: its Basalt is not started under the job", !server.Remote && !server.Running && Get<bool>(tray, "busy"), status.Text);
        ok = Until(12000, () => server.Running && own() != null && status.Text != Lang.T("Starting") && status.Text != Lang.T("Stopped"));
        Check("        and is started when the job is done", ok && !Get<bool>(tray, "busy"), status.Text);
        decide = t => true; Call(tray, "Follow", settings.Servers[0]); ok = Until(9000, () => status.Text == Lang.T("Ready, model on GPU") && !server.Running);
        Check("        then the other PC is followed again", ok, status.Text);

        // ---- the servers window ----
        Call(tray, "ShowServers", 0); var w = Get<ServersWindow>(tray, "others"); var cards = Get<System.Collections.ObjectModel.ObservableCollection<ServerCard>>(w, "cards");
        Func<int, string> state = i => cards[i].State; var view = Get<Ui.MapView>(w, "map"); var frames = Get<DispatcherTimer>(view, "frames"); Button cb = Get<Button>(w, "close");
        Func<System.Windows.Window, float> sized = x => Native.Scale(Wpf.Bounds((Ui.Pane)x));
        Check("each card says where it is, and that it is asked, from the first moment", cards.Count == 5 && cards.All(c => !string.IsNullOrEmpty(c.State) && !string.IsNullOrEmpty(c.Where)), string.Join(" | ", cards.Select(c => c.Where + " = " + c.State)));
        ok = Until(9000, () => cards.Count == 5 && state(1) == Lang.T("Generating") && state(2) == Lang.T("The API key is not accepted") && state(3) == Lang.T("Not a Basalt server") && state(4) == Lang.T("No answer"));
        Check("the window lists this PC and the four servers, each with its own state", ok && state(0) == Lang.T("Stopped"), string.Join(" | ", Enumerable.Range(0, cards.Count).Select(state)));
        Pump(300); float ws = sized(w); string tight = Wpf.Tight(w);
        Check("        it has the size that its monitor needs (" + ws * 100 + "%, main monitor " + Native.Scale(Screen.PrimaryScreen.Bounds) * 100 + "%), and room for its texts", Wpf.Fits(w, ws) && tight == "", Wpf.Bounds(w) + " " + tight);
        Check("        it opens on the one that is followed", Get<object>(w, "chosen") == cards[1] && !Get<Button>(w, "follow").Enabled && Get<Button>(w, "follow").Text == Lang.T("Followed"));
        ok = Until(6000, () => view.Map.HasData && !view.Empty);
        Check("        with its expert map, moving", ok && frames.IsEnabled && Get<TextBlock>(w, "why").Text == "" && Get<TextBlock>(w, "vram").Text.Contains("%"), "map " + view.Map.HasData + ", " + view.ActualWidth + "x" + view.ActualHeight + " " + Get<TextBlock>(w, "vram").Text);
        Pump(a.Length > 3 && a[3] == "long" ? 60000 : 14000); Shot(w, "servers-1-followed-busy");
        bool labelled = Wpf.All<Button>((System.Windows.DependencyObject)w.Content).Where(b => b.IsVisible && b != cb && b.TemplatedParent == null).All(b => b.ToolTip is string s && s.Length > 10); w.Page = 1; Pump(300);
        bool second = cb.Visible && !Get<Button>(w, "add").Visible && Get<HelperPage[]>(w, "helpers")[0].Visible && !view.Visible; string tight2 = Wpf.Tight(w); Shot(w, "servers-10-page-2"); w.Page = 0; Pump(300);
        Check("        every button but Close says what it does, and its second page comes and goes", labelled && second && Get<Button>(w, "add").Visible && !Get<HelperPage[]>(w, "helpers")[0].Visible && tight2 == "", labelled + " " + second + " " + tight2);
        // What the moving map costs: this program's processor time over four seconds, as a share of one core.
        Func<int, double> cost = every =>
        {
            frames.Interval = TimeSpan.FromMilliseconds(every); Pump(500);
            var me = Process.GetCurrentProcess(); TimeSpan before = me.TotalProcessorTime; var sw = Stopwatch.StartNew(); Pump(4000); me.Refresh();
            return (me.TotalProcessorTime - before).TotalMilliseconds / sw.ElapsedMilliseconds * 100;
        };
        TimeSpan usual = frames.Interval; Rectangle home = Wpf.Bounds(w);
        w.Topmost = true;       // what is covered is not drawn, and would cost nothing
        foreach (Screen sc in new[] { Screen.FromRectangle(home), Screen.PrimaryScreen }.Distinct())
        {
            Wpf.Move(w, sc.WorkingArea.X + 40, sc.WorkingArea.Y + 40); Pump(1500);
            float now = Native.Scale(sc.Bounds); string cutOff = Wpf.Tight(w);
            Check("on a monitor at " + now * 100 + "%: the window has the size for it, with room for its texts", Wpf.Fits(w, now) && cutOff == "", Wpf.Bounds(w) + " " + cutOff); Shot(w, "servers-9-at-" + now * 100);
            double rest = cost(100000), at40 = cost(40), at80 = cost(80);
            Console.WriteLine("note  the window with a moving map on a monitor at " + now * 100 + "%, map " + view.ActualWidth.ToString("0") + "x" + view.ActualHeight.ToString("0") + ": of one core " + rest.ToString("0.0") + "% without frames, "
                + at40.ToString("0.0") + "% with one every 40 ms, " + at80.ToString("0.0") + "% every 80 ms");
        }
        frames.Interval = usual; Wpf.Move(w, home.X, home.Y); Pump(1500); w.Topmost = false; var settle = Stopwatch.StartNew(); Until(5000, () => Wpf.Fits(w, ws));
        Rectangle back = Wpf.Bounds(w);
        Check("        and moved back, it has its first size again", Math.Abs(back.Width - home.Width) <= 4 && Math.Abs(back.Height - home.Height) <= 4 && Wpf.Fits(w, ws), back + " for " + home + ", after " + (1500 + settle.ElapsedMilliseconds) + " ms, " + w.ActualWidth + "x" + w.ActualHeight + " at " + System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleX + " and not " + ws);
        w.WindowState = System.Windows.WindowState.Minimized; Pump(400); bool resting = !frames.IsEnabled; w.WindowState = System.Windows.WindowState.Normal; Pump(700);
        Check("        minimized and back too, and its map moves again", Wpf.Bounds(w) == back && frames.IsEnabled, Wpf.Bounds(w) + ", rested meanwhile " + resting);
        Set(A, "loading=1&percent=65&loaded=0&running=0");
        ok = Until(6000, () => state(1) == Lang.T("Loading model {0}%", 65) && view.Map.Loading); Pump(2500); Shot(w, "servers-2-loading");
        Check("        while it loads, the window's comb fills as the overlay's does", ok, state(1));
        Set(A, "loading=0&percent=-1&loaded=1&running=0"); Until(6000, () => state(1) == Lang.T("Ready, model on GPU")); Pump(2000);
        for (int i = 0; i < 5; i++) { Call(w, "Choose", cards[i]); Pump(i == 0 ? 600 : 2600); Shot(w, "servers-3-card-" + i); }
        Call(w, "Choose", cards[1]); string atOnce = state(1); Call(w, "Choose", cards[2]); atOnce += " | " + state(2);
        Check("choosing a card whose state is known does not show Connecting first", !atOnce.Contains(Lang.T("Connecting")), atOnce);
        Call(w, "Choose", cards[1]); Pump(300);
        Set(A, "hostile=1&loaded=1&running=1"); Pump(5000); Pump(300); Shot(w, "servers-6-hostile");
        Check("the window draws figures and a map that no Basalt sends, and goes on", faults == 0 && state(1) == Lang.T("Generating"), state(1) + ", errors " + faults);
        Set(A, "hostile=0&running=0&loaded=0&loading=1&percent=50&nomap=1"); Until(7000, () => view.Map.Loading);
        Set(A, "loading=0&percent=-1&loaded=1"); Pump(13000);
        int framesOn = 0, framesSeen = 0; var sampling = Stopwatch.StartNew();
        while (sampling.ElapsedMilliseconds < 3000) { Application.DoEvents(); framesSeen++; if (frames.IsEnabled) framesOn++; System.Threading.Thread.Sleep(15); }
        Check("a model that has no expert map: the full comb does not wait for one for ever, the window says that there is none, and its frames rest",
            !view.Map.Loading && framesOn < framesSeen / 2 && cards[1].Mapless && Get<TextBlock>(w, "why").Text == Lang.T("This model has no expert map."), "comb " + view.Map.Loading + ", frames on " + framesOn + " of " + framesSeen);
        Shot(w, "servers-7-no-map"); Set(A, "nomap=0"); Pump(2500);
        Set(A, "loaded=1&running=1");
        Call(w, "Choose", cards[0]); Pump(300);
        Check("this PC's card, while another is followed: it can be followed, and cannot be edited or removed", Get<Button>(w, "follow").Enabled && !Get<Button>(w, "edit").Enabled && !Get<Button>(w, "remove").Enabled && !Get<Button>(w, "open").Enabled);
        Call(w, "Choose", cards[2]); Pump(300); Call(w, "Turn");
        ok = Until(6000, () => status.Text == Lang.T("The API key is not accepted"));
        Check("Follow in the window turns the tray to that server", ok && settings.Following == At(B) && !Get<Button>(w, "follow").Enabled && Get<TextBlock>(w, "line").Text == Lang.T("The tray follows Basalt on {0} now.", "Den"), status.Text + " | " + Get<TextBlock>(w, "line").Text);

        // The dialog for a server.
        var d = new ServerDialog(settings, rb, "Den", At(B), server.Here);
        Func<string> result = () => Get<TextBlock>(d, "result").Text;
        Check("the dialog shows a server's address as it is typed, and its key hidden", Get<TextBox>(d, "address").Text == "127.0.0.1:18802" && Get<Ui.Secret>(d, "key").Text == "nope" && !Get<Ui.Secret>(d, "key").Shown, Get<TextBox>(d, "address").Text);
        Call(d, "Test"); ok = Until(6000, () => result().Contains(Lang.T("The API key is not accepted")));
        Check("Test with the wrong key says that Basalt answers and that the key is not accepted", ok && result().Contains("qwen4:35b-a3b"), result());
        Get<Ui.Secret>(d, "key").Text = "key-for-b"; Call(d, "Test"); ok = Until(6000, () => result().Contains(Lang.T("The API key is accepted.")));
        Check("        and with the right one that it is accepted", ok, result());
        Get<TextBox>(d, "address").Text = "127.0.0.1:18801"; Call(d, "Accept");
        Check("an address that is on the list already is refused", d.Result == null && result() == Lang.T("That server is on the list already."), result());
        Get<TextBox>(d, "address").Text = "not an address"; Call(d, "Accept");
        Check("        and so is what cannot be an address", d.Result == null && result() == Lang.T("Give the address like 192.168.1.20 or pc-name:11434."), result());
        Get<TextBox>(d, "address").Text = "localhost:18791"; Call(d, "Accept"); string own1 = result(); Get<TextBox>(d, "address").Text = "127.0.0.1:18791"; Call(d, "Accept");
        Check("        and so is this PC's own Basalt under another name", d.Result == null && own1 == Lang.T("That is this PC's own Basalt, which the list has as This PC.") && result() == own1, own1);
        Get<TextBox>(d, "address").Text = "127.0.0.1:18810"; Call(d, "Test"); ok = Until(9000, () => result() == Lang.T("No answer") + ".");
        Check("        Test on a PC that is off says No answer", ok, result());
        Get<TextBox>(d, "address").Text = " 127.0.0.1:18802/ "; Get<TextBox>(d, "name").Text = ""; Call(d, "Accept");
        Check("OK takes the address in its one form, and the PC's name where none was typed", d.Result != null && d.Result.Address == At(B) && d.Result.Name == "127.0.0.1" && d.Result.Key == "key-for-b", d.Result == null ? "none" : d.Result.Address + " " + d.Result.Name);
        d = new ServerDialog(settings, null, "", "", server.Here); d.Show(); Pump(500); Shot(d, "dialog-add");
        string dialogTight = Wpf.Tight(d);
        Check("the dialog has the size that its monitor needs, and room for its texts", Wpf.Fits(d, sized(d)) && dialogTight == "", Wpf.Bounds(d) + " " + dialogTight);
        Get<TextBox>(d, "address").Text = "127.0.0.1:18802"; Get<TextBox>(d, "name").Text = "Den"; Get<Ui.Secret>(d, "key").Text = "key-for-b"; Call(d, "Test"); Until(5000, () => result().Length > 0 && !result().StartsWith("Asking")); 
        d.Close();
        var d2 = new ServerDialog(settings, rb, "Den", At(B), server.Here); d2.Show(); Pump(300); Call(d2, "Test"); Until(5000, () => Get<TextBlock>(d2, "result").Text.Contains("ms")); Pump(200); Shot(d2, "dialog-edit-tested"); dialogTight = Wpf.Tight(d2); d2.Close(); Check("        also for what a test says", dialogTight == "", dialogTight);

        // Looking for servers: one address at a time here, since the stand-ins are on this PC only.
        var one = typeof(Discover).GetMethod("One", F);
        using (var gate = new System.Threading.SemaphoreSlim(4))
        using (var plainHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(3) })
        {
            Func<int, string[]> look = p => ((Task<string[]>)one.Invoke(null, new object[] { plainHttp, gate, "127.0.0.1", p })).Result;
            string[] fa = look(A), fo = look(Other), fd = look(Dead);
            Check("the search takes an address where Basalt answers, and not one where something else or nothing does", fa != null && fa[1] == At(A) && fo == null && fd == null, fa == null ? "none" : fa[0] + " " + fa[1]);
        }
        Check("        and it sends no key", Convert.ToInt32(Seen(Other)["auth_headers"]) == 0);
        if (a.Length > 3 && a[3] == "scan")
        {
            var clock = Stopwatch.StartNew(); List<string[]> got = Discover.Run(new[] { 11434 }, new string[0]);
            Console.WriteLine("note  a search of this PC's own network took " + clock.ElapsedMilliseconds + " ms and found " + (got == null ? "no private network" : got.Count + ": " + string.Join(", ", got.Select(g => g[0] + " " + g[1]))));
        }
        // A found one, as a card.
        var fc = new ServerCard { Found = true, Name = "GAMING-PC", Address = "http://127.0.0.1:18804" }; cards.Add(fc);
        Call(w, "Choose", fc); Pump(3000);
        Check("a server that was found is a card that can be added, and not followed before that", !Get<Button>(w, "edit").Enabled && !Get<Button>(w, "follow").Enabled && settings.Servers.Count == 4);
        Func<ServerCard, Button> adder = c => { var todo = new Queue<System.Windows.DependencyObject>(); todo.Enqueue(Get<System.Windows.Controls.ListBox>(w, "list").ItemContainerGenerator.ContainerFromItem(c)); while (todo.Count > 0) { var x = todo.Dequeue(); if (x is Button b && b.IsVisible) return b; for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(x); i++) todo.Enqueue(System.Windows.Media.VisualTreeHelper.GetChild(x, i)); } return null; };
        Button adds = adder(fc); var cardLine = (System.Windows.FrameworkElement)Get<System.Windows.Controls.ListBox>(w, "list").ItemContainerGenerator.ContainerFromItem(fc);
        var spot = adds == null ? new System.Windows.Rect() : adds.TransformToAncestor(cardLine).TransformBounds(new System.Windows.Rect(adds.RenderSize));
        Check("        with a button on its card, inside it, and on no other card", adds != null && adds.Text == Lang.T("Add this one…") && spot.Top > 30 && spot.Bottom < cardLine.ActualHeight - 8 && spot.Right < cardLine.ActualWidth && cards.Where(c => c != fc).All(c => adder(c) == null), spot + " in " + cardLine.RenderSize);
        string offered = null; var pressed = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) }; pressed.Tick += (s1, e1) => { var dd = Shell.Open<ServerDialog>().FirstOrDefault(x => x.IsVisible); if (dd == null) return; pressed.Stop(); offered = Get<TextBox>(dd, "address").Text + " " + Get<TextBox>(dd, "name").Text; dd.Close(); };
        pressed.Start(); Wpf.Click(adds); pressed.Stop(); Check("        which asks for its key, with the address and the name filled in", offered == "127.0.0.1:18804 GAMING-PC" && settings.Servers.Count == 4 && cards.Contains(fc), offered);
        Shot(w, "servers-4-found");
        Call(w, "Found", new List<string[]> { new[] { "GAMING-PC", "http://127.0.0.1:18804", null }, new[] { "127.0.0.1", At(B), "Den" } }, true);
        string found1 = Get<TextBlock>(w, "line").Text; int cardsThen = cards.Count;
        Call(w, "Found", new List<string[]> { new[] { "127.0.0.1", At(B), "Den" } }, true); string found2 = Get<TextBlock>(w, "line").Text;
        Check("a search that finds again what waits here to be added says that it found it, and one that finds only what the list has says that",
            found1 == Lang.T("Found {0} on the network. Add the ones that are yours, with their API key.", 1) && cardsThen == 6 && found2 == Lang.T("Every Basalt that answered is on the list already.") && Get<object>(w, "chosen") == fc, found1 + " | " + found2 + " | " + cardsThen);
        // Figures that do not come for one look.
        var apart = new ServerCard { Name = "Lone", Address = "http://127.0.0.1:18999" };
        Func<bool> figured = () => apart.Stats != null;
        var healthy = new Server.Look { Health = Json.Object("{\"status\":\"ok\",\"service\":\"basalt\",\"loaded\":true}"), Ms = 3 };
        var withFigures = new Probe { Look = healthy, Asked = true, Figures = Figure.Parse("basalt_requests_running 1\nbasalt_decode_tokens_per_second 50\n") };
        var without = new Probe { Look = healthy, Asked = true, Lost = true };
        Call(w, "Take", apart, withFigures); bool t1 = figured(); Call(w, "Take", apart, without); bool t2 = figured(); Call(w, "Take", apart, without); bool t3 = figured();
        Call(w, "Take", apart, withFigures); Call(w, "Take", apart, new Probe { Look = healthy }); bool t4 = figured(), asked4 = apart.Asked;
        Check("figures that did not come for one look stay as they were, after two looks they are gone, and a look that asked for none is known as that", t1 && t2 && !t3 && !t4 && !asked4, t1 + " " + t2 + " " + t3 + " " + t4 + " " + asked4);
        Call(w, "Remove"); Pump(300);
        Check("        Remove takes it off again without a question", cards.Count == 5);
        // More cards than fit, and the keys and the mouse on them.
        var listC = Get<System.Windows.Controls.ListBox>(w, "list"); ServerCard chosenWas = Get<ServerCard>(w, "chosen");
        for (int i = 0; i < 12; i++) cards.Add(new ServerCard { Found = true, Name = "PC-" + i, Address = "http://127.0.0.1:" + (18900 + i) });
        listC.SelectedItem = null; bool kept = listC.SelectedItem == chosenWas && Get<ServerCard>(w, "chosen") == chosenWas;
        listC.SelectedItem = cards[cards.Count - 1]; Pump(200);
        var line = (System.Windows.FrameworkElement)listC.ItemContainerGenerator.ContainerFromIndex(cards.Count - 1); System.Windows.Rect at = line.TransformToAncestor(listC).TransformBounds(new System.Windows.Rect(line.RenderSize));
        Check("one card is always the chosen one, and one further down than there is room for is brought into view", kept && Get<ServerCard>(w, "chosen") == cards[cards.Count - 1] && at.Top >= -1 && at.Bottom <= listC.ActualHeight + 1, kept + " " + at + " of " + listC.ActualHeight);
        Pump(1200); Shot(w, "servers-8-many");
        // The arrow keys go on from the chosen card, also when it was not chosen with them.
        w.Activate(); Pump(200); listC.Focus(); Pump(50); Call(w, "Choose", cards[2]); Pump(200); var holds = System.Windows.Input.Keyboard.FocusedElement as System.Windows.UIElement;
        if (!w.IsActive || holds == null || !listC.IsKeyboardFocusWithin) Console.WriteLine("skip  a card is chosen without the keyboard, then Down is pressed: the window did not get the keyboard here");
        else { holds.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(listC), 0, System.Windows.Input.Key.Down) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent }); Pump(200); Check("a card is chosen without the keyboard, then Down is pressed: the next card is chosen, not the first", Get<ServerCard>(w, "chosen") == cards[3], "card " + cards.IndexOf(Get<ServerCard>(w, "chosen"))); }
        Call(w, "Choose", cards[cards.Count - 1]); Pump(200);
        Action<System.Windows.Input.Key> press = k => listC.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(listC), 0, k) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        int had0 = cards.Count; press(System.Windows.Input.Key.Delete); Pump(200); Check("        the Delete key takes the chosen one off", cards.Count == had0 - 1 && Get<ServerCard>(w, "chosen") == cards[0], had0 + " -> " + cards.Count);
        while (cards.Count > 5) cards.RemoveAt(cards.Count - 1); Pump(300);

        // A server whose address is changed is another server: its card starts anew. The dialog is filled in as a person would.
        Func<ServerCard, string> addr = c => c.Address; Func<ServerCard, int> course = c => c.Speeds.Count;
        Action<string, string> edit = (address, called) => { fill = sd => { Get<TextBox>(sd, "address").Text = address; Get<TextBox>(sd, "name").Text = called; Call(sd, "Accept"); }; Call(w, "Edit", Get<object>(w, "chosen")); Pump(400); };
        Call(w, "Choose", cards[1]); Pump(300); ServerCard oldCard = cards[1]; int had = course(oldCard);
        edit("localhost:18801", "R&D PC");
        ServerCard newCard = cards[1];
        Check("Edit with another address and name: saved, and the card starts without the other address's course", settings.Servers[0].Name == "R&D PC" && settings.Servers[0].Address == "http://localhost:18801" && settings.Servers[0].Key == "key-for-a"
            && addr(newCard) == "http://localhost:18801" && newCard != oldCard && had > 3 && course(newCard) < had && cards.Count == 5 && Get<object>(w, "chosen") == newCard, had + " -> " + course(newCard) + ", " + settings.Servers[0].Address);
        said = (string)Call(tray, "Follow", settings.Servers[0]); ok = Until(8000, () => status.Text == Lang.T("Ready, model on GPU"));
        menu.Fill();
        Check("a name with an & in it is shown as it is, in the menu, the tip and the window's line", ok && Get<Ui.Entry>(tray, "version").Text == Lang.T("Basalt on {0}", "R&D PC") && icon.Text.StartsWith("R&D PC: "), status.Text + " | " + Get<Ui.Entry>(tray, "version").Text + " | " + icon.Text);
        Check("a server that is on the list no more cannot be followed", Call(tray, "Follow", new Settings.Remote("Nobody", "http://127.0.0.1:18877", "")) == null && settings.Following == "http://localhost:18801");
        Call(w, "Choose", cards[1]); Pump(300); edit("127.0.0.1:18801", "Workshop PC");
        ok = Until(8000, () => status.Text == Lang.T("Ready, model on GPU") && icon.Text.StartsWith("Workshop PC: "));
        Check("Edit of the one that is followed: the tray goes on following it at its new address", ok && settings.Following == At(A) && server.Far != null && server.Far.Address == At(A) && settings.Servers[0].Name == "Workshop PC", status.Text + " | " + icon.Text + " | " + settings.Following);
        Call(tray, "Follow", settings.Servers[1]); Until(8000, () => status.Text == Lang.T("The API key is not accepted")); Pump(1800);

        // The key is put right in the dialog, while that server is the one followed.
        Call(w, "Choose", cards[2]); Pump(300);
        fill = sd => { Get<Ui.Secret>(sd, "key").Text = "key-for-b"; Call(sd, "Accept"); }; Call(w, "Edit", Get<object>(w, "chosen")); Pump(400);
        ok = Until(12000, () => status.Text == Lang.T("Ready, GPU free") && stats() != null && state(2) == Lang.T("Ready, GPU free"));
        Check("a key that was turned down is put right in the dialog: the tray, the overlay and the window have that server's figures", ok && settings.Servers[1].Key == "key-for-b", status.Text + " | " + state(2));
        Set(B, "rekey=another-key"); ok = Until(15000, () => status.Text == Lang.T("The API key is not accepted"));
        Check("a key that the server takes no more is said so, also after it was taken once", ok && !server.Answers(server.Far), status.Text);
        Set(B, "rekey=key-for-b"); ok = Until(15000, () => status.Text == Lang.T("Ready, GPU free"));
        Check("        and the server is followed again when it takes the key again", ok, status.Text);

        // Removing.
        asked.Clear(); Call(w, "Choose", cards[4]); Pump(200); Call(w, "Remove"); Pump(500);
        Check("Remove asks, and takes the server off the list and out of settings.json", asked.Count == 1 && asked[0].Contains("Laptop") && cards.Count == 4 && settings.Servers.Count == 3 && !File.ReadAllText(folder + "settings.json").Contains("Laptop"), string.Join(" | ", asked));
        asked.Clear(); Call(w, "Choose", cards[2]); Pump(200); Call(w, "Remove");
        ok = Until(9000, () => server.Running && !server.Remote);
        Check("removing the one that is followed says that the tray goes back to this PC, and it does", ok && asked.Count == 1 && asked[0].Contains(Lang.T("The tray follows it now, and goes back to Basalt on this PC.")) && settings.Following == "" && settings.Servers.Count == 2, string.Join(" | ", asked));
        Until(6000, () => state(0) != Lang.T("Stopped") && state(0) != Lang.T("Connecting")); Call(w, "Choose", cards[0]); Pump(2500); Shot(w, "servers-5-this-pc");
        Check("this PC's card shows its own Basalt now, as the one that is followed", state(0) != Lang.T("Stopped") && !Get<Button>(w, "follow").Enabled, state(0));
        local = own(); localId = local == null ? 0 : local.Id;
        w.Close(); Pump(300);
        Check("the window closes, and stops asking", Get<ServersWindow>(tray, "others") == null && !Get<DispatcherTimer>(w, "timer").IsEnabled);
        answers.Stop(); Call(tray, "Quit"); Pump(1500);
        gone = false; try { gone = Process.GetProcessById(localId).HasExited; } catch (ArgumentException) { gone = true; }
        Check("Exit ends this PC's Basalt as before", gone && localId != 0);

        // ---- Exit while a job has Basalt as a Windows service stopped ----
        decide = t => false; answers.Start();
        var tray2 = new Tray(folder); var server2 = Get<Server>(tray2, "server");
        Until(20000, () => server2.Running); Pump(500); Call(tray2, "Stop"); Pump(500);
        var stand = new Fake(folder) { state = 4 };
        typeof(Tray).GetField("service", F).SetValue(tray2, stand); typeof(Server).GetField("service", F).SetValue(server2, stand); server2.Refresh();
        var hold = new System.Threading.ManualResetEvent(false);
        Call(tray2, "Work", "A job", (Func<Job, Outcome>)(j => { j.StopServer(); hold.WaitOne(20000); return new Outcome(); }), true);
        bool halted = Until(6000, () => stand.stops == 1); int startsThen = stand.starts;
        answers.Stop(); Call(tray2, "Quit"); Pump(300);
        Check("Exit while a job has Basalt as a Windows service stopped starts that service again", halted && startsThen == 0 && stand.starts == 1 && stand.state == 4,
            stand.stops + " stops, " + stand.starts + " starts, " + (File.Exists(folder + "logs\\update.log") ? File.ReadAllLines(folder + "logs\\update.log").LastOrDefault() : "no log"));
        hold.Set();
        Check("nothing went wrong on the tray's own thread in all of this", faults == 0, faults);
        Console.WriteLine(bad + " failed"); return bad;
    }
}
// Basalt as a Windows service, without Windows: what the tray asks of it is counted.
class Fake : Service
{
    public int state = 1, starts, stops;
    public Fake(string root) : base(root) { }
    public override bool Here { get { return true; } }
    protected override int State { get { return state; } }
    public override string Start() { starts++; state = 4; return null; }
    public override void Stop() { stops++; state = 1; }
    public override string LastLine { get { return "last words"; } }
}
