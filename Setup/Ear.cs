using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// This PC's own speech server: whisper.cpp's, as its project publishes it for Windows, with a Whisper model. Nothing of it is
// installed in Windows: the tray downloads both into its folder "voice", starts the program from there without a window when
// someone talks, on the processor and for this PC alone, and ends it when nobody has talked for a while.
sealed class Ear
{
    public static string Releases = "https://api.github.com/repos/ggml-org/whisper.cpp/releases?per_page=30";
    public const string Zip = "whisper-bin-x64.zip", Repo = "ggerganov/whisper.cpp", Model = "ggml-large-v3-turbo-q5_0.bin";
    const string Exe = "whisper-server.exe";
    const int Idle = 10 * 60 * 1000;        // ms without a recording, and it is ended

    readonly string folder, logFile;
    readonly Settings settings;
    readonly object gate = new object();
    Process process;
    IntPtr job;
    StreamWriter log;
    long written, used;
    int port;

    // data: where the tray keeps what changes, which is the Basalt folder unless that is under Program Files.
    public Ear(string data, Settings settings)
    {
        folder = Path.Combine(data, "voice");
        logFile = Place.Log(data, "voice.log");
        this.settings = settings;
    }

    string Home { get { return Path.Combine(folder, "whisper"); } }
    string Program { get { return Path.Combine(Home, Exe); } }
    string ModelFile { get { return Path.Combine(folder, Model); } }
    public bool Installed { get { return File.Exists(Program) && File.Exists(ModelFile); } }
    // Which release of the speech program is here. Empty: none, or it does not say.
    public string Version
    {
        get
        {
            try { return File.ReadAllText(Path.Combine(Home, "version.txt")).Trim(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
        }
    }
    public bool Running
    {
        get
        {
            Process p = process;
            try { return p != null && !p.HasExited; }
            catch (InvalidOperationException) { return false; }     // ended and put away by another thread just now
        }
    }

    // ---- download ----

    // Asks, then downloads what is missing: the program from GitHub and the model from Hugging Face, each checked against
    // the SHA-256 that is published for it.
    public Outcome Install(Job job)
    {
        try
        {
            if (Installed) return new Outcome { Message = Lang.T("Voice input is ready. Hold a bot's shortcut, speak, and let go.") };
            Dictionary<string, object> asset = null;
            string tag = null;
            if (!File.Exists(Program))
            {
                // The files for Windows are not at every release: the newest that has them.
                foreach (Dictionary<string, object> r in (Json.Read(Web.GetText(Releases)) as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>())
                {
                    asset = Web.Asset(r, n => n == Zip);
                    tag = Web.Value(r, "tag_name") as string;
                    if (asset != null) break;
                }
                if (asset == null) return new Outcome { Error = Lang.T("GitHub has no speech program for Windows just now.") };
            }
            ModelPack pack = ModelPack.At(settings, Repo, Model, folder);
            long model = pack.Present ? 0 : pack.Offered().Size, program = asset == null ? 0 : Web.Size(asset);
            job.Check();
            if (!job.Confirm(Lang.T("Voice input needs a speech program and its model in {0}.\n\nDownload them now? It is {1} MB: whisper.cpp from GitHub and the model {2} from Hugging Face.\n\nNothing is installed in Windows. The program runs from that folder, on the processor, only while you use voice.",
                folder, (model + program + 524288) / 1048576, Path.GetFileNameWithoutExtension(Model)))) return new Outcome { Declined = true };
            if (asset != null) Fetch(job, asset, tag);
            if (!pack.Present)
            {
                Outcome o = pack.Download(job);
                if (o.Error != null) return o;
            }
            return new Outcome { Message = Lang.T("Voice input is ready. Hold a bot's shortcut, speak, and let go.") };
        }
        catch (HttpRequestException e) { return new Outcome { Error = Lang.T("Getting the speech program failed.") + " " + e.Message }; }
        catch (IOException e) { return new Outcome { Error = e.Message }; }
        catch (UnauthorizedAccessException e) { return new Outcome { Error = e.Message }; }
    }

    // Of all that the archive holds, the server and the libraries that it loads are kept.
    static bool Needed(string name)
    {
        name = name.ToLowerInvariant();
        return name == Exe || name == "whisper.dll" || name.StartsWith("ggml") && name.EndsWith(".dll");
    }

    void Fetch(Job job, Dictionary<string, object> asset, string tag)
    {
        Directory.CreateDirectory(folder);
        string zip = Path.Combine(folder, Zip), fresh = Path.Combine(folder, "whisper.new");
        job.Progress(Lang.T("Downloading the speech program"));
        Web.Fetch(asset, zip, job, percent => job.Progress(Lang.T("Downloading the speech program {0}%", percent)));
        if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
        Tools.Unzip(zip, fresh, job);
        File.Delete(zip);
        // It becomes "whisper" only when all of it is there.
        string made = Path.Combine(fresh, "keep");
        Directory.CreateDirectory(made);
        foreach (string f in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Where(f => Needed(Path.GetFileName(f)) && Path.GetDirectoryName(f) != made))
            File.Move(f, Path.Combine(made, Path.GetFileName(f)), true);
        if (!File.Exists(Path.Combine(made, Exe))) { Directory.Delete(fresh, true); throw new IOException(Lang.T("The speech program was not in the download.")); }
        File.WriteAllText(Path.Combine(made, "version.txt"), tag ?? "");
        Stop();
        if (Directory.Exists(Home)) Directory.Delete(Home, true);
        Directory.Move(made, Home);
        Directory.Delete(fresh, true);
        job.Log("The speech program " + tag + " is in " + Home);
    }

    // ---- running ----

    // Starts it, if it does not run. Null, or what is in the way. It answers a moment later: see Ready.
    public string Start()
    {
        lock (gate)
        {
            used = Environment.TickCount64;
            if (Running) return null;
            if (!Installed) return Lang.T("Voice input is not set up on this PC.");
            Close();
            try
            {
                var free = new TcpListener(IPAddress.Loopback, 0);
                free.Start();
                port = ((IPEndPoint)free.LocalEndpoint).Port;
                free.Stop();
                var info = new ProcessStartInfo(Program)
                {
                    WorkingDirectory = Home, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                // Half of what Windows counts are whole cores on most PCs, and more threads than cores make it slower.
                int threads = Math.Max(2, Math.Min(16, Environment.ProcessorCount / 2));
                // The model by its place from the program's own folder, which the program is started in: it reads a path as UTF-8,
                // and Windows hands it one in the PC's own letters. A folder with a Greek name would not be found.
                foreach (string word in new[] { "-m", "..\\" + Model, "--host", "127.0.0.1", "--port", port.ToString(), "--inference-path", Speech.Path, "-l", "auto", "-t", threads.ToString(), "-ng" })
                    info.ArgumentList.Add(word);
                log = new StreamWriter(new FileStream(Place.Ready(logFile), FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                written = 0;
                var p = new Process { StartInfo = info };
                p.OutputDataReceived += (s, e) => Write(e.Data);
                p.ErrorDataReceived += (s, e) => Write(e.Data);
                p.Start();
                // It ends with this program, even if that crashes.
                job = Native.KillOnCloseJob(p.Handle, out int loose);
                process = p;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is SocketException || e is InvalidOperationException)
            {
                Close();
                return Lang.T("Could not start the speech program:") + " " + e.Message;
            }
        }
    }

    // The log starts anew with the program, and does not grow past a megabyte.
    void Write(string line)
    {
        if (line == null) return;
        lock (gate)
        {
            if (log == null || written > 1024 * 1024) return;
            written += line.Length + 2;
            try { log.WriteLine(line); } catch (Exception e) when (e is IOException || e is ObjectDisposedException) { }
        }
    }

    // Its address once it answers, starting it for that. Null when it does not within wait ms. On a worker thread.
    public string Ready(int wait)
    {
        if (Start() != null) return null;
        string at = "http://127.0.0.1:" + port;
        for (long end = Environment.TickCount64 + wait; Environment.TickCount64 < end && Running; Thread.Sleep(100))
        {
            try { if (Server.Send(at, "", "GET", "/health", null, 1500).Contains("ok")) return at; }
            catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException) { }      // it still loads its model
        }
        return null;
    }

    // At each look of the tray's timer: nobody has talked for a while, and its memory is given back.
    public void Rest() { if (Running && Environment.TickCount64 - Interlocked.Read(ref used) > Idle) Stop(); }

    public void Stop() { lock (gate) Close(); }

    void Close()
    {
        Process p = process;
        process = null;
        if (p != null)
        {
            // It keeps nothing that would be lost.
            try { if (!p.HasExited) p.Kill(); p.WaitForExit(3000); } catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
        if (job != IntPtr.Zero) { Native.CloseHandle(job); job = IntPtr.Zero; }
        if (log != null) { try { log.Dispose(); } catch (IOException) { } log = null; }
    }
}
