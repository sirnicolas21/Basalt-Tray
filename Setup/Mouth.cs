using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// This PC's own voice: Kokoro, said by sherpa-onnx's program as its project publishes it for Windows. Like the speech program
// that listens, nothing of it is installed in Windows: the tray downloads both into its folder "voice" and starts the program
// from there, without a window and on the processor, once for each piece that is to be said. The program is the newest one
// that the project has, and is renewed with Basalt. What it is started with is all that the tray knows of it, so a newer one
// is tried once with the voice before it takes the place of one that works.
sealed class Mouth
{
    public static string Hub = "https://api.github.com/repos/k2-fsa/sherpa-onnx";
    public const string Model = "kokoro-multi-lang-v1_0.tar.bz2";
    const string Exe = "sherpa-onnx-offline-tts.exe";
    static readonly string[] ModelFiles = { "model.onnx", "voices.bin", "tokens.txt", "lexicon-us-en.txt", "lexicon-gb-en.txt" };
    const int Idle = 10 * 60 * 1000;        // ms without a word, and its word list is given back
    const int Ahead = 2;                    // pieces that are made or in the making while one is played
    const string Numbered = @"^v[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z";       // a release of the program is named like a version

    // The voices that speak English, in the order in which the model numbers them from 0. The first letter is the accent,
    // American or British, the second a woman's or a man's voice.
    public static readonly string[] Voices = { "af_alloy", "af_aoede", "af_bella", "af_heart", "af_jessica", "af_kore", "af_nicole", "af_nova", "af_river", "af_sarah", "af_sky",
        "am_adam", "am_echo", "am_eric", "am_fenrir", "am_liam", "am_michael", "am_onyx", "am_puck", "am_santa", "bf_alice", "bf_emma", "bf_isabella", "bf_lily",
        "bm_daniel", "bm_fable", "bm_george", "bm_lewis" };
    public const string First = "af_bella";

    sealed class Found { public string Tag; public Dictionary<string, object> Asset; }
    sealed class Piece { public byte[] Sound; public int Rate; public bool Done; public string Text; public List<Wording.Beat> Beats; }
    // A piece of what it says, as it begins to sound: its text in sentences, how long its sound is, and when each word comes.
    // At: when it began, as Environment.TickCount64 counts.
    public sealed class Heard { public string Text; public int Ms; public long At; public List<Wording.Beat> Beats; }

    readonly string folder, logFile;
    readonly Settings settings;
    readonly object gate = new object();
    readonly object fetching = new object();                    // one download at a time
    readonly Queue<string> waiting = new Queue<string>();       // what is to be said, in sentences
    readonly Queue<Piece> made = new Queue<Piece>();            // what is made of it, in the order in which it is played
    readonly List<Process> running = new List<Process>();
    Dictionary<string, string> words;       // the model's word list, each word with its sounds
    string wordsOf;                         // the file that it was read from
    int round;                              // counts up when it is cut off: what belongs to an older one is dropped
    int pieces;                             // made in this round
    int files;
    int makers;                             // threads that make sound now
    bool playing;
    bool hushed;                            // cut off, and nothing to say since: what still ends of the old round is silence already
    bool dead;                              // no sound came out: silent until it is cut off, which a new question does
    bool swapping;                          // the program or the voice is being replaced: nothing is started from there meanwhile
    bool trying;                            // the page's test speaks, and nothing else does meanwhile
    bool told;                              // the user was told why it does not speak, and it has not spoken since
    long used;
    volatile Job renewal;                   // the job that looks for a newer program, while it does

    // It begins to speak, or ends. On any thread.
    public event Action Changed = () => { };
    // Why an answer is not read aloud, for the user: once, until it speaks again. On any thread.
    public Action<string> Wrong = t => { };
    // Something that it was given is not said: no sound comes out, or it is busy with its test or its update. Each time.
    public Action Unsaid = () => { };
    // A piece of an answer begins to sound. On the thread that plays it.
    public Action<Heard> Saying = h => { };
    // A mistake of the tray's own while it speaks, which must not end the tray. On any thread.
    public Action<Exception> Fault = e => { };
    // What plays a sound: the PC's loudspeakers. A test gives another one, and no sound comes out.
    public Func<byte[], int, string, Func<bool>, string> Player = global::Sound.Play;

    // data: where the tray keeps what changes, which is the Basalt folder unless that is under Program Files.
    public Mouth(string data, Settings settings)
    {
        folder = Path.Combine(data, "voice");
        logFile = Place.Log(data, "speak.log");
        this.settings = settings;
    }

    string Home { get { return Path.Combine(folder, "sherpa"); } }
    string Kokoro { get { return Path.Combine(folder, "kokoro"); } }
    string Program { get { return Path.Combine(Home, Exe); } }
    string SkipFile { get { return Path.Combine(folder, "sherpa-skip.txt"); } }
    bool Whole { get { return ModelFiles.All(f => File.Exists(Path.Combine(Kokoro, f))); } }
    public bool Installed { get { return File.Exists(Program) && Whole; } }
    // Which release of the program is here. Empty: none, or it does not say.
    public string Version { get { return Line(Path.Combine(Home, "version.txt")); } }
    public bool Speaking { get { lock (gate) return !hushed && (makers > 0 || playing); } }

    static string Line(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : ""; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
    }

    // ---- download ----

    // Asks, then downloads what is missing, both from the project's releases on GitHub and each checked against the SHA-256
    // that GitHub publishes for it.
    public Outcome Install(Job job)
    {
        string ready = Lang.T("The voice is ready. Answers to what you ask by voice are read aloud.");
        try
        {
            lock (fetching)
            {
                if (Installed) return new Outcome { Message = ready };
                Found program = File.Exists(Program) ? null : Newest();
                if (program == null && !File.Exists(Program)) return new Outcome { Error = Lang.T("GitHub has no voice program for Windows just now.") };
                Dictionary<string, object> model = Whole ? null : Web.Asset(Web.GetJson(Hub + "/releases/tags/tts-models"), n => n == Model);
                if (model == null && !Whole) return new Outcome { Error = Lang.T("GitHub has no voice model just now.") };
                job.Check();
                long size = (program == null ? 0 : Web.Size(program.Asset)) + (model == null ? 0 : Web.Size(model));
                if (!job.Confirm(Lang.T("A voice needs a program and its model in {0}.\n\nDownload them now? It is {1} MB: sherpa-onnx and the voice model Kokoro, both from GitHub.\n\nNothing is installed in Windows. The program runs from that folder, on the processor, only while something is read aloud.",
                    folder, (size + 524288) / 1048576))) return new Outcome { Declined = true };
                // The voice first: the program is tried with it before it is kept.
                if (model != null) FetchModel(job, model);
                if (program != null) Fetch(job, program);
                return new Outcome { Message = ready };
            }
        }
        catch (HttpRequestException e) { return new Outcome { Error = Lang.T("Getting the voice failed.") + " " + e.Message }; }
        catch (System.Text.Json.JsonException e) { return new Outcome { Error = Lang.T("Getting the voice failed.") + " " + e.Message }; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { return new Outcome { Error = e.Message }; }
    }

    // A newer program, when the project has one: fetched without a question, as Basalt's own updates are. The model stays.
    // Only where the voice was set up; a program that was lost on the way is fetched again. Nobody asked for this, so nothing
    // that goes wrong in it leaves it: it is written down, and the program that is here stays.
    public void Renew(Job job)
    {
        if (!Whole || !Monitor.TryEnter(fetching)) return;      // or someone installs it just now
        try
        {
            renewal = job;
            string here = File.Exists(Program) ? Version : null;
            Found f = Newest();
            if (f == null || f.Tag == here) return;
            if (here != null && Regex.IsMatch(here, Numbered) && new Version(f.Tag.Substring(1)) <= new Version(here.Substring(1))) return;
            Fetch(job, f);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log("The voice program was not renewed: " + e.Message); }
        finally { renewal = null; Monitor.Exit(fetching); }
    }

    // The project publishes its models as releases too. Those of the program are named like versions: the newest of them that
    // has the files for Windows, and that did not fail here before.
    Found Newest()
    {
        // The tags come by their names, a hundred at a time, so the newest need not be among the first.
        var named = new List<string>();
        for (int page = 1; page <= 5; page++)
        {
            var some = (Json.Read(Web.GetText(Hub + "/tags?per_page=100&page=" + page)) as List<object> ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            named.AddRange(some.Select(t => Web.Value(t, "name") as string).Where(t => t != null && Regex.IsMatch(t, Numbered)));
            if (some.Count < 100) break;
        }
        string skip = Line(SkipFile);
        foreach (string tag in named.Distinct().Where(t => t != skip).OrderByDescending(t => new Version(t.Substring(1))).Take(3))
        {
            try
            {
                Dictionary<string, object> asset = Web.Asset(Web.GetJson(Hub + "/releases/tags/" + tag), n => n == "sherpa-onnx-" + tag + "-win-x64-shared-mt-release.tar.bz2");
                if (asset != null) return new Found { Tag = tag, Asset = asset };
            }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }      // a tag without a release
        }
        return null;
    }

    void Fetch(Job job, Found f)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "sherpa.tar.bz2"), fresh = Path.Combine(folder, "sherpa.new");
        try
        {
            job.Progress(Lang.T("Downloading the voice program"));
            Web.Fetch(f.Asset, file, job, percent => job.Progress(Lang.T("Downloading the voice program {0}%", percent)));
            Empty(fresh);
            // Of all that the archive holds, the program that speaks is kept, and the libraries that lie beside it, if it has any.
            Tools.Untar(file, fresh, 2, new[] { "*/bin/" + Exe }, job);
            Tools.Untar(file, fresh, 2, new[] { "*/bin/onnxruntime*.dll" }, job, false);
            if (!File.Exists(Path.Combine(fresh, Exe))) throw new IOException(Lang.T("The voice program was not in the download."));
            // A newer one may want to be started another way. One that does not speak with this voice is not kept, and not
            // fetched a second time.
            if (Whole && !Works(fresh))
            {
                try { File.WriteAllText(SkipFile, f.Tag); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                throw new IOException(Lang.T("The voice program {0} does not speak on this PC, so it was not installed.", f.Tag));
            }
            File.WriteAllText(Path.Combine(fresh, "version.txt"), f.Tag);
            Swap(fresh, Home);
            job.Log("The voice program " + f.Tag + " is in " + Home);
            Log("The voice program " + f.Tag + " is in use.");
        }
        finally { Gone(file); Gone(fresh); }
    }

    void FetchModel(Job job, Dictionary<string, object> asset)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "kokoro.tar.bz2"), fresh = Path.Combine(folder, "kokoro.new");
        bool keep = false;
        try
        {
            // What a cancelled unpacking left is not downloaded again.
            string digest = Web.Value(asset, "digest") as string ?? "";
            if (!(File.Exists(file) && digest.StartsWith("sha256:") && Web.Sha256(file, job, n => { }) == digest.Substring(7).ToLowerInvariant()))
            {
                job.Progress(Lang.T("Downloading the voice"));
                Web.Fetch(asset, file, job, percent => job.Progress(Lang.T("Downloading the voice {0}%", percent)));
            }
            Empty(fresh);
            job.Progress(Lang.T("Unpacking the voice"));
            try { Tools.Untar(file, fresh, 1, ModelFiles.Select(f => "*/" + f).ToArray(), job); }
            catch (OperationCanceledException) { keep = true; throw; }
            if (!ModelFiles.All(f => File.Exists(Path.Combine(fresh, f)))) throw new IOException(Lang.T("The voice was not whole in the download."));
            Swap(fresh, Kokoro);
            job.Log("The voice " + Model + " is in " + Kokoro);
        }
        finally { if (!keep) Gone(file); Gone(fresh); }
    }

    static void Empty(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
    }

    // A file or a folder that is no longer needed. One that cannot go now goes the next time.
    static void Gone(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); else if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    // A folder under another name. A scanner may still have a new file open, so it is tried for a few seconds.
    static void Move(string from, string to)
    {
        for (int tries = 0; ; tries++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && tries < 20) { Thread.Sleep(150); }
        }
    }

    // It becomes the folder only when all of it is there, and the one that was there is gone only when the new one is in its
    // place: if that fails, the old one is back.
    void Swap(string fresh, string home)
    {
        lock (gate) swapping = true;        // nothing is started from there meanwhile
        try
        {
            Hush();
            for (int tries = 0; tries < 60; tries++) { lock (gate) if (running.Count == 0) break; Thread.Sleep(50); }
            lock (gate) { words = null; wordsOf = null; }
            string old = home + ".old";
            Gone(old);
            bool was = Directory.Exists(home);
            if (was) Move(home, old);
            try { Move(fresh, home); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (was) try { Move(old, home); } catch (Exception again) when (again is IOException || again is UnauthorizedAccessException) { }
                throw;
            }
            Gone(old);
        }
        finally { lock (gate) swapping = false; }
    }

    // Whether a program that was just unpacked says a word with the voice that is here.
    bool Works(string fresh)
    {
        try
        {
            string said;
            byte[] file = Run(Path.Combine(fresh, Exe), "lexicon-us-en.txt", null, First, "Hello.", -1, out said);
            int rate;
            byte[] sound = file == null ? null : global::Sound.Wave(file, out rate);
            if (sound != null && sound.Length > 0) return true;
            Log("The new voice program did not speak:" + Environment.NewLine + said);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is InvalidOperationException) { Log("The new voice program did not start: " + e.Message); }
        return false;
    }

    // ---- speaking ----

    // Says a piece of text after what waits already, and comes back at once. Sentences, as Wording.Flow gives them.
    public void Say(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !Installed) return;
        bool first;
        lock (gate)
        {
            if (swapping || trying || dead) { first = false; goto refused; }
            first = hushed || makers == 0 && !playing;
            hushed = false;
            waiting.Enqueue(text);
            Staff();
        }
        if (first) Changed();
        return;
        refused: Unsaid();
    }

    // Puts makers to work while there is something to say and room ahead of what is played. Two at a time: the second
    // sentence is made while the first one still is, so that no pause follows a first one that is short. With the lock held.
    void Staff()
    {
        // What is in the making has its place among what is played already, so that counts as made.
        for (int more = Math.Min(2 - makers, Math.Min(waiting.Count, Ahead - made.Count)); more > 0; more--)
        {
            makers++;
            ThreadPool.QueueUserWorkItem(_ => Make());
        }
    }

    // Silent at once, and what waited is forgotten.
    public void Hush()
    {
        Process[] all;
        bool was;
        lock (gate)
        {
            was = !hushed && (makers > 0 || playing);
            round++;
            pieces = 0;
            hushed = true;
            dead = false;
            waiting.Clear();
            made.Clear();
            all = running.ToArray();
            Monitor.PulseAll(gate);
        }
        foreach (Process p in all) End(p);
        if (was) Changed();
    }

    static void End(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
    }

    // Says one text and comes back when it is said. Null: it was said, or cut off; else why it could not, for the user. On a
    // worker thread. Nothing else is said meanwhile.
    public string Try(string text)
    {
        if (!Installed) return Lang.T("The voice is not set up on this PC.");
        lock (gate)
        {
            if (swapping || trying) return Lang.T("Another job is running. Try again when it is done.");
            trying = true;
        }
        try
        {
            Hush();
            int mine;
            lock (gate) mine = round;
            string wrong;
            Piece p = new Piece();
            if (!Sound(text, mine, p, out wrong))
            {
                lock (gate) if (mine != round) return null;
                return wrong ?? Lang.T("There is nothing in it that the voice can say.");
            }
            return Player(p.Sound, p.Rate, settings.VoiceOut, () => mine != Volatile.Read(ref round));
        }
        catch (Exception e)
        {
            Fault(e);
            return e.Message;
        }
        finally { lock (gate) trying = false; }
    }

    // Makes the sound of what waits, in the order in which it is to be heard, and not far ahead of what is being played:
    // it may be cut off at any moment.
    void Make()
    {
        for (; ; )
        {
            string text;
            int mine;
            Piece piece = new Piece();
            lock (gate)
            {
                if (waiting.Count == 0 || made.Count >= Ahead) { makers--; break; }
                // The first sentence alone, so that the voice begins soon. Then more at a time, which the program needs fewer
                // starts for: each start reads the whole model.
                int most = pieces == 0 ? 0 : pieces == 1 ? 140 : 300;
                var some = new StringBuilder(waiting.Dequeue());
                // Each on a line of its own: a line of a list or a heading has nothing else that ends it.
                while (waiting.Count > 0 && some.Length + waiting.Peek().Length < most) some.Append('\n').Append(waiting.Dequeue());
                text = some.ToString();
                mine = round;
                pieces++;
                // Its place among what is played is kept from now on, whichever maker is done first.
                made.Enqueue(piece);
                if (!playing) { playing = true; ThreadPool.QueueUserWorkItem(_ => Play()); }
            }
            string wrong = null;
            // This is a thread of its own: a mistake here would end the tray, and Basalt with it in the middle of an answer.
            try { Sound(text, mine, piece, out wrong); }
            catch (Exception e) { Fault(e); }
            finally { lock (gate) { piece.Done = true; Monitor.PulseAll(gate); } }
            if (wrong != null) Tell(wrong);
        }
        Changed();
    }

    void Play()
    {
        for (; ; )
        {
            Piece p;
            int mine;
            lock (gate)
            {
                while (made.Count > 0 && !made.Peek().Done) Monitor.Wait(gate, 250);
                if (made.Count == 0) { playing = false; break; }
                p = made.Dequeue();
                mine = round;
                Staff();
            }
            if (p.Sound == null) continue;      // nothing in it to say, or the program failed
            string why;
            try
            {
                var heard = new Heard { Text = p.Text, Ms = (int)(p.Sound.Length * 500L / Math.Max(1, p.Rate)), At = Environment.TickCount64, Beats = p.Beats };
                bool begun = false;
                Saying(heard);
                why = Player(p.Sound, p.Rate, settings.VoiceOut, () =>
                {
                    // It asks for the first time when the output is open and has the sound, which takes a moment: only now it sounds.
                    if (!begun) { begun = true; Volatile.Write(ref heard.At, Environment.TickCount64); }
                    return mine != Volatile.Read(ref round);
                });
            }
            catch (Exception e) { Fault(e); why = e.Message; }
            if (why == null) { lock (gate) told = false; continue; }
            // Where no sound comes out, the rest of the answer is not made for nobody.
            Hush();
            lock (gate) dead = true;
            Log("No sound came out: " + why);
            Tell(why);
            Unsaid();
        }
        Changed();
    }

    void Tell(string why)
    {
        lock (gate) { if (told) return; told = true; }
        Wrong(why);
    }

    // The model's word list, read once and kept while the voice is in use.
    Dictionary<string, string> Words(string file)
    {
        lock (gate) { used = Environment.TickCount64; if (words != null && wordsOf == file) return words; }
        var all = new Dictionary<string, string>(200000);
        foreach (string line in File.ReadLines(Path.Combine(Kokoro, file)))
        {
            int at = line.IndexOf(' ');
            if (at > 0) all.TryAdd(line.Substring(0, at), line.Substring(at + 1).Trim());
        }
        lock (gate) { words = all; wordsOf = file; }
        return all;
    }

    // At each look of the tray's timer: nothing was said for a while, and the memory of the word list is given back.
    public void Rest()
    {
        lock (gate) { if (words != null && makers == 0 && !playing && Environment.TickCount64 - used > Idle) { words = null; wordsOf = null; } }
    }

    // The sound of a text, into the piece. False: there is nothing in it to say, it was cut off meanwhile, or the program
    // failed, and then wrong says so for the user.
    bool Sound(string text, int mine, Piece into, out string wrong)
    {
        wrong = null;
        string say = Wording.Plain(text);
        if (say.Length == 0) return false;
        string voice = Array.IndexOf(Voices, settings.VoiceVoice) < 0 ? First : settings.VoiceVoice, list = voice[0] == 'b' ? "lexicon-gb-en.txt" : "lexicon-us-en.txt";
        try
        {
            Dictionary<string, string> known = Words(list);
            string lacking = Wording.Lacking(say, w => known.TryGetValue(w, out string sounds) ? sounds : null), said;
            byte[] file = Run(Program, list, lacking, voice, say, mine, out said);
            lock (gate) if (mine != round) return false;
            int rate = 0;
            byte[] sound = file == null ? null : global::Sound.Wave(file, out rate);
            if (sound != null && sound.Length > 0)
            {
                into.Text = text;
                into.Beats = Wording.Beats(text, (int)(sound.Length * 500L / Math.Max(1, rate)), global::Sound.Pauses(sound, rate));
                into.Rate = rate;
                into.Sound = sound;
                return true;
            }
            wrong = Lang.T("The voice program could not say it. Details are in logs\\speak.log.");
            Log("The voice program could not say: " + say + Environment.NewLine + said);
            return false;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
        {
            lock (gate) if (mine != round) return false;
            wrong = Lang.T("The voice program could not be started:") + " " + e.Message;
            Log(e.ToString());
            return false;
        }
    }

    // Starts a program for one text and waits for it. lacking: the words that its list lacks, each with its sounds. mine: the
    // round that it belongs to, and it is ended when that is cut off; -1: a trial of a program that is not in use yet.
    // The WAV file that it wrote, or null, and then said is what it said of itself.
    byte[] Run(string program, string list, string lacking, string voice, string say, int mine, out string said)
    {
        said = "";
        string name = Interlocked.Increment(ref files).ToString(), room = Path.Combine(Kokoro, "say");
        string wav = Path.Combine(room, name + ".wav"), own = Path.Combine(room, name + ".txt");
        var heard = new StringBuilder();
        Process p = null;
        IntPtr job = IntPtr.Zero;
        bool tracked = false;
        try
        {
            Directory.CreateDirectory(room);
            bool more = !string.IsNullOrEmpty(lacking);
            if (more) File.WriteAllText(own, lacking, new UTF8Encoding(false));
            // All by their places from the model's folder, which the program is started in, and the text in plain letters: the
            // program reads what it is started with in the PC's own letters, and a folder with a Greek name would not be found.
            var info = new ProcessStartInfo(program)
            {
                WorkingDirectory = Kokoro, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            // A quarter of what Windows counts: it is done sooner than it is said with that, and Basalt keeps its cores.
            int threads = Math.Max(2, Math.Min(8, Environment.ProcessorCount / 4));
            double speed = Math.Max(60, Math.Min(160, settings.VoicePace)) / 100.0;
            foreach (string word in new[] { "--kokoro-model=model.onnx", "--kokoro-voices=voices.bin", "--kokoro-tokens=tokens.txt",
                "--kokoro-lexicon=" + list + (more ? ",say/" + name + ".txt" : ""), "--num-threads=" + threads, "--sid=" + Array.IndexOf(Voices, voice),
                "--speed=" + speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), "--output-filename=say/" + name + ".wav", say })
                info.ArgumentList.Add(word);
            p = new Process { StartInfo = info };
            p.OutputDataReceived += (s, e) => { };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (heard) if (heard.Length < 20000) heard.AppendLine(e.Data); };
            lock (gate) if (mine >= 0 && (mine != round || swapping)) return null;
            // Not with the lock held: a scanner can take its time with a program that it sees for the first time.
            p.Start();
            // It ends with this program, even if that crashes.
            job = Native.KillOnCloseJob(p.Handle, out int loose);
            bool late;
            lock (gate)
            {
                late = mine >= 0 && (mine != round || swapping);
                if (!late && mine >= 0) { running.Add(p); tracked = true; }
            }
            if (late) { End(p); p.WaitForExit(); return null; }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (!p.WaitForExit(90000)) End(p);
            p.WaitForExit();
            lock (heard) said = "exit " + p.ExitCode + Environment.NewLine + heard;
            return p.ExitCode == 0 && File.Exists(wav) ? File.ReadAllBytes(wav) : null;
        }
        finally
        {
            if (tracked) lock (gate) running.Remove(p);
            if (p != null) p.Dispose();
            if (job != IntPtr.Zero) Native.CloseHandle(job);
            Gone(wav);
            Gone(own);
        }
    }

    // speak.log: what went wrong with the voice, the newest last.
    void Log(string text)
    {
        try
        {
            string file = Place.Ready(logFile);
            var old = new FileInfo(file);
            if (old.Exists && old.Length > 256 * 1024) old.Delete();
            File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + text + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    // The tray ends.
    public void Stop()
    {
        Job j = renewal;
        if (j != null) j.Cancelled = true;
        Hush();
    }
}
