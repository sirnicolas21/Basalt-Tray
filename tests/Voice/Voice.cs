using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net.Http; using System.Text; using System.Threading;
// Voice input, without a microphone: a recording that is made here goes to a stand-in for a speech server, and this PC's own speech
// program is downloaded from a stand-in for GitHub and Hugging Face, started, asked and ended. test <folder> <downloads> <speech server>
static class T
{
    static int bad; static string B, P;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string Get(string url) { using (var c = new HttpClient()) return c.GetStringAsync(url).Result; }
    static Dictionary<string, object> Seen() { return Json.Object(Get(P + "/seen")); }
    static void Mode(string m, string say = "what was said") { Get(P + "/set?mode=" + m + "&say=" + Uri.EscapeDataString(say)); }

    static void Pump(int ms)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    // A picture of the page, for whoever looks at how it is laid out: only when TKSHOT names a folder.
    static void Shot(System.Windows.FrameworkElement of, string name)
    {
        string to = Environment.GetEnvironmentVariable("TKSHOT"); if (string.IsNullOrEmpty(to)) return;
        Pump(200); Directory.CreateDirectory(to);
        using (var b = Wpf.Picture(System.Windows.Window.GetWindow(of).Content as System.Windows.FrameworkElement, 1)) b.Save(Path.Combine(to, name + "-" + (Lang.T("Voice") == "Voice" ? "en" : "el") + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    [STAThread] static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string data = Path.Combine(a[0], "data") + "\\"; B = a[1]; P = a[2];
        Directory.CreateDirectory(data);
        Ear.Releases = B + "/whisper/releases"; ModelPack.Host = B + "/hf/";
        Lang.Use("en");

        // ---- a recording ----
        byte[] wav = Mic.Wav(new byte[Mic.Rate * 2 * 3]);
        Check("a recording is a WAV file of one channel, 16000 samples a second, 16 bits each", Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && Encoding.ASCII.GetString(wav, 8, 8) == "WAVEfmt " && BitConverter.ToInt32(wav, 4) == wav.Length - 8
            && BitConverter.ToInt16(wav, 20) == 1 && BitConverter.ToInt16(wav, 22) == 1 && BitConverter.ToInt32(wav, 24) == 16000 && BitConverter.ToInt32(wav, 28) == 32000 && BitConverter.ToInt16(wav, 34) == 16 && BitConverter.ToInt32(wav, 40) == wav.Length - 44);
        var noise = new Random(3); Func<double, Func<int, bool>, byte[]> sound = (loud, when) => { var b = new byte[Mic.Rate * 2 * 3]; for (int i = 0; i < b.Length; i += 2) { short v = (short)((noise.NextDouble() * 2 - 1) * (when(i / 2) ? loud : 40)); b[i] = (byte)v; b[i + 1] = (byte)(v >> 8); } return b; };
        int still = Mic.Spoken(new byte[Mic.Rate * 2 * 3]), hiss = Mic.Spoken(sound(600, i => true)), hum = Mic.Spoken(sound(6000, i => true)), talk = Mic.Spoken(sound(4000, i => i > 16000 && i < 40000 && i / 3200 % 2 == 0)), low = Mic.Spoken(sound(300, i => i > 16000 && i < 40000));
        Check("silence, and noise that is even however loud, are nobody speaking: a model would write words for them that nobody said", still == 0 && hiss == 0 && hum == 0, still + " " + hiss + " " + hum);
        Check("        sound that stands out from the rest is someone speaking, also a quiet voice", talk >= 600 && talk <= 900 && low >= 1300, talk + " " + low);
        Check("what a model writes where nobody spoke is no words, and brackets that someone said stay", Speech.Words("{\"text\":\" [BLANK_AUDIO]\\n\"}") == "" && Speech.Words("{\"text\":\"(silence)\"}") == "" && Speech.Words("{}") == ""
            && Speech.Words("{\"text\":\" Open the\\n calendar (the red one). \"}") == "Open the calendar (the red one).");

        // ---- a speech server ----
        Mode("ok", "Άνοιξε το ημερολόγιο.");
        string heard = Speech.Hear(P, "speech-key", wav, 3, "auto", 5000); var s = Seen(); var f = (Dictionary<string, object>)s["fields"];
        Check("a speech server is sent the recording with its key, and gives the words", heard == "Άνοιξε το ημερολόγιο." && Convert.ToInt32(f["file"]) == wav.Length && (string)s["riff"] == "RIFF" && Convert.ToInt32(s["rate"]) == 16000
            && (string)s["auth"] == "Bearer speech-key" && (string)s["path"] == "/v1/audio/transcriptions", heard + " " + s["path"] + " " + f["file"]);
        Check("        a short one with the word that makes whisper.cpp faster, and no language where that is to be heard", f.ContainsKey("audio_ctx") && !f.ContainsKey("language") && (string)f["response_format"] == "json", string.Join(" ", f.Keys));
        Speech.Hear(P, "speech-key", wav, 40, "el", 5000); f = (Dictionary<string, object>)Seen()["fields"];
        Check("        a long one without it, and a language that is known goes with it", !f.ContainsKey("audio_ctx") && (string)f["language"] == "el", string.Join(" ", f.Keys));
        Func<int> sent = () => Convert.ToInt32(Seen()["count"]); int before = sent();
        Get(P + "/set?lang=greek"); Mode("ok", "Test, test."); string two = Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "", "en"); f = (Dictionary<string, object>)Seen()["fields"];
        Check("of two languages the model finds out which one is spoken, and one of them is taken as it was heard", two == "Test, test." && sent() == before + 1 && !f.ContainsKey("language") && (string)f["response_format"] == "verbose_json"
            && (string)f["no_language_probabilities"] == "true", sent() - before + " " + string.Join(" ", f.Keys));
        Get(P + "/set?lang=en"); before = sent(); Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "", "en");
        Check("        also from a server that names it by its code", sent() == before + 1, sent() - before);
        Get(P + "/set?lang=finnish"); before = sent(); two = Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "", "en"); f = (Dictionary<string, object>)Seen()["fields"];
        Check("        what is taken for a third language is written down again, as the usual one", two == "Test, test." && sent() == before + 2 && (string)f["language"] == "el" && (string)f["response_format"] == "json", sent() - before + " " + string.Join(" ", f.Keys));
        before = sent(); Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "", "el"); f = (Dictionary<string, object>)Seen()["fields"];
        Check("        a second language that is the usual one is none: it is sent once, as that one", sent() == before + 1 && (string)f["language"] == "el" && (string)f["response_format"] == "json", sent() - before);
        Get(P + "/set?lang="); before = sent(); two = Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "", "en");
        Check("        a server that does not say which language it heard is taken at its word", two == "Test, test." && sent() == before + 1, sent() - before);
        Mode("old"); Check("one that listens where whisper.cpp does by itself is found there", Speech.Hear(P, "speech-key", wav, 3, "auto", 5000) == "what was said" && (string)Seen()["path"] == "/inference");
        Mode("noise"); Check("a recording of noise gives no words", Speech.Hear(P, "speech-key", wav, 3, "auto", 5000) == "");
        Mode("ok"); Check("a server that takes speech is one for voice", Speech.Cannot(P, "speech-key") == null);
        Check("        with a wrong key it may not, and that is said", Speech.Cannot(P, "wrong") == Lang.T("The speech server does not accept the key."), Speech.Cannot(P, "wrong"));
        Mode("basalt"); Check("Basalt takes no speech, and that is said", Speech.Cannot(P, "speech-key") == Lang.T("That server does not take speech. Basalt itself cannot: it needs a speech server."), Speech.Cannot(P, "speech-key"));
        Mode("err500"); Check("an error of the server is said with its number", Speech.Cannot(P, "speech-key") == Lang.T("The speech server answered {0}.", 500), Speech.Cannot(P, "speech-key"));
        Mode("nojson"); Check("an answer that cannot be read", Speech.Cannot(P, "speech-key") == Lang.T("The speech server's answer could not be read."), Speech.Cannot(P, "speech-key"));
        Mode("slow"); string late = null; try { Speech.Hear(P, "speech-key", wav, 3, "auto", 1000); } catch (TimeoutException e) { late = Speech.Why(e); }
        Check("one that takes too long is not waited for", late == Lang.T("The speech server took too long."), late);
        Check("nothing at the address", Speech.Cannot("http://127.0.0.1:9", "") == Lang.T("The speech server does not answer."), Speech.Cannot("http://127.0.0.1:9", ""));
        Mode("ok");

        // ---- this PC's own speech program ----
        var settings = new Settings(data); var ear = new Ear(data, settings);
        var questions = new List<string>(); bool yes = false; string voice = Path.Combine(data, "voice"), home = Path.Combine(voice, "whisper");
        Func<Job> job = () => new Job(Place.Log(data, "update.log")) { Confirm = q => { questions.Add(q); return yes; } };
        Check("without a speech program there is nothing to start", !ear.Installed && ear.Start() == Lang.T("Voice input is not set up on this PC.") && ear.Ready(300) == null);
        Outcome o = ear.Install(job());
        Check("it asks before it downloads, with the size, and a no leaves the folder as it was", o.Declined && questions.Count == 1 && questions[0].Contains("It is 12 MB") && questions[0].Contains("whisper.cpp") && !Directory.Exists(home), questions.FirstOrDefault());
        Get(B + "/set?speech=lie"); yes = true; o = ear.Install(job());
        Check("a program that does not match its checksum is not kept", o.Error != null && !ear.Installed && !Directory.Exists(home), o.Error);
        Get(B + "/set?speech=none"); o = ear.Install(job());
        Check("no release has the program for Windows: that is said", o.Error == Lang.T("GitHub has no speech program for Windows just now."), o.Error);
        Get(B + "/set?speech=ok"); o = ear.Install(job());
        Check("with a yes the program and the model come, each checked", o.Error == null && o.Message == Lang.T("Voice input is ready. Hold a bot's shortcut, speak, and let go.") && ear.Installed && File.Exists(Path.Combine(voice, Ear.Model)) && File.Exists(Path.Combine(voice, Ear.Model + ".sha256")), o.Error ?? o.Message);
        string[] kept = Directory.Exists(home) ? Directory.GetFiles(home).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray() : new string[0];
        Check("        of the archive, the server and its libraries are kept, with the release's name, and nothing else is left", string.Join(" ", kept) == "ggml-cpu-x64.dll ggml.dll version.txt whisper-server.exe whisper.dll" && File.ReadAllText(Path.Combine(home, "version.txt")) == "b100"
            && Directory.GetFileSystemEntries(voice).Length == 3, string.Join(" ", kept) + " | " + string.Join(" ", Directory.GetFileSystemEntries(voice).Select(Path.GetFileName)));
        int asked = questions.Count; o = ear.Install(job());
        Check("once it is here, nothing is asked or downloaded again", o.Error == null && questions.Count == asked);

        string at = ear.Ready(15000);
        Check("it is started when someone talks, for this PC alone, and answers", at != null && at.StartsWith("http://127.0.0.1:") && ear.Running, at);
        string words = at == null ? null : Speech.Hear(at, "", wav, 3, "auto", 5000);
        Check("        a recording comes back from it as words", words == "heard by the stand-in", words);
        string log = ""; using (var r = new StreamReader(new FileStream(Place.Log(data, "voice.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) log = r.ReadToEnd();
        Check("        it runs on the processor, with its model named from its own folder so that a folder with Greek letters does no harm, and what it writes is in logs\\voice.log", log.Contains(" -ng") && log.Contains("-m ..\\" + Ear.Model) && log.Contains("--host 127.0.0.1") && log.Contains("--inference-path /v1/audio/transcriptions"), log);
        ear.Stop();
        Check("        and it is ended, with nothing left at its address", !ear.Running && at != null && Speech.Cannot(at, "") == Lang.T("The speech server does not answer."));
        string again = ear.Ready(15000);
        Check("the next time it is started anew", again != null && ear.Running && Speech.Hear(again, "", wav, 3, "auto", 5000) == "heard by the stand-in", again);
        ear.Stop();

        // ---- a text as a voice can say it ----
        string kA = Wording.Plain("It uses 2.5 GB of 16 GB at 140 tok/s, 35% more, for $1,250 at 14:30 in 2027.");
        Check("figures and what stands behind them are written out for the voice, which says nothing but words", kA == "It uses two point five gigabytes of sixteen gigabytes at one hundred forty tokens per second, thirty five percent more, for one thousand two hundred fifty dollars at fourteen thirty in twenty twenty seven.", kA);
        string kB = Wording.Plain("**Steps:**\n1. Open the [settings](https://x.example/a)\n2. Click *Install*\n- See https://example.com/page");
        Check("        what marks a text up goes, a line is a sentence, and a link is only named", kB == "Steps. Open the settings. Click Install. See link.", kB);
        string kC = Wording.Plain("The \"fast\" one (RTX 5080) isn't in D:/work/a.txt — use getUserName() & co."), kD = Wording.Plain("1 GB, 1 token, the 3rd of 21, v0.12.1, -5 °C, 007, e.g. 3-5 items.");
        Check("        quotes and brackets go, and signs and names out of code are said as words", kC == "The fast one, RTX five thousand eighty, isn't in D: work slash a dot txt, use get User Name, and co.", kC);
        Check("        one of a thing, a place in a row, a version, a figure below zero, digits, a span", kD == "one gigabyte, one token, the third of twenty one, v zero point twelve point one, minus five degrees Celsius, zero zero seven, for example three to five items.", kD);
        Check("        a text in other letters than Latin ones is nothing that this voice can say", Wording.Plain("Καλημέρα, αυτό είναι ελληνικό κείμενο.") == "" && Wording.Plain("```") == "" && Wording.Plain(null) == "");
        var kWords = new Dictionary<string, string> { { "it", "ɪ t" }, { "make", "m ˈ A k" }, { "token", "t ˈ O k ə n" }, { "and", "æ n d" }, { "load", "l ˈ O d" }, { "query", "k w ˈ ɪ ɹ i" }, { "while", "w ˈ I l" },
            { "run", "ɹ ˈ ʌ n" }, { "on", "ɑ n" }, { "the", "ð i" }, { "with", "w ɪ ð" }, { "sear", "s ˈ ɪ ɹ" }, { "model", "m ˈ ɑ d ᵊ l" } };
        foreach (char c in "abcdefghijklmnopqrstuvwxyz") kWords[c.ToString()] = c.ToString().ToUpperInvariant();
        string kLack = Wording.Lacking("It makes tokens and loaded queries while running on the GPU with GPUs and searxng, the model's.", w => kWords.TryGetValue(w, out string snd) ? snd : null);
        Check("a word that the voice's list lacks is given to it: with its ending, by its letters, or in pieces that the list has",
            kLack == "makes m ˈ A k s\ntokens t ˈ O k ə n z\nloaded l ˈ O d ᵻ d\nqueries k w ˈ ɪ ɹ i z\nrunning ɹ ˈ ʌ n ɪ ŋ\ngpu ˈ G ˈ P ˈ U\ngpus ˈ G ˈ P ˈ U z\nsearxng s ˈ ɪ ɹ ˈ X ˈ N ˈ G\nmodel's m ˈ ɑ d ᵊ l z\n", kLack.Replace("\n", "|"));
        Func<string, string> plain = Wording.Plain;
        Check("a short form is written out only where it is one", plain("Is it safe? No. It took 100 ms. Then it stopped, see No. 5 w/o Ms. Smith.") == "Is it safe? No. It took one hundred milliseconds. Then it stopped, see number five without Miss Smith.",
            plain("Is it safe? No. It took 100 ms. Then it stopped, see No. 5 w/o Ms. Smith."));
        Check("        spans, a day, a sum, and figures that only stand beside each other in a name", plain("3–5 items, 2019-2024, 7 - 3 = 4 on 2026-12-31, gemma-2-9b, it was −5 °C.")
            == "three to five items, twenty nineteen to twenty twenty four, seven minus three equals four on December thirty first, twenty twenty six, gemma two nine b, it was minus five degrees Celsius.", plain("3–5 items, 2019-2024, 7 - 3 = 4 on 2026-12-31, gemma-2-9b, it was −5 °C."));
        Check("        money with what it is counted in, and a comma behind a figure stays a comma", plain("It costs $20, which is fine: $3.2 billion, $1 and 20 €. Set n to 10, k to 3.") == "It costs twenty dollars, which is fine: three point two billion dollars, one dollar and twenty euros. Set n to ten, k to three.",
            plain("It costs $20, which is fine: $3.2 billion, $1 and 20 €. Set n to 10, k to 3."));
        Check("        decades, comparisons and what is reckoned", plain("In the 1990s and the '80s: 3 * 4 = 12, 2^10, >100 items, a != b, C# and 1/2 cup.") == "In the nineteen nineties and the eighties: three times four equals twelve, two to the power of ten, more than one hundred items, a is not b, C sharp and one half cup.",
            plain("In the 1990s and the '80s: 3 * 4 = 12, 2^10, >100 items, a != b, C# and 1/2 cup."));
        Check("        letters that are said one by one, also where they read like a word", plain("The U.S. and the US use IT at 9 a.m. on macOS.") == "The qqqus and the qqqus use qqqit at nine qqqam on mac qqqos.", plain("The U.S. and the US use IT at 9 a.m. on macOS."));
        string odd = null; try { odd = plain("Five is ٥ and １００ yen \ud83d here, 0x1F and ١.٣."); } catch (Exception e) { odd = e.GetType().Name; }
        Check("        figures of other scripts and half a letter are nothing that stops it", odd == "Five is five and one hundred yen here, hex one qqqf and one point three.", odd);
        string kMore = Wording.Lacking("The GPU's subtokens, tokenizers and qqqit on qqqid's plugin.", w => kWords.TryGetValue(w, out string snd) ? snd : w == "sub" ? "s ˈ ʌ b" : w == "plug" ? "p l ˈ ʌ ɡ" : w == "in" ? "ɪ n" : w == "tokenize" ? "t ˈ O k ə n ˌ I z" : null);
        Check("        an ending on letters or on a word in pieces, and a word that two small ones make", kMore == "gpu's ˈ G ˈ P ˈ U z\nsubtokens s ˈ ʌ b t ˈ O k ə n z\ntokenizers t ˈ O k ə n ˌ I z ə ɹ z\nqqqit ˈ I ˈ T\nqqqid's ˈ I ˈ D z\nplugin p l ˈ ʌ ɡ ɪ n\n", kMore.Replace("\n", "|"));
        string kNames = Wording.Lacking(plain("The Ryzen's Wi-Fi costs €9.99/month, on Main St. near St. Louis et al."), w => kWords.TryGetValue(w, out string snd) ? snd : null);
        Check("        names that are said every day, and the short forms around them", plain("The Ryzen's Wi-Fi costs €9.99/month, on Main St. near St. Louis et al.") == "The Ryzen's wifi costs nine point nine nine euros per month, on Main Street near Saint Louis and others."
            && kNames.Contains("ryzen's ɹ ˈ I z ə n z\n") && kNames.Contains("wifi w ˈ I f ˌ I\n"), plain("The Ryzen's Wi-Fi costs €9.99/month, on Main St. near St. Louis et al.") + " " + kNames.Replace("\n", "|"));
        var kList = new Wording.Flow(); var kRows = new List<string>();
        foreach (string piece in new[] { "Steps:\n1. Open the U.S. site at 9 a.m. Then\n2. Cl", "ick Install\n```\ndir /b\n```\nDone." }) kRows.AddRange(kList.Add(piece));
        Check("the number of a line stays with its line, letters with points end no sentence, and the lines around code come too", string.Join("|", kRows) == "Steps:|1. Open the U.S. site at 9 a.m. Then|2. Click Install|```|dir /b|```" && kList.End() == "Done.", string.Join("|", kRows));
        var kLong = new Wording.Flow(); var kClock = System.Diagnostics.Stopwatch.StartNew(); int kCut = 0; string kMuch = new string('x', 20000);
        for (int kAt = 0; kAt < kMuch.Length; kAt += 4) kCut += kLong.Add(kMuch.Substring(kAt, 4)).Count;
        Check("a long text without a space in it is cut where it is, and costs no time", kCut >= 60 && kClock.ElapsedMilliseconds < 1500, kCut + " " + kClock.ElapsedMilliseconds);
        var kFlow = new Wording.Flow(); var kGot = new List<string>();
        foreach (string piece in new[] { "Sure. It is e.g. the ", "RTX 5080. Dr. Smith said 2.5 is fi", "ne! Next:\n- one\n- two\nDone" }) kGot.AddRange(kFlow.Add(piece));
        Check("an answer is given on in sentences as it is written, and a point in a figure or behind a title ends none",
            string.Join("|", kGot) == "Sure.|It is e.g. the RTX 5080.|Dr. Smith said 2.5 is fine!|Next:|- one|- two" && kFlow.End() == "Done" && kFlow.End() == "", string.Join("|", kGot));
        int kRate; byte[] kSound = Sound.Wave(Mic.Wav(new byte[] { 1, 2, 3, 4, 5, 6 }), out kRate);
        Check("the sound in a WAV file is read, and a file that is none is not", kSound != null && kSound.SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6 }) && kRate == 16000 && Sound.Wave(new byte[60], out kRate) == null && Sound.Wave(null, out kRate) == null);

        // ---- its own voice ----
        Mouth.Hub = B + "/sherpa";
        var mouth = new Mouth(data, settings); string kHome = Path.Combine(voice, "sherpa"), kModel = Path.Combine(voice, "kokoro"), kLog = Path.Combine(kModel, "said.log");
        var played = new List<int>(); int cuts = 0, began = 0;
        // In place of the loudspeakers: it takes as long as the sound is, and no sound comes out.
        mouth.Player = (pcm, rate, wanted, cut) => { int ms = pcm.Length * 500 / rate; lock (played) played.Add(ms); for (int t = 0; t < ms; t += 10) { if (cut()) { Interlocked.Increment(ref cuts); break; } Thread.Sleep(10); } return null; };
        mouth.Changed += () => Interlocked.Increment(ref began);
        Func<int, bool> silent = ms => { for (var c = System.Diagnostics.Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; Thread.Sleep(20)) if (!mouth.Speaking) return true; return false; };
        Func<string[]> said = () => File.Exists(kLog) ? File.ReadAllLines(kLog) : new string[0];
        Check("without a voice nothing is said", !mouth.Installed && mouth.Try("Hello.") == Lang.T("The voice is not set up on this PC.") && !mouth.Speaking);
        int kBefore = Directory.GetFileSystemEntries(voice).Length; questions.Clear(); yes = false; o = mouth.Install(job());
        Check("it asks before it downloads, with the size and what it is, and a no leaves the folder as it was", o.Declined && questions.Count == 1 && questions[0].Contains("It is 3 MB") && questions[0].Contains("sherpa-onnx") && questions[0].Contains("Kokoro")
            && !Directory.Exists(kHome) && !Directory.Exists(kModel), questions.FirstOrDefault());
        Get(B + "/set?voice=lie"); yes = true; o = mouth.Install(job());
        Check("a program that does not match its checksum is not kept, and nothing of it is left", o.Error != null && !mouth.Installed && !Directory.Exists(kHome) && !string.Join(" ", Directory.GetFileSystemEntries(voice).Select(Path.GetFileName)).Contains("sherpa"), o.Error);
        Get(B + "/set?voice=none"); o = mouth.Install(job());
        Check("no release has the program for Windows: that is said", o.Error == Lang.T("GitHub has no voice program for Windows just now."), o.Error);
        Get(B + "/set?voice=ok"); o = mouth.Install(job());
        Func<string, string> inside = d => Directory.Exists(d) ? string.Join(" ", Directory.GetFileSystemEntries(d).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal)) : "";
        Check("with a yes the newest program and the voice come, each checked and unpacked", o.Error == null && o.Message == Lang.T("The voice is ready. Answers to what you ask by voice are read aloud.") && mouth.Installed && mouth.Version == "v9.9.9", o.Error);
        Check("        of all that the two archives hold, what speaks is kept, and nothing else is left", inside(kHome) == "onnxruntime.dll onnxruntime_providers_shared.dll sherpa-onnx-offline-tts.exe version.txt"
            && inside(kModel).Replace(" said.log", "") == "lexicon-gb-en.txt lexicon-us-en.txt model.onnx say tokens.txt voices.bin" && Directory.GetFileSystemEntries(voice).Length == kBefore + 2, inside(kHome) + " | " + inside(kModel) + " | " + inside(voice));
        asked = questions.Count; o = mouth.Install(job());
        Check("once it is here, nothing is asked or downloaded again", o.Error == null && questions.Count == asked);
        Check("the program was tried with the voice before it was kept", said().Length == 1 && said()[0].Split('\t')[3] == "Hello.", said().Length);
        File.Delete(kLog); settings.VoiceVoice = "af_bella"; settings.VoicePace = 100;
        mouth.Say("It makes 2 tokens on the GPU slowly."); Thread.Sleep(300); mouth.Say("Hello."); mouth.Say("Hello again."); mouth.Say("Hello the model."); Thread.Sleep(200); silent(15000);
        Check("a sentence is said by the program: as words, with the chosen voice at its pace, and with the words that its list lacks", said().Length > 0
            && said()[0] == "2\t1\tlexicon-us-en.txt\tIt makes two tokens on the GPU slowly.\tmakes m ˈ A k s|tokens t ˈ O k ə n z|gpu ˈ G ˈ P ˈ U|", said().FirstOrDefault());
        Check("        the first sentence alone, so that it begins soon, the second one while the first is still made, and what came meanwhile in one go",
            said().Length == 3 && said()[1].Split('\t')[3] == "Hello." && said()[2].Split('\t')[3] == "Hello again. Hello the model." && began >= 2 && !mouth.Speaking, string.Join(" | ", said().Select(l => l.Split('\t')[3])) + " " + began);
        Check("        each is heard in its place, whichever was made first", played.SequenceEqual(said().Select(l => l.Split('\t')[3].Length * 50)), string.Join(" ", played));
        Check("        what it wrote for that is gone again", Directory.GetFiles(Path.Combine(kModel, "say")).Length == 0);
        settings.VoiceVoice = "bm_george"; settings.VoicePace = 130; mouth.Say("Hello."); Thread.Sleep(200); silent(15000);
        Check("a British voice has its own word list, and a faster pace is the program's", said().Last() == "26\t1.3\tlexicon-gb-en.txt\tHello.\t", said().Last());
        settings.VoiceVoice = "af_bella"; settings.VoicePace = 100;
        int kLines = said().Length; lock (played) played.Clear(); mouth.Say("Hello slowly."); mouth.Say("Hello."); mouth.Say("Hello again."); Thread.Sleep(900); bool kWas = mouth.Speaking; mouth.Hush(); bool kQuiet = silent(5000); Thread.Sleep(400);
        Check("cut off while the program still makes it, it is silent: the program is ended, nothing of it is heard, and what waited is never made", kWas && kQuiet && played.Count == 0 && said().Length == kLines + 2
            && System.Diagnostics.Process.GetProcessesByName("sherpa-onnx-offline-tts").Length == 0, kWas + " " + kQuiet + " " + played.Count + " " + (said().Length - kLines));
        cuts = 0; mouth.Say("Hello hello hello hello hello hello hello hello hello hello hello hello."); for (int i = 0; i < 400 && played.Count == 0; i++) Thread.Sleep(20); Thread.Sleep(150); mouth.Hush(); kQuiet = silent(3000); Thread.Sleep(150);      // silent at once for the tray; the player hears of it a moment later
        Check("        and cut off while it is heard, it ends in the middle", played.Count == 1 && cuts == 1 && kQuiet, played.Count + " " + cuts);
        string kWrong = mouth.Try("Hello crash.");
        Check("a program that fails is said, and why is written down", kWrong == Lang.T("The voice program could not say it. Details are in logs\\speak.log.") && File.ReadAllText(Place.Log(data, "speak.log")).Contains("the stand-in cannot say this"), kWrong);
        lock (played) played.Clear();
        Check("a text with nothing in it for the voice is not said, and one with something is", mouth.Try("Καλημέρα.") == Lang.T("There is nothing in it that the voice can say.") && played.Count == 0 && mouth.Try("Hello.") == null && played.Count == 1, played.Count);
        Get(B + "/set?sherpa=v9.9.10"); asked = questions.Count; mouth.Renew(job());
        Check("a newer program is fetched without a question, as Basalt's updates are, and speaks", mouth.Version == "v9.9.10" && questions.Count == asked && mouth.Installed && mouth.Try("Hello.") == null, mouth.Version);
        Get(B + "/set?sherpa=v9.9.9"); mouth.Renew(job());
        Check("        an older one is not", mouth.Version == "v9.9.10", mouth.Version);
        Get(B + "/set?voice=lie&sherpa=v9.9.11"); mouth.Renew(job());
        Check("        and one that does not match its checksum leaves the one that is here", mouth.Version == "v9.9.10" && mouth.Installed && inside(voice) == inside(voice).Replace(".part", ""), mouth.Version + " " + inside(voice));
        Get(B + "/set?voice=bad&sherpa=v9.9.12"); mouth.Renew(job()); Get(B + "/log");
        Check("        one that does not speak with the voice is not put in the place of the one that does", mouth.Version == "v9.9.10" && mouth.Installed && mouth.Try("Hello.") == null
            && File.ReadAllText(Place.Log(data, "speak.log")).Contains("did not speak") && !Directory.Exists(kHome + ".new") && !Directory.Exists(kHome + ".old"), mouth.Version + " " + inside(voice));
        mouth.Renew(job()); string asks2 = Get(B + "/log");
        Check("        and is not downloaded a second time", !asks2.Contains("sherpa-bad") && mouth.Version == "v9.9.10", asks2);
        Get(B + "/set?voice=ok&sherpa=v9.9.9");
        // What goes wrong on its own threads must not end the tray.
        var faults = new List<Exception>(); var whys = new List<string>(); mouth.Fault = e => { lock (faults) faults.Add(e); }; mouth.Wrong = w => { lock (whys) whys.Add(w); };
        var usual = mouth.Player; int calls = 0;
        mouth.Player = (pcm, rate, wanted, cut) => { if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("a mistake of the player"); return null; };
        mouth.Say("Hello."); Thread.Sleep(200); bool over = silent(8000);
        Check("a mistake while it plays is told and ends nothing", over && faults.Count == 1 && faults[0].Message == "a mistake of the player" && whys.Count == 1, faults.Count + " " + whys.Count);
        mouth.Say("Hello again."); Thread.Sleep(200); silent(8000);
        Check("        after it, it is silent until the next question, which cuts off what was", calls == 1, calls);
        mouth.Hush(); mouth.Say("Hello again."); Thread.Sleep(200); silent(8000);
        Check("        and then it speaks again", calls == 2 && faults.Count == 1, calls + " " + faults.Count);
        int mUnsaid = 0; mouth.Unsaid = () => Interlocked.Increment(ref mUnsaid);
        mouth.Player = (pcm, rate, wanted, cut) => "No sound device."; whys.Clear(); mouth.Hush(); mouth.Say("Hello."); Thread.Sleep(200); silent(8000); mouth.Hush(); mouth.Say("Hello."); Thread.Sleep(200); silent(8000);
        Check("where no sound comes out, the user is told why, once", whys.Count == 1 && whys[0] == "No sound device.", string.Join("|", whys));
        Check("        and who gave it something to say hears of that each time, to show it", mUnsaid == 2, mUnsaid);
        mouth.Unsaid = () => { };
        mouth.Player = usual; mouth.Hush();

        // ---- what is set for it ----
        string other = settings.Bots[1].Name;
        settings.Hearing = "http://10.0.0.7:8080"; settings.VoiceLanguage = "el"; settings.VoiceSecond = "en"; settings.VoiceWords = "Basalt, Hindsight"; settings.VoiceKey = "Ctrl+Alt+V"; settings.VoiceBot = other;
        settings.VoiceHold = false; settings.VoiceMic = "A microphone"; settings.VoiceOut = "A loudspeaker"; settings.VoiceSounds = false;
        settings.VoiceName = "Jarvis"; settings.VoiceVoice = "bm_george"; settings.VoicePace = 120; settings.VoiceAloud = false; settings.VoiceAloudAll = true; settings.Save();
        var read = new Settings(data);
        Check("what is set for voice is kept in settings.json", read.Hearing == "http://10.0.0.7:8080" && read.VoiceLanguage == "el" && read.VoiceSecond == "en" && read.VoiceWords == "Basalt, Hindsight" && read.VoiceKey == "Ctrl+Alt+V" && read.Talked.Name == other
            && !read.VoiceHold && read.VoiceMic == "A microphone" && read.VoiceOut == "A loudspeaker" && !read.VoiceSounds
            && read.VoiceName == "Jarvis" && read.Called == "Jarvis" && read.VoiceVoice == "bm_george" && read.VoicePace == 120 && !read.VoiceAloud && read.VoiceAloudAll);
        string file = Path.Combine(data, "settings.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"language\": \"el\"", "\"language\": \"klingon\"").Replace("\"second\": \"en\"", "\"second\": \"auto\"").Replace("\"bot\": \"" + other + "\"", "\"bot\": \"Nobody\"").Replace("\"hotkey\": \"Ctrl+Alt+V\"", "\"hotkey\": \"V\""));
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"name\": \"Jarvis\"", "\"name\": \"  \"").Replace("\"voice\": \"bm_george\"", "\"voice\": \"nobody\"").Replace("\"speed\": 120", "\"speed\": 999"));
        read = new Settings(data);
        Check("        without a name it is Honey, a voice that is none is the first one, and the pace stays within what can be understood", read.VoiceName == "" && read.Called == Lang.T("Honey") && read.VoiceVoice == Mouth.First && read.VoicePace == 160,
            read.Called + " " + read.VoiceVoice + " " + read.VoicePace);
        Check("        a language that is none is found out, a bot that is gone is the one that is spoken with, and a shortcut that is none is none", read.VoiceLanguage == "auto" && read.VoiceSecond == "" && read.Talked == read.Spoken && read.Spoken.Kind == "voice" && read.VoiceKey == "", read.VoiceLanguage + " " + read.VoiceSecond + " " + read.VoiceKey);
        Mode("ok"); Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "Basalt,\nHindsight"); f = (Dictionary<string, object>)Seen()["fields"];
        Check("the words to know go with a recording, in one line", f.ContainsKey("prompt") && (string)f["prompt"] == "Basalt, Hindsight", f.ContainsKey("prompt") ? f["prompt"] : "none");
        byte[] ding = Sound.Ding, up = Sound.Notes(660, 70, 990, 90); Func<byte[], int, int> peak = (b, i) => Math.Abs((int)(short)(b[i * 2] | b[i * 2 + 1] << 8));
        Check("the sound of the test is a note that rings out, and the one around listening is short", ding.Length == Sound.Rate * 2 * 600 / 1000 && Enumerable.Range(0, 2000).Max(i => peak(ding, i)) > 4000
            && Enumerable.Range(ding.Length / 2 - 500, 500).Max(i => peak(ding, i)) < 400 && up.Length == Sound.Rate * 2 * 160 / 1000, ding.Length + " " + up.Length);

        // ---- the page ----
        Shell.Ready();
        settings = new Settings(data); settings.Hearing = ""; settings.VoiceKey = ""; settings.VoiceLanguage = "auto"; settings.VoiceMic = ""; settings.VoiceOut = ""; settings.Save();
        bool here = false, speaks = false; int rekeys = 0, named = 0; string tried = null;
        var page = new VoicePage(settings);
        page.Use(new VoicePage.Links { Installed = () => here, Running = () => false, Version = () => "v9", Install = () => { here = true; return "It comes."; }, Rekey = () => rekeys++,
            Speaks = () => speaks, Said = () => "v9.9.9", Speech = () => { speaks = true; return "It comes too."; }, Try = t => { tried = t; return null; }, Named = () => named++ });
        var ground = new System.Windows.Controls.Border { Child = page, Padding = new System.Windows.Thickness(16, 8, 16, 12), Background = Ui.Cells.Frozen(Shell.Dark ? System.Drawing.Color.FromArgb(32, 32, 32) : System.Drawing.Color.FromArgb(243, 243, 243)) };
        var host = new System.Windows.Window { Content = ground, Width = 1120, Height = 640, ShowInTaskbar = false, ShowActivated = false, Left = -3000, Top = 0 };
        host.Show(); Pump(300);
        Check("without a speech program the page says so, and offers to get it", page.Card.State == Lang.T("Not set up") && page.install.IsEnabled && page.here.Text == Lang.T("Not here yet."), page.Card.State);
        Shot(page, "voice-none");
        Wpf.Click(page.install); Pump(100);
        Check("        once it is here the page says ready, with its release", page.Card.State == Lang.T("Ready") && !page.install.IsEnabled && page.says.Text == "It comes." && page.Card.Facts.Contains("v9"), page.Card.State + " | " + page.says.Text);
        var key = typeof(VoicePage).GetMethod("Key", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        key.Invoke(page, new object[] { settings.Bots[0].Hotkey });
        Check("a shortcut that a bot has is not taken for listening", settings.VoiceKey == "" && page.says.Text.Length > 0 && rekeys == 0, page.says.Text);
        key.Invoke(page, new object[] { "Ctrl+Alt+V" });
        Check("        another one is, and the tray is told", settings.VoiceKey == "Ctrl+Alt+V" && page.hotkey.Text == "Ctrl+Alt+V" && rekeys == 1 && new Settings(data).VoiceKey == "Ctrl+Alt+V");
        Wpf.Click(page.none);
        Check("        None takes it away again", settings.VoiceKey == "" && page.hotkey.Text == "" && rekeys == 2);
        page.server.Text = "not an address!"; page.Keep();
        Check("an address of another PC's speech server that cannot be one is said and not kept", settings.Hearing == "" && page.says.Text == Lang.T("Give the address like 192.168.1.20:8080."), page.says.Text);
        page.server.Text = "10.0.0.7"; page.words.Text = " Basalt "; page.Keep(); Pump(50);
        Check("        one that can is, with the port that such servers have, and the page says who writes it down", settings.Hearing == "http://10.0.0.7:8080" && settings.VoiceWords == "Basalt" && page.Card.State == Lang.T("Another PC") && page.Card.Facts.Contains("10.0.0.7"), settings.Hearing + " " + page.Card.State);
        page.language.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "el"); page.bot.SelectedIndex = 2;
        Check("the language and the bot are kept as they are chosen", new Settings(data).VoiceLanguage == "el" && new Settings(data).Talked.Name == other, new Settings(data).VoiceLanguage);
        page.second.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "en");
        Check("        a second language too", new Settings(data).VoiceSecond == "en" && page.second.IsEnabled, new Settings(data).VoiceSecond);
        page.second.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "el"); Pump(50);
        Check("        chosen the same as the usual one, it is none", new Settings(data).VoiceSecond == "" && page.second.SelectedIndex == 0, page.second.SelectedIndex);
        page.second.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "en"); page.language.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "en"); Pump(50);
        Check("        and it is none when the usual one becomes that language", new Settings(data).VoiceLanguage == "en" && new Settings(data).VoiceSecond == "" && page.second.SelectedIndex == 0, page.second.SelectedIndex);
        page.language.SelectedIndex = 0; Pump(50);
        Check("        where the language is found out by itself there is no second one to choose", !page.second.IsEnabled && new Settings(data).VoiceLanguage == "auto");
        page.language.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "el"); page.second.SelectedIndex = Array.IndexOf(Settings.VoiceLanguages, "en");
        string net = "\"" + Path.Combine(Environment.SystemDirectory, "net.exe") + "\"";
        Check("the button for the Windows sound service stops the two services and starts them, and nothing else", Sound.RestartCommand == "/c \"" + net + " stop AudioEndpointBuilder /y & " + net + " start Audiosrv\"" && page.restart.IsEnabled, Sound.RestartCommand);
        settings.VoiceMic = "A microphone that is gone"; settings.Save(); Pump(2500); page.Look(); Pump(200);
        Check("a microphone that was chosen and is not there now stays chosen, and says so", ((string)page.mic.SelectedItem ?? "").StartsWith("A microphone that is gone  (") && page.mic.SelectedIndex > 0 && settings.VoiceMic == "A microphone that is gone", page.mic.SelectedItem);
        page.mic.SelectedIndex = 0;
        Check("        the one that Windows uses can be chosen in its place", settings.VoiceMic == "");
        Shot(page, "voice-far");
        settings.Hearing = ""; settings.Save(); page.Look(); Pump(100); Shot(page, "voice-ready");
        Check("without a voice the page offers to get it, and there is nothing to test", page.voiceInstall.IsEnabled && !page.voiceTest.IsEnabled && page.there.Text == Lang.T("Not here yet.") && !page.Card.Facts.Contains("Kokoro"), page.there.Text);
        Wpf.Click(page.voiceInstall); Pump(100);
        Check("        once it is here the page says so, with the release of what says it", !page.voiceInstall.IsEnabled && page.voiceTest.IsEnabled && page.there.Text == Lang.T("It is here.") && page.Card.Facts.Contains("Kokoro") && page.Card.Facts.Contains("v9.9.9")
            && page.outSays.Text == "It comes too.", page.Card.Facts);
        settings.VoiceName = ""; settings.Save(); page.Look(); Pump(50); page.name.Text = "  Jarvis  the second "; page.Keep();
        Check("the name that it is given is kept, and the tray is told", settings.VoiceName == "Jarvis the second" && new Settings(data).Called == "Jarvis the second" && named == 1, settings.VoiceName + " " + named);
        page.voice.SelectedIndex = Array.IndexOf(Mouth.Voices, "bm_george"); page.pace.SelectedIndex = 5;
        Check("the voice and its pace are kept as they are chosen, and a voice is listed by its name and how it speaks", new Settings(data).VoiceVoice == "bm_george" && new Settings(data).VoicePace == 120
            && (string)page.voice.SelectedItem == "George, " + Lang.T("British man") && VoicePage.Voiced("af_bella") == "Bella, " + Lang.T("American woman"), page.voice.SelectedItem);
        Wpf.Click(page.voiceTest); Pump(400);
        Check("the test says who it is, by the name that it was given", tried == "Hi, this is Jarvis the second. This is how I sound when I read an answer to you." && page.outSays.Text == Lang.T("That is how it sounds.") && page.voiceTest.IsEnabled, tried);
        Check("        a name in letters that it cannot read is left out of that", VoicePage.Sample("Μελένιος") == "Hi. This is how I sound when I read an answer to you.");
        bool wasAloud = settings.VoiceAloud, wasAll = settings.VoiceAloudAll; foreach (var tick in new[] { page.aloud, page.aloudAll }) { tick.IsChecked = tick.IsChecked != true; tick.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        Check("whether answers are read aloud, and which, is kept as it is ticked", new Settings(data).VoiceAloud == !wasAloud && new Settings(data).VoiceAloudAll == !wasAll && page.aloud.IsChecked == !wasAloud, wasAloud + " " + wasAll);
        Shot(page, "voice-speaks");
        page.End(); host.Close();
        Shell.Ready();
        var card = new ServerCard { At = new Settings.Remote("Speech PC", "http://10.0.0.7:8080", ""), Name = "Speech PC", Address = "http://10.0.0.7:8080", Look = new Server.Look() };
        card.Show(false);
        Check("a speech server on the list of Basalt servers is shown as what it is not", card.State == Lang.T("Not a Basalt server"), card.State);

        // ---- the honeycomb as a microphone button ----
        settings = new Settings(data); settings.Comb = true; settings.CombX = 5000; settings.CombY = 5000; settings.Save();
        var trayMenu = new Ui.TrayMenu(); var basalt = new Server(data, settings); var bar = new Overlay(basalt, settings) { Whole = trayMenu }; var honey = new Honeycomb(settings, trayMenu, bar);
        int talks = 0; Func<bool> listens = () => false; bool takes = true; honey.Talk = held => { talks++; listens = held; return takes; };
        Pump(400);
        System.Drawing.Rectangle spot = Native.Area(honey.Handle); System.Drawing.Point was = System.Windows.Forms.Cursor.Position;
        Action<double> hover = share => { System.Windows.Forms.Cursor.Position = new System.Drawing.Point(spot.X + spot.Width / 2 + (int)(spot.Width * share), spot.Y + spot.Height / 2); Pump(150); };
        Action<bool> mouse = down => typeof(Honeycomb).GetMethod(down ? "OnMouseLeftButtonDown" : "OnMouseLeftButtonUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(honey, new object[] {
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = down ? System.Windows.UIElement.MouseLeftButtonDownEvent : System.Windows.UIElement.MouseLeftButtonUpEvent } });
        hover(.2); mouse(true); bool atOnce = talks == 1 && listens(); Pump(80); mouse(false); Pump(300);
        Check("a click anywhere on the honeycomb's cells listens, at once and on after the click", atOnce && talks == 1 && listens(), talks + " " + listens());
        mouse(true); bool ended = !listens(); mouse(false); Pump(100);
        Check("        the next click ends that, and does not begin anew", ended && talks == 1 && !listens(), talks + " " + listens());
        mouse(true); Pump(600); bool during = listens(); mouse(false); Pump(100);
        Check("held down, it listens until it is let go", talks == 2 && during && !listens(), talks + " " + during + " " + listens());
        mouse(true); Pump(80); mouse(false); honey.Rested(); bool rested = !listens(); mouse(true); Pump(80); mouse(false);
        Check("when the tray is done with what was said, the next click listens anew", rested && talks == 4 && listens(), talks + " " + rested + " " + listens());
        honey.Rested(); takes = false; mouse(true); Pump(80); mouse(false);
        Check("a tray that cannot listen just now is not held to be listening", talks == 5 && !listens(), talks + " " + listens());
        takes = true; hover(.45); mouse(true); Pump(80); mouse(false);
        Check("the rim moves it and does not listen", talks == 5 && !listens(), talks + " " + listens());
        System.Windows.Forms.Cursor.Position = was;
        Func<string, Ui.Sign> sign = name => (Ui.Sign)typeof(Honeycomb).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(honey);
        honey.Voices("whisper", 2, "Kokoro", -1); honey.Helps(true, false); Pump(100);
        Check("its signs are icons: a microphone that is red while it listens, a loudspeaker that is crossed out while reading aloud is off, the memory and the web",
            sign("into").Icon == "\uE720" && sign("outof").Icon == "\uE74F" && sign("minds").Icon == "\uE8F1" && sign("webs").Icon == "\uE774" && sign("into").Ink != sign("outof").Ink && sign("minds").Ink != sign("webs").Ink
            && ((string)sign("into").ToolTip).StartsWith(Lang.T("Voice in") + ": whisper\n") && ((string)sign("outof").ToolTip).StartsWith(Lang.T("Voice out") + ": Kokoro\n") && sign("into").ActualWidth >= 24, (string)sign("into").ToolTip);
        honey.Voices("whisper", 1, "Kokoro", 1); Check("        with the loudspeaker as it is when it may speak", sign("outof").Icon == "\uE767" && sign("into").Ink == sign("outof").Ink);
        honey.Close(); bar.Close();

        // ---- the words as they are said, and the nNote by the mouse ----
        var kBeats = Wording.Beats("One two, three.\nFour five.", 3000, new List<int[]> { new[] { 0, 100 }, new[] { 1200, 1400 }, new[] { 2000, 2200 }, new[] { 2900, 3000 } });
        Check("each word of what is said has its time: a sentence begins after the pause before it, and the last word ends where the voice does", kBeats.Count == 5 && string.Join(" ", kBeats.Select(b => b.Line)) == "0 0 0 1 1"
            && kBeats[0].From == 100 && kBeats[1].To == 1200 && kBeats[2].From == 1400 && kBeats[2].To == 2000 && kBeats[3].From == 2200 && kBeats[4].To == 2900 && Enumerable.Range(1, 4).All(i => kBeats[i].From >= kBeats[i - 1].To),
            string.Join(" ", kBeats.Select(b => b.From + "-" + b.To)));
        var kShown = Wording.Beats("1. **Open** the `settings`, then [click](http://x) it — done", 2000, null);
        Check("        the marks that only shape a text are not among the words", string.Join(" ", kShown.Select(b => b.Word)) == "Open the settings, then click it done" && kShown[0].From == 0 && kShown.Last().To == 2000, string.Join(" ", kShown.Select(b => b.Word)));
        var kEnd = Wording.Beats("That works for most people, I think.", 2305, new List<int[]> { new[] { 0, 100 }, new[] { 2000, 2305 } });
        var kFrames = Wording.Beats("That works for most people, I think.", 2305, new List<int[]> { new[] { 0, 100 }, new[] { 2000, 2300 } });
        Check("        the silence at the end is no pause in the middle, also when it was found in whole frames", kEnd.Last().To == 2000 && kFrames.Last().To == 2000 && kFrames[5].From < 1800 && kFrames[5].From == kEnd[5].From,
            string.Join(" ", kFrames.Select(b => b.From + "-" + b.To)));
        var kSigns = Wording.Beats("2 + 2 = 4 — right", 2000, null);
        Check("        a sign that the voice says is among the words, a dash is not", string.Join(" ", kSigns.Select(b => b.Word)) == "2 + 2 = 4 right", string.Join(" ", kSigns.Select(b => b.Word)));
        var kTone = new byte[19200 * 2]; for (int i = 0; i < 19200; i++) { short v = (short)(i < 7200 || i >= 12000 ? 8000 * Math.Sin(i * .15) : 0); kTone[2 * i] = (byte)v; kTone[2 * i + 1] = (byte)(v >> 8); }
        var kPauses = Sound.Pauses(kTone, 24000);
        var kTail = new byte[12250 * 2]; Array.Copy(kTone, kTail, 7200 * 2); var kLast = Sound.Pauses(kTail, 24000);
        Check("        and one at its end ends where the sound does", kLast.Count == 1 && Math.Abs(kLast[0][0] - 300) <= 10 && kLast[0][1] == 511, string.Join(" ", kLast.Select(p => p[0] + "-" + p[1])));
        Check("        a pause in a sound is found where it is", kPauses.Count == 1 && Math.Abs(kPauses[0][0] - 300) <= 10 && Math.Abs(kPauses[0][1] - 500) <= 10, string.Join(" ", kPauses.Select(p => p[0] + "-" + p[1])));
        var mouseWas = Ui.Pane.Mouse; System.Drawing.Rectangle nDesk = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea; var nAt = new System.Drawing.Point(nDesk.Left + 300, nDesk.Top + 300);
        Ui.Pane.Mouse = () => nAt; var nNote = new Ui.Toast(); nNote.Say("Honey is listening", System.Drawing.Color.Red); Pump(200);
        System.Drawing.Rectangle n1 = Native.Area(nNote.Handle); nAt = new System.Drawing.Point(nAt.X + 200, nAt.Y + 120); Pump(250); System.Drawing.Rectangle n2 = Native.Area(nNote.Handle);
        Check("the nNote stands by the mouse, below it and to its right, and goes where the mouse goes", n1.Left > nDesk.Left + 300 && n1.Left < nDesk.Left + 400 && n1.Top > nDesk.Top + 300 && n1.Top < nDesk.Top + 400 && n2.Left - n1.Left == 200 && n2.Top - n1.Top == 120
            && nNote.Words == "Honey is listening", n1 + " " + n2);
        nNote.Read(kBeats, 1, System.Drawing.Color.Orange); bool kFirst = nNote.Words == "One two, three." && nNote.Said == "two,"; nNote.Read(kBeats, 3, System.Drawing.Color.Orange);
        Check("        it shows the sentence that the voice says, and which word of it is said", kFirst && nNote.Words == "Four five." && nNote.Said == "Four", nNote.Words + " / " + nNote.Said);
        nNote.Beside = where => new System.Drawing.Rectangle(nAt.X - 100, nAt.Y - 100, 200, 200); Pump(200); System.Drawing.Rectangle n3 = Native.Area(nNote.Handle);
        Check("        on the honeycomb that floats it stands under that, and not over its cells", n3.Top >= nAt.Y + 100 && Math.Abs(n3.Left + n3.Width / 2 - nAt.X) <= 2, n3.ToString());
        nAt = new System.Drawing.Point(nDesk.Right - 5, nDesk.Bottom - 5); nNote.Beside = where => null; Pump(200); System.Drawing.Rectangle n4 = Native.Area(nNote.Handle);
        Check("        and in a corner of the screen all of it stays on the screen", nDesk.Contains(n4), n4.ToString());
        nNote.Hide(); nNote.Close(); Ui.Pane.Mouse = mouseWas;
        Console.WriteLine(bad + " failed"); return bad;
    }
}
