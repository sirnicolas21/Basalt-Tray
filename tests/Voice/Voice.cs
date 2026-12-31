using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net.Http; using System.Text;
// Voice input, without a microphone: a recording that is made here goes to a stand-in for a speech server, and this PC's own speech
// program is downloaded from a stand-in for GitHub and Hugging Face, started, asked and ended. test <folder> <downloads> <speech server>
static class T
{
    static int bad; static string B, P;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static string Get(string url) { using (var c = new HttpClient()) return c.GetStringAsync(url).Result; }
    static Dictionary<string, object> Seen() { return Json.Object(Get(P + "/seen")); }
    static void Mode(string m, string say = "what was said") { Get(P + "/set?mode=" + m + "&say=" + Uri.EscapeDataString(say)); }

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
        Mode("old"); Check("one that listens where whisper.cpp does by itself is found there", Speech.Hear(P, "speech-key", wav, 3, "auto", 5000) == "what was said" && (string)Seen()["path"] == "/inference");
        Mode("noise"); Check("a recording of noise gives no words", Speech.Hear(P, "speech-key", wav, 3, "auto", 5000) == "");
        Mode("ok"); Check("a server that takes speech may have the tag for voice", Speech.Cannot(P, "speech-key") == null);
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

        // ---- the tag ----
        const string far = "http://10.0.0.7:8080";
        settings.Servers = new List<Settings.Remote> { new Settings.Remote("Speech PC", far, "") }; settings.Hearing = far; settings.Save();
        var read = new Settings(data);
        Check("the server that has the tag for voice is kept in settings.json", read.Hearing == far && read.Heard != null && read.Heard.Name == "Speech PC" && File.ReadAllText(Path.Combine(data, "settings.json")).Contains("\"voice\": \"" + far + "\""));
        settings.Servers = new List<Settings.Remote>(); settings.Save(); read = new Settings(data);
        Check("        and no server has it that is on the list no longer: then it is this PC's", read.Hearing == "" && read.Heard == null);
        Shell.Ready();
        var card = new ServerCard { At = new Settings.Remote("Speech PC", far, ""), Name = "Speech PC", Address = far, Look = new Server.Look() };
        card.Show(false, true);
        Check("a speech server on the list is shown as one, with its tag", card.State == Lang.T("Speech server") && card.Ear == Lang.T("Voice"), card.State + " " + card.Ear);
        card.Show(false, false);
        Check("        and without the tag as what it is not", card.State == Lang.T("Not a Basalt server") && card.Ear == "", card.State);
        Console.WriteLine(bad + " failed"); return bad;
    }
}
