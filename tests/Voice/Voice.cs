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

        // ---- what is set for it ----
        string other = settings.Bots[1].Name;
        settings.Hearing = "http://10.0.0.7:8080"; settings.VoiceLanguage = "el"; settings.VoiceSecond = "en"; settings.VoiceWords = "Basalt, Hindsight"; settings.VoiceKey = "Ctrl+Alt+V"; settings.VoiceBot = other;
        settings.VoiceHold = false; settings.VoiceMic = "A microphone"; settings.VoiceOut = "A loudspeaker"; settings.VoiceSounds = false; settings.Save();
        var read = new Settings(data);
        Check("what is set for voice is kept in settings.json", read.Hearing == "http://10.0.0.7:8080" && read.VoiceLanguage == "el" && read.VoiceSecond == "en" && read.VoiceWords == "Basalt, Hindsight" && read.VoiceKey == "Ctrl+Alt+V" && read.Talked.Name == other
            && !read.VoiceHold && read.VoiceMic == "A microphone" && read.VoiceOut == "A loudspeaker" && !read.VoiceSounds);
        string file = Path.Combine(data, "settings.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"language\": \"el\"", "\"language\": \"klingon\"").Replace("\"second\": \"en\"", "\"second\": \"auto\"").Replace("\"bot\": \"" + other + "\"", "\"bot\": \"Nobody\"").Replace("\"hotkey\": \"Ctrl+Alt+V\"", "\"hotkey\": \"V\""));
        read = new Settings(data);
        Check("        a language that is none is found out, a bot that is gone is the first one, and a shortcut that is none is none", read.VoiceLanguage == "auto" && read.VoiceSecond == "" && read.Talked == read.Bots[0] && read.VoiceKey == "", read.VoiceLanguage + " " + read.VoiceSecond + " " + read.VoiceKey);
        Mode("ok"); Speech.Hear(P, "speech-key", wav, 3, "el", 5000, "Basalt,\nHindsight"); f = (Dictionary<string, object>)Seen()["fields"];
        Check("the words to know go with a recording, in one line", f.ContainsKey("prompt") && (string)f["prompt"] == "Basalt, Hindsight", f.ContainsKey("prompt") ? f["prompt"] : "none");
        byte[] ding = Sound.Ding, up = Sound.Notes(660, 70, 990, 90); Func<byte[], int, int> peak = (b, i) => Math.Abs((int)(short)(b[i * 2] | b[i * 2 + 1] << 8));
        Check("the sound of the test is a note that rings out, and the one around listening is short", ding.Length == Sound.Rate * 2 * 600 / 1000 && Enumerable.Range(0, 2000).Max(i => peak(ding, i)) > 4000
            && Enumerable.Range(ding.Length / 2 - 500, 500).Max(i => peak(ding, i)) < 400 && up.Length == Sound.Rate * 2 * 160 / 1000, ding.Length + " " + up.Length);

        // ---- the page ----
        Shell.Ready();
        settings = new Settings(data); settings.Hearing = ""; settings.VoiceKey = ""; settings.VoiceLanguage = "auto"; settings.VoiceMic = ""; settings.VoiceOut = ""; settings.Save();
        bool here = false; int rekeys = 0;
        var page = new VoicePage(settings);
        page.Use(new VoicePage.Links { Installed = () => here, Running = () => false, Version = () => "v9", Install = () => { here = true; return "It comes."; }, Rekey = () => rekeys++ });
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
        page.End(); host.Close();
        Shell.Ready();
        var card = new ServerCard { At = new Settings.Remote("Speech PC", "http://10.0.0.7:8080", ""), Name = "Speech PC", Address = "http://10.0.0.7:8080", Look = new Server.Look() };
        card.Show(false);
        Check("a speech server on the list of Basalt servers is shown as what it is not", card.State == Lang.T("Not a Basalt server"), card.State);
        Console.WriteLine(bad + " failed"); return bad;
    }
}
