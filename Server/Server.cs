using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// Basalt itself. This PC's own is a process of this program or, when Basalt is installed as a Windows service, that service.
// In its place the Basalt of another PC can be followed: that one is only asked, and never started or stopped from here.
class Server
{
    readonly string root, data;     // data: where the settings and logs are. Not the Basalt folder for a tray under Program Files
    readonly Settings settings;
    readonly Service service;       // null: there is none to ask, as in the service itself
    volatile Settings.Remote far;   // the Basalt on another PC that is followed in place of this one's, or null
    volatile Settings.Remote met;   // that one, while it answers as Basalt
    volatile Settings.Remote refused;       // that one, after it turned its key down
    long looked;                    // when the service was last asked, so that it is not asked at every step
    readonly object seeing = new object();
    bool viaService, serviceUp, watched;
    readonly object gate = new object();
    Process process;
    IntPtr job;
    StreamWriter log;
    string lastLine = "";
    int port = 11434;

    // This is the service, which has every right on this PC.
    public bool Guarded;

    public event Action<string> Exited;

    public Server(string root, Settings settings, Service service = null)
    {
        this.root = root;
        this.settings = settings;
        this.service = service;
        data = settings.Folder;
        // It may run already, with the settings that it has.
        if (AsService) port = PortIn(Apart ? ArgsIn(root) : Args());
    }

    // One at a time: the overlay asks from a thread of its own, and what it read before a stop must not stand after it.
    void See()
    {
        lock (seeing)
        {
            long now = Environment.TickCount64;
            if (service == null || (looked != 0 && now - looked < 1000)) return;
            looked = now;
            viaService = service.Here;
            serviceUp = viaService && service.Running;
        }
    }

    // From now on the questions go to this Basalt on another PC. Null: this PC's own again.
    // Whether this PC's own is stopped meanwhile is for the tray to say.
    public void Follow(Settings.Remote other) { met = refused = null; far = other; }
    public Settings.Remote Far { get { return far; } }
    public bool Remote { get { return far != null; } }

    // The other PC answered as Basalt, or (null) does so no more. Until it has, nobody asks it for figures, which takes the key.
    public void Met(Settings.Remote other) { met = other; }

    // at (null: this PC's own) is the one that is followed, and it can be asked: this PC's own runs, another PC's answers as Basalt.
    public bool Answers(Settings.Remote at) { return far == at && (at == null ? Running : met == at); }

    // The other PC turned its key down at the last request that carried it. Taken: it took the key since.
    public bool Refused(Settings.Remote at) { return at != null && refused == at; }
    public void Taken(Settings.Remote at) { if (refused == at) refused = null; }

    // Basalt is installed as a Windows service that runs this folder's Basalt.
    public bool AsService { get { See(); return viaService; } }

    // After the service was installed, removed, started or stopped.
    public void Refresh() { lock (seeing) looked = 0; }

    // For the tray's timer: says when the service's Basalt went away without being asked to.
    public void Watch()
    {
        if (Remote || !AsService || process != null) { watched = false; return; }
        bool up = Running;
        if (watched && !up && Exited != null)
        {
            int how = service.Ended;
            if (how == 0) return;       // Windows does not say, or it is just stopping: asked again next time
            watched = false;
            Exited(how == 2 ? service.LastLine : null);     // null: someone stopped it, in Windows' list of services or with sc
            return;
        }
        watched = up;       // also one that Windows started, or someone in Windows' own list of services
    }

    const string DefaultArgs = "--alias qwen4:35b-a3b --port 11434 --max-running 2 --kv int8 --max-context 262144 --ple-io direct --vision dynamic --idle-unload 900 --lazy";

    // The server's options, from basalt-args.txt. The file is made with the defaults when it is missing.
    public string Args()
    {
        string file = Path.Combine(data, "basalt-args.txt");
        if (!File.Exists(file)) File.WriteAllText(file, DefaultArgs + Environment.NewLine);
        return File.ReadAllText(file).Trim();
    }

    public void SaveArgs(string line)
    {
        File.WriteAllText(Path.Combine(data, "basalt-args.txt"), line + Environment.NewLine);
    }

    // The port that the options name. Basalt's own is 8080.
    public int Port
    {
        get { return PortIn(Args()); }
    }

    static int PortIn(string args) { int p; return int.TryParse(Options.Parse(args).Port, out p) ? p : 8080; }
    static string ArgsIn(string folder)
    {
        try { return File.ReadAllText(Path.Combine(folder, "basalt-args.txt")).Trim(); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
    }

    // ---- a service that has settings of its own ----

    // Under Program Files the service has a copy of the settings that only an administrator can change. Whoever can change
    // what it is started with could have it run any program.
    bool Apart { get { return !string.Equals(root.TrimEnd('\\'), data.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); } }

    // What a service in this folder is started with.
    static string Said(Settings s, string folder)
    {
        string file = Path.Combine(folder, "api-key.txt");
        return string.Join("\n", Path.Combine(s.Models, s.ModelFile), ArgsIn(folder), s.Share && File.Exists(file) ? KeyIn(file) : "");
    }

    // Gives the service the settings as they are now, when it has others. Windows asks the user. Null when it has them, else what to tell.
    public string Give()
    {
        if (!AsService || !Apart) return null;
        string unfit = Service.Unfit(Args());
        if (unfit != null) return Service.Refuse(unfit);
        try { if (Said(Settings.Peek(root), root) == Said(settings, data)) return null; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }     // not known is not the same
        return service.Take(data) ? null : Lang.T("The service still has its old settings. Windows did not get the permission to change them.");
    }

    string Model { get { return Path.Combine(settings.Models, settings.ModelFile); } }

    // What Basalt is started with. With a key the network may connect, without one only this PC.
    public string Command()
    {
        string net = Shared ? "--host 0.0.0.0 --api-key-file \"" + KeyFile + "\"" : "--host 127.0.0.1";
        return "serve \"" + Model + "\" " + net + " " + Args();
    }

    // Writes the key for sharing. Empty: a new one is made.
    public void SetKey(string key)
    {
        if (key.Length == 0) key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        else if (File.Exists(KeyFile) && KeyIn(KeyFile) == key) return;
        File.WriteAllText(KeyFile, key);
    }

    // The key in a key file: its first line, as Basalt reads it.
    public static string KeyIn(string file) { return (File.ReadLines(file).FirstOrDefault() ?? "").Trim(); }

    public string KeyFile { get { return Path.Combine(data, "api-key.txt"); } }
    public bool Shared { get { return settings.Share && File.Exists(KeyFile); } }
    // The service writes its log beside the program.
    public string LogFile { get { return Place.Log(AsService ? root : data, "basalt.log"); } }
    public string OverlayLog { get { return Place.Log(data, "overlay.log"); } }
    // Where this PC's own Basalt answers. While it does not run: where it would, by its options.
    public string Here
    {
        get
        {
            int p = port;
            if (!Running) try { p = Port; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return "http://127.0.0.1:" + p;
        }
    }
    // The key of this PC's own Basalt. While it runs, the one that it was started with: another may be in the file since.
    public string HereKey
    {
        get
        {
            string k = started, file = AsService && Running ? Path.Combine(root, "api-key.txt") : KeyFile;      // the service's own copy
            return process != null && k != null ? k : Shared && File.Exists(file) ? KeyIn(file) : "";
        }
    }
    string started;
    // The page and the key of the one that is followed, for the tray's menu.
    public string Url { get { Settings.Remote r = far; return (r != null ? r.Address : "http://127.0.0.1:" + port) + "/"; } }
    public string Key { get { Settings.Remote r = far; return r != null ? r.Key : HereKey; } }
    // This PC's own Basalt runs, started here or as the service.
    public bool Running { get { if (process != null) return true; See(); return serviceUp; } }

    string Exe { get { return Path.Combine(root, "current", "bin", "basalt.exe"); } }
    public bool Installed { get { return File.Exists(Exe) && Place.Sound(root); } }

    // Returns null when started, else what is wrong.
    public string Start()
    {
        if (Running) return null;
        string home = Path.Combine(root, "current"), exe = Exe;
        if (!Installed) return Lang.T("Basalt is not installed.");
        if (!File.Exists(Model)) return Lang.T("The model {0} is not in {1}.", settings.ModelFile, settings.Models);

        port = Port;
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port))
            return Lang.T("Port {0} is in use. Quit Ollama, or close the other Basalt window.", port);
        if (AsService)
        {
            string problem = Give() ?? service.Start();
            Refresh();
            watched = problem == null;
            return problem;
        }

        var info = new ProcessStartInfo(exe, Command())
        {
            WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        if (Guarded) Tools.Guard(info);
        info.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";

        try
        {
            log = new StreamWriter(new FileStream(Place.Ready(LogFile), FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            lastLine = "";
            var p = new Process { StartInfo = info, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => Write(e.Data);
            p.ErrorDataReceived += (s, e) => Write(e.Data);
            p.Exited += (s, e) => OnExit(p);
            started = Shared ? KeyIn(KeyFile) : "";
            Native.HeedCtrlC();
            p.Start();
            // The job ends every child process with us, even if this program crashes.
            job = Native.KillOnCloseJob(p.Handle, out int loose);
            // One that has ended already cannot be put into a job, and need not be.
            if (loose != 0 && !p.HasExited) Write("[tray] Basalt may keep running if this program crashes (Windows error " + loose + ").");
            process = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (p.HasExited) OnExit(p);
            return null;
        }
        catch (Exception e)
        {
            CloseLog();
            return Lang.T("Could not start Basalt:") + " " + e.Message;
        }
    }

    // patience: how long Basalt may take to end by itself, in ms.
    public void Stop(int patience = 10000)
    {
        if (process == null && AsService)
        {
            watched = false;
            service.Stop();
            Refresh();
            return;
        }
        Leave(patience);
    }

    // Ends the server that this program started itself. The service is left running: that is what it is for.
    // Basalt gets a Ctrl+C, as in its own window: it then ends its engine and writes down what it keeps. The job is for the
    // one that does not end in time, and for what is left of it.
    public void Leave(int patience = 10000)
    {
        Process p;
        lock (gate) { p = process; process = null; }
        if (p == null) return;
        try
        {
            if (!Native.CtrlC(p.Id)) Write("[tray] Basalt could not be asked to stop, and was ended.");
            else if (!p.WaitForExit(patience)) Write("[tray] Basalt did not stop in time, and was ended.");
            else Thread.Sleep(100);         // let the last output lines arrive
        }
        catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }       // it has ended meanwhile
        EndJob();
        try { if (!p.WaitForExit(3000)) p.Kill(); p.WaitForExit(5000); }
        catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }       // it has ended meanwhile
        CloseLog();
    }

    void OnExit(Process p)
    {
        lock (gate)
        {
            if (process != p) return;       // stopped by us, or already handled
            process = null;
        }
        EndJob();
        Thread.Sleep(300);                  // let the last output lines arrive
        string line = lastLine;
        CloseLog();
        if (Exited != null) Exited(line);
    }

    void EndJob()
    {
        IntPtr j = Interlocked.Exchange(ref job, IntPtr.Zero);
        if (j == IntPtr.Zero) return;
        Native.TerminateJobObject(j, 0);
        Native.CloseHandle(j);
    }

    void Write(string line)
    {
        if (line == null) return;
        if (line.Trim().Length > 0) lastLine = line.Trim();
        lock (gate) if (log != null) log.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + line);
    }

    void CloseLog()
    {
        lock (gate) { if (log != null) log.Dispose(); log = null; }
    }

    // What a Basalt says about itself when it is asked how it is.
    public class Look
    {
        public Dictionary<string, object> Health;   // its answer, which has "loaded". Null: there is none to go by
        public bool Silent;                         // nothing answered, or not in time
        public bool Starting;                       // Basalt is there, and still starts
        public bool Refused;                        // Basalt is there, and turns this address away
        public bool Unsafe;                         // https, and no connection that can be trusted
        public string Said;                         // its own words for turning it away, for the user to read
        public long Ms = -1;                        // how long the answer took

        // What is wrong, in words. Null: nothing, it answered as Basalt.
        public string Why
        {
            get
            {
                return Health != null ? null : Silent ? Lang.T("No answer") : Starting ? Lang.T("Starting")
                    : Refused ? Lang.T("It refuses this address") : Unsafe ? Lang.T("No secure connection") : Lang.T("Not a Basalt server");
            }
        }
    }

    // Asks the Basalt at an address how it is. No key goes with this: a key is for one that has said it is Basalt.
    // Whatever is at the address, and whatever it sends, this gives a Look and throws nothing.
    public static Look Ask(string at, int wait = 0)
    {
        var look = new Look();
        var clock = Stopwatch.StartNew();
        try
        {
            int code;
            string text = Exchange(brief, at, "", "GET", "/health", null, wait, out code);
            look.Ms = clock.ElapsedMilliseconds;
            Dictionary<string, object> d;
            try { d = Json.Object(text); }
            catch (System.Text.Json.JsonException) { return look; }       // something else answers there
            object v;
            // Basalt answers 503 while it starts, and can be told to do so while a model loads (--health-loading 503).
            if ((code == 200 || code == 503) && d.ContainsKey("loaded")) look.Health = d;
            else if (code == 503 && d.TryGetValue("service", out v) && v as string == "basalt") look.Starting = true;
            else if (code == 403)
            {
                // Without a key, Basalt answers only under the names that it knows as its own.
                var error = d.TryGetValue("error", out v) ? v as Dictionary<string, object> : null;
                string said = error != null && error.TryGetValue("message", out v) ? v as string : null;
                if (said == null) return look;
                look.Refused = true;
                if (said.Length > 300) said = said.Substring(0, 300) + "…";
                look.Said = new string(said.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
            }
        }
        catch (HttpRequestException e)
        {
            HttpRequestError how = e.HttpRequestError;
            if (how == HttpRequestError.SecureConnectionError) look.Unsafe = true;
            // An answer that is not HTTP, or far too long, is something else's. The rest is no answer at all.
            else if (how != HttpRequestError.InvalidResponse && how != HttpRequestError.ResponseEnded && how != HttpRequestError.ConfigurationLimitExceeded) look.Silent = true;
        }
        catch (Exception e) when (e is TimeoutException || e is IOException) { look.Silent = true; }
        catch (Exception) { }       // an address that cannot be asked at all is no Basalt either
        return look;
    }

    // This PC's own.
    public Look AskHere() { return Ask("http://127.0.0.1:" + port); }

    // Basalt is asked directly, also where Windows has a proxy set: it is on this PC or on the user's own network as a rule,
    // and a proxy would read the key. An answer that points to another address is not followed either: the key goes only
    // where the user sent it.
    // A key may have letters outside ASCII in it. Basalt takes those as UTF-8, and without this line no such request is sent at all.
    static readonly SocketsHttpHandler wire = new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(4),
        RequestHeaderEncodingSelector = (name, request) => Encoding.UTF8
    };
    // An answer has a size, and more than that is not taken in. How a Basalt is fits in a few lines. Its figures and its map
    // are far smaller than what another PC may send, and this PC's own Basalt is given more room than that.
    static readonly HttpClient brief = new HttpClient(wire, false) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 64 * 1024 },
        direct = new HttpClient(wire, false) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 4 * 1024 * 1024 },
        near = new HttpClient(wire, false) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 32 * 1024 * 1024 };

    // The answer's text, from the one that was followed when the caller looked: at is null for this PC's own.
    // Nothing is sent when the tray has turned to another one since, or while the other PC does not answer as Basalt:
    // a key leaves only together with its own server's address.
    // wait: how long the whole answer may take, in milliseconds.
    // Throws HttpRequestException, with the StatusCode when Basalt answered with an error, and TimeoutException.
    public string Request(Settings.Remote at, string method, string path, string body, int wait = 0)
    {
        if (!Answers(at)) throw new HttpRequestException("Basalt is not there to ask.");
        if (at == null) return Send(near, "http://127.0.0.1:" + port, HereKey, method, path, body, wait);
        try { return Send(direct, at.Address, at.Key, method, path, body, wait); }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.Unauthorized || e.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            refused = at;       // the tray's next look says so, and tries the key again
            throw;
        }
    }

    // Sends a request whose answer comes line by line, and hands on each line as it comes. Ends with the answer, and with
    // an OperationCanceledException when stop says so: Basalt then ends the request too. Throws as Request does.
    public void Stream(Settings.Remote at, string path, string body, Action<string> line, CancellationToken stop)
    {
        if (!Answers(at)) throw new HttpRequestException("Basalt is not there to ask.");
        string key = at == null ? HereKey : at.Key;
        using (var request = new HttpRequestMessage(HttpMethod.Post, (at == null ? "http://127.0.0.1:" + port : at.Address) + path))
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            if (key.Length > 0 && !key.Any(char.IsControl)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            limit.CancelAfter(Silence);
            try
            {
                using (HttpResponseMessage a = near.Send(request, HttpCompletionOption.ResponseHeadersRead, limit.Token))
                using (limit.Token.Register(a.Dispose))         // what ends a read that waits for the next line
                {
                    if (!a.IsSuccessStatusCode)
                    {
                        if (at != null && (a.StatusCode == System.Net.HttpStatusCode.Unauthorized || a.StatusCode == System.Net.HttpStatusCode.Forbidden)) refused = at;
                        throw new HttpRequestException(a.StatusCode == System.Net.HttpStatusCode.BadRequest ? Reason(a) : "Basalt answered " + (int)a.StatusCode + ".", null, a.StatusCode);
                    }
                    using (var s = new StreamReader(a.Content.ReadAsStream(), Encoding.UTF8))
                    {
                        var text = new StringBuilder();
                        var some = new char[4096];
                        for (int n; (n = s.Read(some, 0, some.Length)) > 0;)
                        {
                            limit.CancelAfter(Silence);
                            for (int i = 0; i < n; i++)
                            {
                                if (some[i] != '\n') { text.Append(some[i]); continue; }
                                line(text.ToString().TrimEnd('\r'));
                                text.Clear();
                            }
                            if (text.Length > 4 * 1024 * 1024) throw new IOException("A line without an end.");
                        }
                        limit.Token.ThrowIfCancellationRequested();
                    }
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
            catch (Exception) when (limit.IsCancellationRequested) { throw new TimeoutException("Basalt did not answer in time."); }
        }
    }

    // What Basalt says about a request that it did not take: {"error": {"message": "…"}}
    static string Reason(HttpResponseMessage a)
    {
        try
        {
            var some = new char[4096];
            using (var s = new StreamReader(a.Content.ReadAsStream(), Encoding.UTF8))
            {
                object o;
                string all = new string(some, 0, s.ReadBlock(some, 0, some.Length));
                if (Json.Object(all).TryGetValue("error", out o) && o is Dictionary<string, object> e && e.TryGetValue("message", out o) && o is string) return (string)o;
            }
        }
        catch (Exception e) when (e is IOException || e is HttpRequestException || e is System.Text.Json.JsonException) { }
        return "Basalt answered " + (int)a.StatusCode + ".";
    }

    const int Silence = 300000;     // a model that is loaded first takes its time, and so does a long text

    // The same, for any Basalt: at is its address, as http://host:port.
    public static string Send(string at, string key, string method, string path, string body, int wait = 0)
    {
        return Send(direct, at, key, method, path, body, wait);
    }

    static string Send(HttpClient through, string at, string key, string method, string path, string body, int wait)
    {
        int code;
        string answer = Exchange(through, at, key, method, path, body, wait, out code);
        if (code > 299) throw new HttpRequestException("Basalt answered " + code + ".", null, (System.Net.HttpStatusCode)code);
        return answer;
    }

    // The answer's text with its status, also when that is an error's.
    static string Exchange(HttpClient through, string at, string key, string method, string path, string body, int wait, out int code)
    {
        using (var request = new HttpRequestMessage(new HttpMethod(method), at + path))
        using (var limit = new CancellationTokenSource(wait > 0 ? wait : body == null ? 2500 : 60000))
        {
            // A key is one line. One with a line break in it would put a line of its own into the request.
            if (key.Length > 0 && !key.Any(char.IsControl)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            if (body != null)
            {
                request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            }
            try
            {
                using (HttpResponseMessage a = through.Send(request, limit.Token))
                {
                    code = (int)a.StatusCode;
                    using (var s = new StreamReader(a.Content.ReadAsStream(), Encoding.UTF8)) return s.ReadToEnd();
                }
            }
            catch (OperationCanceledException) { throw new TimeoutException("Basalt did not answer in time."); }
        }
    }
}
