using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using static Light;
using Brush = System.Windows.Media.SolidColorBrush;

// How the page for voice input is: its light, its state and a line about it. Green: what is said can be written down.
// Blue: another PC does that. Grey: nothing is set up.
sealed class VoiceCard : INotifyPropertyChanged
{
    public string Name { get { return Lang.T("Voice"); } }
    public string State { get; private set; }
    public string Facts { get; private set; }
    public Brush Fill { get; private set; }
    public Brush StateInk { get; private set; }
    public Brush StateTint { get; private set; }
    public bool Busy { get; private set; }
    public event PropertyChangedEventHandler PropertyChanged;
    public override string ToString() { return Name + ", " + State; }       // for screen readers
    string shown;

    // far: the address of another PC's speech server, or empty. version: of this PC's speech program. speaks: it has a voice,
    // by the program of that release.
    public void Show(string far, bool installed, bool running, string version, bool speaks = false, string voice = "")
    {
        string mark = far + "\n" + installed + running + version + speaks + voice + Shell.Dark;
        if (mark == shown) return;
        shown = mark;
        System.Drawing.Color c = far.Length > 0 ? Blue : installed ? Green : Grey;
        State = far.Length > 0 ? Lang.T("Another PC") : !installed ? Lang.T("Not set up") : running ? Lang.T("Running") : Lang.T("Ready");
        Facts = far.Length > 0 ? Lang.T("What you say is sent to {0} and written down there.", far)
            : installed ? Lang.T("whisper.cpp {0} with the model large-v3-turbo writes it down on this PC's processor. It runs only while you talk, and ten minutes after.", version).Replace("  ", " ")
            : Lang.T("This PC has no speech program yet. Install… downloads it: about 560 MB.");
        if (speaks) Facts += " " + Lang.T("Kokoro reads answers aloud, said by sherpa-onnx {0}.", voice).Replace(" .", ".");
        Fill = Ui.Cells.Frozen(c);
        StateInk = Ink(c);
        StateTint = Tint(c);
        Busy = running && far.Length == 0;
        PropertyChangedEventHandler h = PropertyChanged;
        if (h != null) h(this, new PropertyChangedEventArgs(null));
    }
}

// The page of the servers window for voice input: the speech program, the shortcuts that listen, and the microphone and the
// sound output with a test each. It has no OK: what is chosen is kept at once, and what is typed when its box is left.
sealed partial class VoicePage : UserControl
{
    // What the page asks of the tray.
    public sealed class Links
    {
        public Func<string> Install = () => null;       // gets this PC its speech program. Returns what to say meanwhile
        public Func<bool> Installed = () => false, Running = () => false;
        public Func<string> Version = () => "";
        public Action Rekey = () => { };                // the shortcuts were changed
        public Func<string> Speech = () => null;        // gets this PC its voice. Returns what to say meanwhile
        public Func<bool> Speaks = () => false;         // it has one
        public Func<string> Said = () => "";            // the release of the program that says it
        public Func<string, string> Try = text => null; // says a text and comes back after it. Null, or why it could not
        public Action Named = () => { };                // it is called something else now
    }

    readonly Settings settings;
    readonly SynchronizationContext ui;
    Links links = new Links();
    string[] mics = new string[0], outputs = new string[0];
    string seen;                    // the settings that the page was filled from
    bool filling, listing, testing, gone;
    int tick;

    public VoiceCard Card { get; private set; }

    public VoicePage(Settings settings)
    {
        InitializeComponent();
        this.settings = settings;
        ui = new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher);
        Card = new VoiceCard();
        DataContext = Card;
        install.Click += (s, e) => { Say(links.Install() ?? "", false); Look(); };
        server.LostFocus += (s, e) => Keep();
        words.LostFocus += (s, e) => Keep();
        language.SelectionChanged += (s, e) => { if (filling || language.SelectedIndex < 0) return; settings.VoiceLanguage = Settings.VoiceLanguages[language.SelectedIndex]; if (settings.VoiceSecond == settings.VoiceLanguage) settings.VoiceSecond = ""; Save(); Both(); };
        // The second language is another one than the usual one: chosen the same, it is none.
        second.SelectionChanged += (s, e) =>
        {
            if (filling || second.SelectedIndex < 0) return;
            string chosen = second.SelectedIndex == 0 ? "" : Settings.VoiceLanguages[second.SelectedIndex];
            settings.VoiceSecond = chosen == settings.VoiceLanguage ? "" : chosen;
            Save();
            Both();
        };
        bot.SelectionChanged += (s, e) => { if (filling || bot.SelectedIndex < 0) return; settings.VoiceBot = bot.SelectedIndex == 0 ? "" : (string)bot.SelectedItem; Save(); };
        hold.Click += (s, e) => { settings.VoiceHold = hold.IsChecked == true; Save(); };
        sounds.Click += (s, e) => { settings.VoiceSounds = sounds.IsChecked == true; Save(); };
        mic.SelectionChanged += (s, e) => { if (filling || mic.SelectedIndex < 0) return; settings.VoiceMic = mic.SelectedIndex == 0 ? "" : Plain((string)mic.SelectedItem); Save(); };
        output.SelectionChanged += (s, e) => { if (filling || output.SelectedIndex < 0) return; settings.VoiceOut = output.SelectedIndex == 0 ? "" : Plain((string)output.SelectedItem); Save(); };
        none.Click += (s, e) => Key("");
        hotkey.PreviewKeyDown += (s, e) =>
        {
            Key key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (key == System.Windows.Input.Key.Tab || key == System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            ModifierKeys m = Keyboard.Modifiers;
            var held = ((m & ModifierKeys.Control) != 0 ? System.Windows.Forms.Keys.Control : 0) | ((m & ModifierKeys.Alt) != 0 ? System.Windows.Forms.Keys.Alt : 0)
                | ((m & ModifierKeys.Shift) != 0 ? System.Windows.Forms.Keys.Shift : 0);
            string keys = Hotkey.From(new System.Windows.Forms.KeyEventArgs(held | (System.Windows.Forms.Keys)KeyInterop.VirtualKeyFromKey(key)));
            if (keys != null) Key(keys);
        };
        name.LostFocus += (s, e) => Keep();
        voice.SelectionChanged += (s, e) => { if (filling || voice.SelectedIndex < 0) return; settings.VoiceVoice = Mouth.Voices[voice.SelectedIndex]; Save(); };
        pace.SelectionChanged += (s, e) => { if (filling || pace.SelectedIndex < 0) return; settings.VoicePace = Paces[pace.SelectedIndex]; Save(); };
        aloud.Click += (s, e) => { settings.VoiceAloud = aloud.IsChecked == true; aloudAll.IsEnabled = settings.VoiceAloud; Save(); };
        aloudAll.Click += (s, e) => { settings.VoiceAloudAll = aloudAll.IsChecked == true; Save(); };
        voiceInstall.Click += (s, e) => { Ui.Tone.Say(outSays, links.Speech() ?? "", false); Look(); };
        voiceTest.Click += (s, e) => TestVoice();
        micTest.Click += (s, e) => TestMic();
        outTest.Click += (s, e) => TestOut();
        restart.Click += (s, e) => Restart();
        Fill();
        Look();
    }

    public void Use(Links l) { links = l; Look(); }
    public void Enter() { language.Focus(); }
    public void End() { gone = true; }

    void Say(string text, bool bad) { Ui.Tone.Say(says, text, bad); }
    void Save() { settings.Save(); seen = Mark; }

    // A name on a list that is not there now says so behind it.
    static string Gone(string name) { return name + "  (" + Lang.T("not there now") + ")"; }
    static string Plain(string shown) { int at = shown.IndexOf("  (", StringComparison.Ordinal); return at < 0 ? shown : shown.Substring(0, at); }

    string Mark
    {
        get
        {
            return string.Join("\n", settings.VoiceName, settings.VoiceVoice, settings.VoicePace, settings.VoiceAloud, settings.VoiceAloudAll, settings.Hearing, settings.VoiceLanguage, settings.VoiceSecond, settings.VoiceWords, settings.VoiceKey, settings.VoiceBot, settings.VoiceHold, settings.VoiceMic,
                settings.VoiceOut, settings.VoiceSounds, string.Join("|", settings.Bots.Select(b => b.Name)), string.Join("|", mics), string.Join("|", outputs));
        }
    }

    static readonly int[] Paces = { 70, 80, 90, 100, 110, 120, 130, 140, 150 };

    // A voice as it is listed: its name, and how it speaks. af_bella is Bella, an American woman.
    public static string Voiced(string id)
    {
        string called = char.ToUpperInvariant(id[3]) + id.Substring(4);
        return called + ", " + (id[0] == 'a' ? (id[1] == 'f' ? Lang.T("American woman") : Lang.T("American man")) : id[1] == 'f' ? Lang.T("British woman") : Lang.T("British man"));
    }

    static string Tongue(string code)
    {
        switch (code)
        {
            case "auto": return Lang.T("Found out by itself");
            case "el": return "Ελληνικά"; case "en": return "English"; case "de": return "Deutsch"; case "fr": return "Français"; case "es": return "Español";
            case "it": return "Italiano"; case "pt": return "Português"; case "nl": return "Nederlands"; case "pl": return "Polski"; case "tr": return "Türkçe";
            case "ru": return "Русский"; case "uk": return "Українська"; case "bg": return "Български"; case "ro": return "Română"; case "sv": return "Svenska";
            case "ja": return "日本語"; case "zh": return "中文";
        }
        return code;
    }

    void Fill()
    {
        filling = true;
        server.Text = settings.Hearing;
        words.Text = settings.VoiceWords;
        hotkey.Text = settings.VoiceKey;
        name.Text = settings.VoiceName;
        voice.ItemsSource = Mouth.Voices.Select(Voiced).ToArray();
        voice.SelectedIndex = Math.Max(0, Array.IndexOf(Mouth.Voices, settings.VoiceVoice));
        pace.ItemsSource = Paces.Select(p => p + " %").ToArray();
        pace.SelectedIndex = Enumerable.Range(0, Paces.Length).OrderBy(i => Math.Abs(Paces[i] - settings.VoicePace)).First();
        aloud.IsChecked = settings.VoiceAloud;
        aloudAll.IsChecked = settings.VoiceAloudAll;
        aloudAll.IsEnabled = settings.VoiceAloud;      // "also" is nothing by itself
        hold.IsChecked = settings.VoiceHold;
        sounds.IsChecked = settings.VoiceSounds;
        language.ItemsSource = Settings.VoiceLanguages.Select(Tongue).ToArray();
        language.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.VoiceLanguages, settings.VoiceLanguage));
        second.ItemsSource = new[] { Lang.T("None") }.Concat(Settings.VoiceLanguages.Skip(1).Select(Tongue)).ToArray();
        Both();
        string[] bots = settings.Bots.Where(b => b != settings.Spoken).Select(b => b.Name).ToArray();      // that one is the first entry
        bot.ItemsSource = new[] { Lang.T("The voice chat ({0})", (settings.Spoken ?? settings.Bots[0]).Name) }.Concat(bots).ToArray();
        bot.SelectedIndex = Math.Max(0, Array.IndexOf(bots, settings.VoiceBot) + 1);
        Listed(mic, mics, settings.VoiceMic, Lang.T("The one that Windows uses"));
        Listed(output, outputs, settings.VoiceOut, Lang.T("The one that Windows uses"));
        filling = false;
        seen = Mark;
    }

    // The second language as it is set. Where the usual one is found out by itself, there is no second one to choose.
    void Both()
    {
        bool was = filling;
        filling = true;
        second.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.VoiceLanguages, settings.VoiceSecond));
        second.IsEnabled = settings.VoiceLanguage != "auto";
        filling = was;
    }

    static void Listed(ComboBox box, string[] names, string chosen, string first)
    {
        var all = new[] { first }.Concat(names).ToList();
        int at = chosen.Length == 0 ? 0 : Array.IndexOf(names, chosen) + 1;
        if (at == 0 && chosen.Length > 0) { all.Add(Gone(chosen)); at = all.Count - 1; }
        box.ItemsSource = all;
        box.SelectedIndex = at;
    }

    // Called every one and a half seconds while the window is open.
    public void Look()
    {
        if (gone) return;
        bool installed = links.Installed();
        bool speaks = links.Speaks();
        Card.Show(settings.Hearing, installed, installed && links.Running(), installed ? links.Version() : "", speaks, speaks ? links.Said() : "");
        install.IsEnabled = !installed;
        here.Text = installed ? Lang.T("It is here.") : Lang.T("Not here yet.");
        voiceInstall.IsEnabled = !speaks;
        voiceTest.IsEnabled = speaks && !testing;
        there.Text = speaks ? Lang.T("It is here.") : Lang.T("Not here yet.");
        // Windows is asked for its microphones and loudspeakers beside the window: while its audio service is stuck it does not answer.
        if (tick++ % 2 == 0 && !listing && !testing)
        {
            listing = true;
            Task.Run(() =>
            {
                string[] m = null, o = null;
                try { m = Mic.Names(); o = Sound.Names(); }
                finally { ui.Post(_ => { listing = false; if (m != null && o != null && !gone) { mics = m; outputs = o; Follow(); } }, null); }
            });
        }
        Follow();
    }

    // The settings file was edited, a bot was renamed, or a microphone was plugged in: the page follows, unless something is being
    // typed or a list is open.
    void Follow()
    {
        if (seen == Mark || server.IsKeyboardFocused || words.IsKeyboardFocused || name.IsKeyboardFocused || voice.IsDropDownOpen || pace.IsDropDownOpen || mic.IsDropDownOpen || output.IsDropDownOpen || bot.IsDropDownOpen || language.IsDropDownOpen || second.IsDropDownOpen) return;
        Fill();
    }

    // Saves what was typed. An address that cannot be one is said and not kept.
    public void Keep()
    {
        if (gone) return;
        string typed = server.Text.Trim(), at = typed.Length == 0 ? "" : Settings.Address(typed, 8080), known = words.Text.Trim();
        string called = string.Join(" ", name.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        if (called != settings.VoiceName) { settings.VoiceName = called; Save(); links.Named(); }
        if (name.Text != called && !name.IsKeyboardFocused) name.Text = called;       // the box shows the name as it is kept
        if (at == null) { Say(Lang.T("Give the address like 192.168.1.20:8080."), true); return; }
        if (at == settings.Hearing && known == settings.VoiceWords) return;
        settings.Hearing = at;
        settings.VoiceWords = known;
        Say("", false);
        Save();
        Look();
    }

    void Key(string keys)
    {
        if (keys.Length > 0 && settings.Bots.Any(b => b.Hotkey == keys)) { Say(Lang.T("A bot has the shortcut {0} already.", keys), true); return; }
        if (keys.Length > 0 && settings.ShotKey == keys) { Say(Lang.T("The shortcut {0} takes a screenshot already.", keys), true); return; }
        hotkey.Text = keys;
        if (settings.VoiceKey == keys) return;
        settings.VoiceKey = keys;
        Say(keys.Length > 0 ? Lang.T("Hold {0} in any program, speak, and let go.", keys) : "", false);
        Save();
        links.Rekey();
    }

    // Records three seconds and plays them back. The chosen microphone and output, as the tray uses them.
    async void TestMic()
    {
        if (testing) return;
        testing = true;
        micTest.IsEnabled = outTest.IsEnabled = voiceTest.IsEnabled = false;
        level.Value = 0;
        string wanted = settings.VoiceMic, into = settings.VoiceOut, why = null, with = null, played = null;
        byte[] wav = null;
        int spoken = 0;
        Ui.Tone.Say(says, Lang.T("Speak now: it records for three seconds."), false);
        Task work = Task.Run(() =>
        {
            string w;
            Mic m = Mic.Start(out w, null, wanted);
            why = w;
            if (m == null) return;
            with = m.Name;
            Thread.Sleep(3000);
            double seconds;
            wav = m.Stop(out seconds, out spoken);
            if (wav == null) return;
            int loud = Mic.Loudest(wav);
            ui.Post(_ => { if (gone) return; level.Value = loud; Ui.Tone.Say(says, Lang.T("Playing it back"), false); }, null);
            played = Sound.Play(wav.Skip(44).ToArray(), Mic.Rate, into);
        });
        // Windows is waited for only so long: while its audio service is stuck, the call does not come back.
        bool stuck = await Task.WhenAny(work, Task.Delay(12000)) != work;
        if (gone) return;
        testing = false;
        micTest.IsEnabled = outTest.IsEnabled = true;
        voiceTest.IsEnabled = links.Speaks();
        string other = with == null ? "" : " " + Lang.T("Recorded with {0}: the chosen one did not open.", with);
        if (stuck) Ui.Tone.Say(says, Lang.T("Windows does not open the microphone: its audio service does not answer."), true);
        else if (why != null) Ui.Tone.Say(says, why, true);
        else if (wav == null) Ui.Tone.Say(says, Lang.T("Nothing was recorded."), true);
        else if (played != null) Ui.Tone.Say(says, played, true);
        else if (spoken < 200) Ui.Tone.Say(says, Lang.T("Only silence came from it. Is it the right microphone, and is it switched on?") + other, true);
        else Ui.Tone.Say(says, Lang.T("It hears you. The bar shows how loud the loudest moment was.") + other, false);
    }

    // Windows asks for administrator rights itself. Said no to, nothing is restarted.
    async void Restart()
    {
        if (testing) return;
        testing = true;
        micTest.IsEnabled = outTest.IsEnabled = restart.IsEnabled = voiceTest.IsEnabled = false;
        Ui.Tone.Say(outSays, Lang.T("Restarting the Windows sound service"), false);
        string wrong = await Task.Run(() => Sound.Restart());
        if (gone) return;
        testing = false;
        micTest.IsEnabled = outTest.IsEnabled = restart.IsEnabled = true;
        Ui.Tone.Say(outSays, wrong ?? Lang.T("The Windows sound service was restarted."), wrong != null);
        Look();
    }

    // What the voice says of itself. A name in other letters than it can read is left out.
    public static string Sample(string called)
    {
        return (Wording.Plain(called).Length > 0 ? "Hi, this is " + called + ". " : "Hi. ") + "This is how I sound when I read an answer to you.";
    }

    // Says a sentence with the chosen voice, at the chosen speed and on the chosen output.
    void TestVoice()
    {
        if (testing) return;
        Keep();
        testing = true;
        micTest.IsEnabled = outTest.IsEnabled = voiceTest.IsEnabled = false;
        Ui.Tone.Say(outSays, Lang.T("Speaking…"), false);
        string text = Sample(settings.Called);
        Func<string, string> say = links.Try;
        Task.Run(() =>
        {
            string wrong = say(text);
            ui.Post(_ =>
            {
                if (gone) return;
                testing = false;
                micTest.IsEnabled = outTest.IsEnabled = true;
                Ui.Tone.Say(outSays, wrong ?? Lang.T("That is how it sounds."), wrong != null);
                Look();
            }, null);
        });
    }

    async void TestOut()
    {
        if (testing) return;
        testing = true;
        micTest.IsEnabled = outTest.IsEnabled = voiceTest.IsEnabled = false;
        string into = settings.VoiceOut, wrong = null;
        Ui.Tone.Say(outSays, Lang.T("Playing a sound"), false);
        Task work = Task.Run(() => { wrong = Sound.Play(Sound.Ding, Sound.Rate, into); });
        bool stuck = await Task.WhenAny(work, Task.Delay(6000)) != work;
        if (gone) return;
        testing = false;
        micTest.IsEnabled = outTest.IsEnabled = true;
        voiceTest.IsEnabled = links.Speaks();
        if (stuck) Ui.Tone.Say(outSays, Lang.T("Windows does not open the sound output: its audio service does not answer."), true);
        else if (wrong != null) Ui.Tone.Say(outSays, wrong, true);
        else Ui.Tone.Say(outSays, Lang.T("A sound was played there."), false);
    }
}
