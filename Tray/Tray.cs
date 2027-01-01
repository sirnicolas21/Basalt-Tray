using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

enum State { Stopped, Updating, Starting, Idle, Loading, Loaded, Paused }

class Tray : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "BasaltTray";

    readonly string root, data;     // data: where the settings and logs are. Not the Basalt folder when that is under Program Files
    readonly NotifyIcon icon = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Ui.TrayMenu menu;
    readonly Ui.Entry version, status, open, startStop, restart, free, pause, copyKey, autostart, asService, autoupdate, autorenew, configure, manage, combItem, farItem, askItem, voiceItem, shotItem, botsItem, rollback, renew, log, about, exit;
    readonly System.Windows.Controls.Separator gap = new System.Windows.Controls.Separator();
    readonly SynchronizationContext ui;
    readonly Server server;
    readonly Service service;
    readonly Updater updater;
    readonly ModelPack pack;
    readonly Settings settings;
    readonly Overlay overlay;
    readonly Honeycomb comb;
    readonly Ear ear;               // this PC's own speech program
    readonly Mouth mouth;           // and its own voice
    AskWindow reader;               // the window whose answer it read last
    Ui.Toast toast;                 // the note by the mouse: the microphone is open, or the voice says an answer that no window shows. Made when first needed
    AskWindow voice;                // the conversation with the Voice bot. It stays while the tray runs, and its window is seen only when asked for
    string waits, asked = "";       // what becomes of a question in it while its window is away, and the question: the note says both
    Mouth.Heard phrase;             // what the voice says of its answer now, for the note
    readonly System.Windows.Forms.Timer reading = new System.Windows.Forms.Timer { Interval = 40 };     // moves the note on to the word that is said
    string hearing;                 // what the bar says while the microphone is open, or null
    Color hearingInk;
    volatile Mic recording;         // the microphone, while it is open
    bool silent;                    // the microphone was open the last time, and nobody spoke
    Task<Mic> opening;              // Windows is opening the microphone: a call that does not come back while its audio service is stuck
    State state = State.Stopped;
    bool wantPause, polling, busy;
    string balloonLink;
    Action balloonDoes;
    Job job;         // the background work that runs now, or ran last
    SettingsWindow window;
    ModelsWindow models;
    ServersWindow others;
    readonly List<AskWindow> asks = new List<AskWindow>();      // Quick ask: one window, and one more with a terminal
    internal static Func<System.Threading.Tasks.Task<string>> Selected = Selection.Copy;        // the tests leave the user's own programs alone
    BotsWindow botsWindow;
    AboutWindow aboutWindow;
    readonly Hotkey hotkeys;
    readonly Signals signals;
    string taken = "";      // the shortcuts that another program has, as they were last told
    string untaken = "";    // and the one for a screenshot, when it is one of them
    bool unshot;             // the shortcut for a screenshot is one of them
    bool shooting;           // a screenshot is about to open
    string told;             // what the note by the mouse says of a screenshot, for a moment
    Color toldInk;
    Action tells;            // and what a click on that does
    bool picking;            // the selected text is being fetched
    volatile Settings.Remote keyFine;       // the other PC whose key was taken
    bool quitting, repeating;
    bool owed;       // this PC's Basalt is to be started after the job that runs: the tray turned back to it meanwhile
    bool idled;      // the job that runs has stopped Basalt as a Windows service, and starts it again at its end
    long pauseAsked; // when a pause was asked for here, in TickCount64. 0: it was not, or it is done
    long answeredAt; // when the other PC last answered, in TickCount64. 0: not yet
    int forgetPause = 120000;   // out of reach for so long, in ms, and a pause that was asked for here is another PC's own matter again
    int missed;      // looks in a row that another PC's Basalt did not answer
    int loading;     // percent of the model that is loaded, while it loads
    readonly System.Windows.Forms.Timer soon = new System.Windows.Forms.Timer { Interval = 500 };      // the next look while the model loads
    readonly List<Question> questions = new List<Question>();     // the questions that are open now
    bool trial;      // just updated, and the new version has not answered yet
    string look;     // the language and theme that are in use
    readonly string was;            // the version of BasaltTray that this one took the place of a moment ago, or null
    readonly bool stayed;           // a newer one did not start a moment ago, and this one is back
    Renewal.Found newer;            // the newer BasaltTray that GitHub has, or null
    bool looking, looked;           // it is being asked right now. It has answered since this program started
    string unknown;                 // why it did not answer the last time, or null
    bool searching;                 // the job of the About window's button runs
    string answer;                  // what it came to, while that window is open. Or null
    long lookAt = Environment.TickCount64 + 15000;      // when it is asked again, in TickCount64
    bool offering;                  // the question about the newer one is open
    bool tidied;                    // what the last update left behind is being removed

    // What is to be done after the tray has closed, in its process. Null: nothing.
    public Action Next;

    // root: the Basalt folder, ending in a backslash. from: the folder that this program was moved from a moment ago, or null.
    // asked: the user was asked about Program Files a moment ago. was: the version of BasaltTray that this one took the place of
    // a moment ago, or null. not: the release that should have taken this one's place, and did not start. Or null.
    public Tray(string root, string from = null, bool asked = false, string was = null, string not = null)
    {
        this.root = root;
        this.was = was;
        stayed = not != null;
        data = Place.Open(root);
        bool arrived = from != null && (data != root ? Mover.Arrive(from, data) : Mover.Settled(from, root));
        // A folder that was never set up shows its settings first.
        bool fresh = !File.Exists(Path.Combine(data, "settings.json")) || !File.Exists(Path.Combine(data, "basalt-args.txt"));
        settings = new Settings(data);
        // The models stayed where they were, or lie beside the program.
        string left = Path.Combine(arrived ? from : root, "models");
        if (data != root && settings.ModelFolder.Length == 0 && !settings.Unread && Directory.Exists(left)) { settings.ModelFolder = left; settings.Save(); }
        Look();                                 // before the first window is made
        menu = new Ui.TrayMenu();
        ui = new WindowsFormsSynchronizationContext();
        service = new Service(root);
        server = new Server(root, settings, service);
        server.Follow(settings.Active);
        updater = new Updater(root) { Hand = Place.Kept(root) ? Hand : null };
        pack = new ModelPack(root, settings);
        overlay = new Overlay(server, settings) { Whole = menu };
        comb = new Honeycomb(settings, menu, overlay);
        ear = new Ear(data, settings);
        mouth = new Mouth(data, settings);
        mouth.Changed += () => Later(() =>
        {
            Badges();
            if (mouth.Speaking) return;
            phrase = null;
            if (voice == null || !voice.Answering) waits = null;
            Noted();
        });
        mouth.Saying = h => Later(() => Phrase(h));
        reading.Tick += (s, e) => Noted();
        mouth.Fault = e => Later(() => Faults.Note(e));
        // What cannot be heard is shown: the conversation that is kept away comes.
        mouth.Wrong = why => Later(() => { if (quitting) return; Balloon(why, ToolTipIcon.Warning); });
        mouth.Unsaid = () => Later(() => { if (!quitting && reader != null && reader == voice) ShowVoice(false); });
        comb.Voice = () => ShowServers(3);
        comb.Helpers = () => ShowServers(1);
        comb.Talk = held =>
        {
            if (picking || quitting || botsWindow != null) return false;
            if (!Hears) { Unheard(); return false; }
            Lit(held);
            return true;
        };
        server.Exited += line => Later(() => OnCrash(line));

        version = new Ui.Entry { Text = "Basalt", IsEnabled = false };
        status = new Ui.Entry { IsEnabled = false };
        open = new Ui.Entry(OpenPage);
        open.FontWeight = System.Windows.FontWeights.SemiBold;
        // While another PC's Basalt is followed, the entry is there only as Cancel, and the others about this PC's own are left out.
        // One that is clicked all the same, in a menu that was open when the tray turned, does nothing.
        startStop = new Ui.Entry(() => { if (busy) Cancel(); else if (server.Remote) return; else if (server.Running) Stop(); else Start(); });
        restart = new Ui.Entry(() => { if (!server.Remote) Again(); });
        free = new Ui.Entry(() => Post("/unload", "{}", Lang.T("Basalt is busy. Try again when the request is done.")));
        pause = new Ui.Entry(TogglePause);
        copyKey = new Ui.Entry(CopyKey);
        autostart = new Ui.Entry(() => SetAutostart(!autostart.IsChecked));
        asService = new Ui.Entry(ToggleService);
        autoupdate = new Ui.Entry(() => { settings.UpdateOnStart = !settings.UpdateOnStart; settings.Save(); });
        autorenew = new Ui.Entry(() => { settings.TrayUpdates = settings.TrayUpdates == Renewal.OnStart ? Renewal.Tell : Renewal.OnStart; settings.Save(); });
        renew = new Ui.Entry(Offer);
        renew.FontWeight = System.Windows.FontWeights.SemiBold;
        configure = new Ui.Entry(() => ShowSettings(false));
        manage = new Ui.Entry(ShowModels);
        combItem = new Ui.Entry(() => comb.Toggle());
        farItem = new Ui.Entry(() => ShowServers());
        askItem = new Ui.Entry(() => OpenAsk(settings.Bots[0], "", IntPtr.Zero));
        voiceItem = new Ui.Entry(() => ShowVoice(true));
        shotItem = new Ui.Entry(() => Shoot(300));      // once the menu is gone from the screen
        // The bots, at the one that Quick ask shows now. Its window closes for that, as with its own link, unless a command runs in its terminal.
        botsItem = new Ui.Entry(() => { AskWindow seen = asks.LastOrDefault(w => w.IsVisible); Settings.Bot at = seen != null ? seen.Bot : settings.Bots[0]; if (Unasked()) ShowBots(at); });
        rollback = new Ui.Entry(() => { if (server.Remote) return; bool was = server.Running; Stop(); GoBack(null, was); });
        log = new Ui.Entry(ShowLog);
        about = new Ui.Entry(ShowAbout);
        exit = new Ui.Entry(Quit);
        // null: a line between two groups.
        foreach (System.Windows.Controls.Control c in new System.Windows.Controls.Control[] {
            version, status, renew, null,
            open, askItem, voiceItem, shotItem, copyKey, log, null,
            free, pause, overlay.Menu, combItem, null,
            startStop, restart, gap,
            farItem, manage, botsItem, configure, autostart, asService, autoupdate, autorenew, rollback, null, about, exit }) menu.Items.Add(c ?? new System.Windows.Controls.Separator());
        Name();
        menu.Opening += () =>
        {
            Name();
            overlay.FillMenu();
            combItem.IsChecked = settings.Comb;
            autostart.IsChecked = AutostartOn();
            // While another PC's Basalt is followed, what is only about this PC's own is left out.
            bool far = server.Remote;
            copyKey.Shown = far ? server.Key.Length > 0 : server.Shared;
            log.Shown = restart.Shown = asService.Shown = autoupdate.Shown = !far;
            autorenew.Shown = Renewal.Able;
            autorenew.IsChecked = settings.TrayUpdates == Renewal.OnStart;
            renew.Shown = newer != null;
            renew.IsEnabled = !busy;
            startStop.Shown = !far || busy;     // it is Cancel while a download runs
            gap.Visibility = startStop.Visibility;
            autoupdate.IsChecked = settings.UpdateOnStart;
            asService.IsChecked = server.AsService;
            asService.IsEnabled = !busy;
            rollback.Shown = !far && updater.Previous != null;
            rollback.IsEnabled = !busy;
        };

        icon.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) menu.Open(); };
        icon.DoubleClick += (s, e) => OpenPage();
        icon.BalloonTipClicked += (s, e) => { if (balloonDoes != null) balloonDoes(); else if (balloonLink != null) Launch(balloonLink); };
        Show(State.Stopped, Lang.T("Stopped"));
        icon.Visible = true;
        settings.Warn = Faults.Warn = t => Balloon(t, ToolTipIcon.Warning);
        if (settings.Broken) settings.Warn(Lang.T("settings.json has a mistake in it, so the defaults are used."));
        Astray();

        // The old autostart.bat made a shortcut. Replace it, or Basalt would start twice.
        if (File.Exists(OldShortcut)) SetAutostart(true);

        signals = new Signals(End);
        hotkeys = new Hotkey(Pressed);
        Rekey();

        timer.Interval = 3000;
        soon.Tick += (s, e) => { soon.Stop(); Poll(); };
        timer.Tick += (s, e) => { if (settings.Reload()) { if (voice != null && !settings.Bots.Contains(voice.Bot)) voice.End(); Relook(); overlay.Reload(); Astray(); Refollow(); Rekey(); } comb.Keep(); ear.Rest(); mouth.Rest(); Badges(); server.Watch(); Poll(); Glance(); };
        timer.Start();
        if (was != null) Later(() => Balloon(Lang.T("BasaltTray was updated from {0} to {1}. Click to see what is new.", was, Renewal.Own), ToolTipIcon.Info, AboutWindow.Home + "/releases"));
        if (stayed)
        {
            if (!settings.Unread) { settings.SkippedTray = not; settings.Save(); }
            Later(() => Balloon(Lang.T("BasaltTray {0} did not start here, so {1} is back. Details are in logs\\update.log.", not.TrimStart('v'), Renewal.Own), ToolTipIcon.Warning));
        }
        if (arrived) Settle(from);
        else if (from != null) Later(() => Balloon(Lang.T("The settings could not be copied from {0}, so nothing was removed there.", from.TrimEnd('\\')), ToolTipIcon.Warning));
        if (Empty) { Show(State.Stopped, Lang.T("Not set up")); Later(() => Welcome(!fresh)); }
        else if (fresh) ShowSettings(true);
        else Begin();
        // Installed by an earlier version, which let it be anywhere.
        if (!fresh && !asked && !server.Remote && server.AsService && !Place.Kept(root)) Later(() => OfferMove(true));
    }

    // Neither Basalt nor its model is here, and no other PC is followed: there is nothing yet that this program could do.
    bool Empty { get { return updater.Installed == null && !pack.Present && settings.Active == null; } }

    // What is it for on this PC? quiet: it was asked before, at an earlier start.
    void Welcome(bool quiet)
    {
        var q = new Question(Lang.T("What should BasaltTray do on this PC?\n\n"
            + "Run Basalt here: installs Basalt and a model in {0}. That takes a recent NVIDIA graphics card. You see the settings first, and nothing is downloaded before you say yes.\n\n"
            + "Follow another PC: shows and controls the Basalt that runs there. Nothing is installed here.", root.TrimEnd('\\')),
            quiet, Lang.T("Run Basalt here"), Lang.T("Not now"), Lang.T("Follow another PC"));
        Wait(q);
        if (quitting || busy || !Empty) return;     // the menu was used meanwhile
        if (q.Other) { ShowServers(); others.Welcome(); }
        else if (q.Yes) ShowSettings(true);
    }

    void Begin()
    {
        // The best moment for a newer BasaltTray: Basalt does not run yet, so nothing is cut off.
        bool own = Renewal.Able && settings.TrayUpdates == Renewal.OnStart && was == null && !stayed;
        if (server.Remote)      // nothing is needed on this PC for that
        {
            Show(State.Starting, Lang.T("Connecting"));
            Poll();
            if (own) Work(Lang.T("Checking for updates"), j => Renewed(j, out bool _) ?? new Outcome(), false);
        }
        else if (own) Work(Lang.T("Checking for updates"), j =>
        {
            Outcome o = Renewed(j, out bool lost);
            return o ?? Prepare(j, settings.UpdateOnStart && !lost, false);      // without GitHub there is nothing newer for Basalt either
        });
        else if (settings.UpdateOnStart) Work(Lang.T("Checking for updates"), j => Prepare(j, true, false));
        else Start();
    }

    // ---- settings ----

    void ShowSettings(bool first)
    {
        if (window != null) { window.Activate(); return; }
        var w = window = new SettingsWindow(root, settings, server, first, () => busy);
        w.Relocate = () => Relocate(w);
        signals.Watch(w);
        w.Closed += (s, e) =>
        {
            window = null;
            if (w.Saved) Apply(w, first);
            else if (first && !quitting && !Empty) Begin();
        };
        w.Show();
    }

    // What this PC's Basalt would be started with now, its key included.
    string Now()
    {
        string key = "";
        try { if (server.Shared) key = Server.KeyIn(server.KeyFile); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        return server.Command() + "\n" + key;
    }

    void Apply(SettingsWindow w, bool first)
    {
        bool running = server.Running, shared = server.Shared;
        string before = Now();
        int port = server.Port;
        try { w.Store(); }
        catch (Exception e)
        {
            if (!(e is IOException || e is UnauthorizedAccessException)) throw;
            Balloon(Lang.T("The settings could not be saved.") + " " + e.Message, ToolTipIcon.Error);
            return;
        }
        Relook();
        overlay.Reload();
        Refollow();         // another folder's settings may have brought its servers along
        Rekey();            // and its bots
        if (server.Shared && (first || !shared || port != server.Port) && !Firewall.Open(server.Port)
            && Ask(Lang.T("Windows Firewall does not let other devices reach port {0} yet.\n\n"
                + "Add the rule now? Windows asks for permission. Devices on the same network can then connect, with the key.", server.Port))
            && !Firewall.Add(server.Port))
            Balloon(Lang.T("The firewall rule was not added, so other devices cannot connect yet."), ToolTipIcon.Warning);
        if (quitting) return;       // Exit was chosen while that question was open: nothing is started any more
        if (first) { Begin(); return; }
        if (!running || before == Now()) return;
        // A download took over since OK was pressed, or this PC's Basalt runs no more.
        if (busy || !server.Running) { Balloon(Lang.T("Saved. Basalt uses the new settings when it starts the next time."), ToolTipIcon.Info); return; }
        if (Ask(Lang.T("Restart Basalt now to use the new settings?\n\nA request that is running would be cut off."))) Again();
    }

    // Stops this PC's Basalt and starts it again. While another PC's is followed, that is the Windows service alone:
    // the tray itself runs none here then, and the status stays the other PC's.
    void Again()
    {
        string not = server.Give();     // before it is stopped: without the permission it goes on as it was
        if (not != null) { Balloon(not, ToolTipIcon.Warning); return; }
        if (!server.Remote) { Stop(); Start(); return; }
        if (!server.AsService) return;
        server.Stop();
        string problem = server.Start();
        if (problem != null) Balloon(problem, ToolTipIcon.Error);
    }

    // settings.json names a server to follow that is not on its list. Said once: Basalt on this PC is followed in its place.
    void Astray()
    {
        string named = settings.Stray;
        if (named == null) return;
        settings.Stray = null;
        Balloon(Lang.T("settings.json follows {0}, which is not on its list of servers. So the tray follows Basalt on this PC.",
            named.Length > 60 ? named.Substring(0, 60) + "…" : named), ToolTipIcon.Warning);
    }

    // ---- models ----

    void ShowModels()
    {
        if (models != null)
        {
            if (models.WindowState == System.Windows.WindowState.Minimized) models.WindowState = System.Windows.WindowState.Normal;
            models.Activate();
            return;
        }
        var w = models = new ModelsWindow(root, settings) { Busy = () => busy, Download = Download, Use = Use, Cancel = () => { if (busy) job.Cancelled = true; } };
        signals.Watch(w);
        w.Closed += (s, e) => models = null;
        w.Show();
    }

    // ---- servers ----

    void ShowServers(int page = 0)
    {
        if (others != null)
        {
            if (others.WindowState == System.Windows.WindowState.Minimized) others.WindowState = System.Windows.WindowState.Normal;
            if (page > 0) others.Page = page;
            others.Activate();
            return;
        }
        var w = others = new ServersWindow(settings, server, page) { Follow = Follow, Shots = new ShotPage.Links { Rekey = Rekey, Take = () => Shoot(), Held = () => settings.ShotKey.Length > 0 && !unshot,
                Rest = on => { if (on) hotkeys.Use(new string[0]); else if (!quitting) Rekey(); } },
            Voice = new VoicePage.Links { Install = Voice, Installed = () => ear.Installed, Version = () => ear.Version, Running = () => ear.Running, Rekey = Rekey,
            Speech = Speaker, Speaks = () => mouth.Installed, Said = () => mouth.Version, Try = mouth.Try, Named = Name }, Changed = Refollow, Kept = () => { if (botsWindow != null) botsWindow.Ask(); } };
        signals.Watch(w);
        w.Closed += (s, e) => others = null;
        w.Show();
    }

    void ShowAbout()
    {
        if (aboutWindow != null) { aboutWindow.Activate(); return; }
        var w = aboutWindow = new AboutWindow(updater.Installed) { Check = Search };
        answer = null;
        signals.Watch(w);
        w.Closed += (s, e) => aboutWindow = null;
        if (Renewal.Able && !looked && settings.TrayUpdates != Renewal.Off) AskGitHub(); else Tell();
        w.Show();
    }

    // ---- quick ask ----

    // Takes the shortcuts that the bots have. What another program holds already is told once.
    void Rekey()
    {
        // After the bots' comes the one that only listens, and then the one that takes a screenshot.
        List<string> lost = hotkeys.Use(settings.Bots.Select(b => b.Hotkey).Concat(new[] { settings.VoiceKey, settings.ShotKey }).ToArray());
        unshot = settings.ShotKey.Length > 0 && lost.Remove(settings.ShotKey);
        string not = string.Join(", ", lost), shot = unshot ? settings.ShotKey : "";
        // Each of the two is told when it is new, and both in one where both are. PrintScreen is what every screenshot program
        // wants, and only one can have it.
        bool bots = not != taken && not.Length > 0, shots = shot != untaken && shot.Length > 0;
        string say = (bots ? Lang.T("Another program has the shortcut {0}. Pick another one under Quick ask, Bots….", not) : "") + (bots && shots ? " " : "")
            + (shots ? Lang.T("Another program has the shortcut {0}. Exit that program, or pick another shortcut under Servers, Screenshots.", shot) : "");
        if (say.Length > 0) Balloon(say, ToolTipIcon.Warning, null, shots ? () => ShowServers(4) : (Action)null);
        taken = not;
        untaken = shot;
        Name();
    }

    // A bot's shortcut, in any program. In front of the user the window is closed by it.
    async void Pressed(int which)
    {
        // The one for a screenshot, which is taken whatever else goes on.
        if (which == settings.Bots.Count + 1) { Shoot(); return; }
        if (picking || quitting || botsWindow != null || which > settings.Bots.Count) return;
        if (which == settings.Bots.Count) { if (Hears) Lit(KeysDown); else Unheard(); return; }      // the shortcut that only listens
        picking = true;
        try
        {
            Settings.Bot bot = settings.Bots[which];
            IntPtr from = Native.GetForegroundWindow();
            // Held down, the shortcut is a microphone button. Pressed, or held with nothing said, it is what it was.
            string said = settings.VoiceHold ? await Listen(KeysDown, 350) : null;
            if (quitting) return;
            if (said != null) { if (said.Length > 0) await Spoken(bot, said, from); return; }
            // The Voice bot's conversation is there all the time: its shortcut brings it, and puts it away when it is in front.
            if (bot.Kind == Settings.Voice) { if (voice != null && voice.IsVisible && voice.Handle == from) voice.Close(); else ShowVoice(true); return; }
            AskWindow open = Asked(bot);
            // The one with the terminal, behind other windows, is gone back to by OpenAsk.
            if (open != null && (open.Handle == from || bot.Kind != Settings.Terminal))
            {
                // A command that runs in its terminal would end with the window: the first press only says so there.
                if (!open.MayClose()) return;
                bool front = open.Handle == from, same = open.Bot == bot || bot.Kind == Settings.Terminal;
                open.Close();
                if (front && same) return;
                if (front) from = IntPtr.Zero;      // the text of a window that is gone now
            }
            string text = from == IntPtr.Zero ? "" : await Selected();
            if (!quitting) OpenAsk(bot, text, from);
        }
        finally { picking = false; }
    }

    // said: what was spoken into the microphone for it, which is its first question.
    // shot: makes the screenshot that it is asked about, and ask: what it is asked.
    void OpenAsk(Settings.Bot bot, string text, IntPtr from, string said = "", bool voiced = false, Func<byte[]> shot = null, string ask = null)
    {
        if (botsWindow != null) { botsWindow.Activate(); return; }
        // The Voice bot has one conversation, and that is there already.
        if (bot.Kind == Settings.Voice) { ShowVoice(true); return; }
        if (!Room(null, bot, text)) return;
        AskWindow w = Made(bot, text, from, said, voiced, false);
        if (shot != null) w.Take(shot, ask);
        w.Show();
    }

    // kept: the conversation stays, and its window is only put away when it is closed.
    AskWindow Made(Settings.Bot bot, string text, IntPtr from, string said, bool voiced, bool kept)
    {
        var w = new AskWindow(settings, server, bot, text, from) { Failed = t => { if (!quitting) Balloon(t, ToolTipIcon.Warning); }, Spoken = said,
            Hush = () => Silence(false), Voiced = voiced, Kept = kept };
        // Esc ends the voice in the window whose answer it reads, and closes the other one as ever.
        w.Aloud = sentence => { reader = w; mouth.Say(sentence); };
        w.Speaking = () => reader == w && mouth.Speaking;
        asks.Add(w);
        signals.Watch(w);
        w.Setup = () => { Settings.Bot at = w.Bot; if (Unasked()) ShowBots(at); };
        w.May = b => Picked(w, b);
        // With the conversation that stays, what the note said of it ends too.
        w.Closed += (s, e) => { asks.Remove(w); if (voice != w) return; voice = null; waits = null; phrase = null; asked = ""; Noted(); };
        w.Deactivated += (s, e) => { if (w.Bot.Kind == Settings.Terminal) Lift(w, true); };
        return w;
    }

    // Another bot was picked in a window. False: the window stays with its own, and the other bot has its own window.
    bool Picked(AskWindow w, Settings.Bot b)
    {
        // The Voice bot has its one conversation, and that one goes on to no other bot.
        // What was typed for the other bot goes along, unless something is typed there.
        if (b.Kind == Settings.Voice) { string typed = w.Draft; Later(() => { w.Close(); ShowVoice(true); if (voice != null && voice.Draft.Length == 0) voice.Draft = typed; }); return false; }
        if (w.Kept) { Later(() => { w.Close(); OpenAsk(b, "", IntPtr.Zero); }); return false; }
        return Room(w, b, "");
    }

    // The conversation with the Voice bot, made when it is first needed. Null: there is no such bot, or the bots are being changed.
    AskWindow Voiced()
    {
        Settings.Bot bot = settings.Spoken;
        if (bot == null || botsWindow != null || quitting) return null;
        if (voice != null) return voice;
        AskWindow w = voice = Made(bot, "", IntPtr.Zero, "", false, true);
        // While its window is away, the note by the mouse says what becomes of the question.
        w.Told = t =>
        {
            if (voice != w) return;
            // After the answer has come, the last of it stays until the voice begins with it.
            string now = w.IsVisible ? null : w.Answering && t.Length > 0 ? t : mouth.Speaking ? waits : null;
            if (now == waits) return;       // it says the same many times a second while the model thinks
            waits = now;
            Noted();
        };
        // An answer that cannot be heard is shown: the window comes, and does not take the keyboard.
        w.Unheard = () => { if (voice == w && !quitting) ShowVoice(false); };
        // Shown, the window says it all. What is typed there is no question that the note quotes later.
        w.IsVisibleChanged += (s, e) => { if (voice != w || !w.IsVisible) return; waits = null; phrase = null; asked = ""; Noted(); };
        return w;
    }

    // Shows that conversation. front: it takes the keyboard, as when the user asked for it.
    void ShowVoice(bool front)
    {
        AskWindow w = Voiced();
        if (w == null) { if (botsWindow != null) botsWindow.Activate(); return; }
        if (!w.IsVisible) { w.ShowActivated = front; w.Show(); if (!front) Native.KeepOnTop(w.Handle); }      // over the other windows, without the keyboard
        if (front) w.Bring();
    }

    // A piece of an answer begins to sound. Of one that a window shows, the window has the words.
    void Phrase(Mouth.Heard h)
    {
        phrase = h != null && reader != null && reader == voice && !voice.IsVisible ? h : null;
        Noted();
    }

    // What the note by the mouse says: that the microphone is open, before all. Then the sentence that the voice says of an
    // answer which no window shows, with the word that it is at. Then what becomes of a question there.
    void Noted()
    {
        // Not while a screenshot waits for the note to be gone from the screen.
        if (quitting || shooting) return;
        Mouth.Heard said = hearing == null ? phrase : null;
        if (said == null || said.Beats == null || said.Beats.Count == 0) reading.Stop();
        if (hearing != null) Note.Say(hearing, hearingInk);
        else if (told != null) Note.Say(told, toldInk, null, tells == null ? (Action)null : () => { Action does = tells; told = null; tells = null; Noted(); does(); });
        else if (said != null && said.Beats != null && said.Beats.Count > 0)
        {
            // The word that began last: it stays through the pause behind it. After the sound: all of them are said.
            long at = Environment.TickCount64 - System.Threading.Volatile.Read(ref said.At);
            int now = -1;
            while (now + 1 < said.Beats.Count && said.Beats[now + 1].From <= at) now++;
            if (at >= said.Ms) now = said.Beats.Count;
            Note.Read(said.Beats, now, Comb.HeatAt(.64, 1));
            reading.Start();
        }
        else if (waits != null) Note.Say(waits, ColorOf(State.Starting), asked.Length == 0 ? null : "“" + (asked.Length > 60 ? asked.Substring(0, 60) + "…" : asked) + "”");
        else if (toast != null) toast.Hide();
    }

    // On the honeycomb that floats, the note stands under it and not over its cells.
    Ui.Toast Note
    {
        get
        {
            if (toast == null)
                toast = new Ui.Toast { Beside = at => { if (!settings.Comb) return null; Rectangle r = Native.Area(comb.Handle); return r.Contains(at) ? r : (Rectangle?)null; } };
            return toast;
        }
    }

    // A word by the mouse for a moment, on what became of a screenshot. does: what a click on it does, for which it waits
    // where it is.
    void Remark(string words, Color ink, Action does = null)
    {
        told = words;
        toldInk = ink;
        tells = does;
        Noted();
        // Back on the tray's own thread, from wherever the wait ends. What went wrong is there to be read for longer.
        Task.Delay(does != null || ink == Red ? 6000 : 2000).ContinueWith(_ => Later(() => { if (told != words) return; told = null; tells = null; Noted(); }));
    }

    // ---- screenshots ----

    // Takes one: the screen stands still as it is now, and a part of it is picked. after: ms to wait first.
    void Shoot(int after = 0)
    {
        if (quitting || shooting || Shot.Now != null) return;
        // The tray's own note is not what a picture is wanted of. Windows takes a moment to draw the screen without it.
        if (toast != null && toast.Shown) { told = null; tells = null; toast.Hide(); after = Math.Max(after, 60); }
        if (after == 0) { Stand(); return; }
        shooting = true;
        // Back on the tray's own thread, from wherever the wait ends.
        Task.Delay(after).ContinueWith(_ => Later(() => { shooting = false; Stand(); }));
    }

    // Reads the screen and shows it standing still.
    void Stand()
    {
        if (quitting || Shot.Now != null) return;
        Shot s = Shot.Take(settings.ShotColour);
        if (s == null) { Remark(Lang.T("Windows does not show the screen now."), Red); return; }
        s.Done = Took;
        // The colour that was drawn with is the one for the next time.
        s.Ended += () => { string ink = Shot.Hex(s.Ink); if (ink != settings.ShotColour && !quitting) { settings.ShotColour = ink; settings.Save(true); } };
        try { Veil.Open(s); }
        catch { s.Close(); throw; }
    }

    // What becomes of the part that was picked.
    void Took(Shot.Job job, System.Windows.Media.Imaging.BitmapSource picture)
    {
        if (picture == null || quitting) return;
        Color fine = Color.FromArgb(112, 214, 138);
        if (job == Shot.Job.Copy)
        {
            try { Shot.Copy(picture); Remark(Lang.T("Copied."), fine); }
            catch (System.Runtime.InteropServices.ExternalException) { Remark(Lang.T("Another program holds the clipboard."), Red); }
        }
        else if (job == Shot.Job.Save)
        {
            string folder = settings.Shots;
            DateTime at = DateTime.Now;
            // A whole screen takes a moment to pack.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string file = null, wrong = null;
                try { file = Shot.Keep(Shot.Png(picture), folder, at); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException) { wrong = e.Message; }
                Later(() =>
                {
                    if (file != null) { Remark(Lang.T("Saved {0}. Click to see it in its folder.", Path.GetFileName(file)), fine, () => Reveal(file)); return; }
                    // The part that was picked is gone from the screen: the clipboard keeps it.
                    bool kept = true;
                    try { Shot.Copy(picture); } catch (System.Runtime.InteropServices.ExternalException) { kept = false; }
                    Remark(Lang.T("The screenshot could not be saved:") + " " + wrong + (kept ? " " + Lang.T("It is on the clipboard.") : ""), Red);
                });
            });
        }
        else if (botsWindow != null)
        {
            // No bot is asked while the bots are being changed: the clipboard keeps the picture.
            try { Shot.Copy(picture); Remark(Lang.T("The bots are being changed.") + " " + Lang.T("It is on the clipboard."), Red); }
            catch (System.Runtime.InteropServices.ExternalException) { Remark(Lang.T("Another program holds the clipboard."), Red); }
            botsWindow.Activate();
        }
        else OpenAsk(settings.Explainer, "", IntPtr.Zero, "", false, () => Shot.Png(picture), settings.ShotAsk.Length > 0 ? settings.ShotAsk : Lang.T("Explain what this picture shows."));
    }

    // Opens the folder of a file, with the file picked.
    void Reveal(string file)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true }); } catch (Exception e) { Balloon(e.Message, ToolTipIcon.Error); }
    }

    // ---- voice ----

    static readonly Color Red = Color.FromArgb(232, 72, 85);
    const int Said = 200;           // ms: a recording with less of a voice in it than this has nobody speaking
    static readonly int[] holdKeys = { 0x10, 0x11, 0x12, 0x5B, 0x5C };      // Shift, Ctrl, Alt and the two Windows keys
    static bool KeysDown() { return holdKeys.Any(Native.Held); }

    // Something writes down what is said: a speech server on another PC, or this PC's own speech program.
    bool Hears { get { return settings.Hearing.Length > 0 || ear.Installed; } }

    // The note while the microphone is open, with the name that the user gave it. with: another microphone than the chosen one.
    string Listening(string with)
    {
        string called = settings.VoiceName;
        if (called.Length == 0) return with == null ? Lang.T("Honey is listening") : Lang.T("Honey is listening with {0}", with);
        return with == null ? Lang.T("{0} is listening", called) : Lang.T("{0} is listening with {1}", called, with);
    }

    // The two signs at the honeycomb's sides: whether it hears and whether it speaks, and what does that.
    void Badges()
    {
        if (quitting) return;
        comb.Voices(settings.Hearing.Length > 0 ? Lang.T("another PC") : "whisper", recording != null ? 2 : Hears ? 1 : 0,
            "Kokoro", mouth.Speaking ? 2 : !mouth.Installed ? 0 : settings.VoiceAloud ? 1 : -1);
        comb.Helps(settings.Memory != null, settings.Search.Length > 0);
    }

    // There is one voice: when a window has a new question or closes, or the microphone opens, no window goes on reading
    // its answer aloud.
    // mic: the microphone opens, which is the user's doing. Else a window asks something or closes.
    void Silence(bool mic)
    {
        foreach (AskWindow w in asks) w.Quiet(mic);
        mouth.Hush();
    }

    void Unheard() { Balloon(Lang.T("Voice input is not set up yet. Click here to set it up."), ToolTipIcon.Info, null, () => ShowServers(3)); }

    // What the bar, the honeycomb and a note at the foot of the screen say while the microphone is open. Null: no longer.
    void Hearing(string text, Color ink)
    {
        hearing = text;
        hearingInk = ink;
        Noted();
        Show(state, status.Text);
        Badges();
    }

    // A shortcut that is held down, or the honeycomb's light, is a microphone button: what is said until it is let go is the
    // question. Null: it was let go at once, or nothing was said, and it is a press as before. Empty: it was held to speak, and
    // that could not be recorded or written down, which the user was told. Nothing more follows then.
    // wait: for so long, in ms, it has to be held before the microphone opens.
    async Task<string> Listen(Func<bool> held, int wait)
    {
        silent = false;
        if (!Hears) return null;
        for (long end = Environment.TickCount64 + wait; Environment.TickCount64 < end; await Task.Delay(20)) if (!held()) return null;
        if (quitting) return null;
        Silence(true);      // it does not listen to itself
        string far = settings.Hearing, wanted = settings.VoiceMic, known = settings.VoiceWords, tongue = settings.VoiceLanguage, also = settings.VoiceSecond, output = settings.VoiceOut;
        bool sounds = settings.VoiceSounds;
        // Windows opens and closes the microphone on another thread, and is waited for only so long: while its audio service is
        // stuck, such a call does not come back, and the tray must not wait with it. One that is still out is not followed by a second.
        string stuck = Lang.T("Windows does not open the microphone: its audio service does not answer.");
        if (opening != null && !opening.IsCompleted) { Balloon(stuck, ToolTipIcon.Warning); return null; }
        string why = null;
        Task<Mic> open = opening = Task.Run(() =>
        {
            // What Windows said of each microphone is kept, for when none opens or another than the default records.
            var log = new List<string>();
            string w;
            Mic m = Mic.Start(out w, s => log.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + s), wanted);
            why = w;
            try { File.WriteAllLines(Place.Ready(Place.Log(data, "microphone.log")), log); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return m;
        });
        if (await Task.WhenAny(open, Task.Delay(4000)) != open)
        {
            _ = open.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result != null) t.Result.Dispose(); });      // should it open after all
            Balloon(stuck, ToolTipIcon.Warning);
            return "";
        }
        Mic mic = open.Result;
        if (mic == null) { if (!quitting) Balloon(why, ToolTipIcon.Warning); return ""; }
        recording = mic;
        byte[] wav = null;
        double seconds = 0;
        int spoken = 0;
        Task closing;
        try
        {
            if (far.Length == 0) ThreadPool.QueueUserWorkItem(_ => ear.Start());        // it reads its model meanwhile
            if (sounds) Sound.Cue(true, output);
            if (!quitting) Hearing(Listening(mic.Name), Red);
            while (held() && !quitting && mic.Seconds < Mic.Longest) await Task.Delay(30);
        }
        finally { recording = null; closing = Task.Run(() => { wav = mic.Stop(out seconds, out spoken); }); if (sounds && !quitting) Sound.Cue(false, output); }
        if (await Task.WhenAny(closing, Task.Delay(4000)) != closing)
        {
            if (!quitting) { Hearing(null, Red); Balloon(stuck, ToolTipIcon.Warning); }
            return "";
        }
        if (quitting) return null;
        // Held down and nothing said: as if it had only been pressed.
        if (wav == null || spoken < Said) { silent = true; Hearing(null, Red); return null; }
        Hearing(Lang.T("Writing down what you said"), ColorOf(State.Starting));
        string words = null, wrong = null;
        await Task.Run(() =>
        {
            try
            {
                string at = far.Length > 0 ? far : ear.Ready(30000);
                if (at == null) wrong = Lang.T("The speech program did not start. Details are in logs\\voice.log.");
                else words = Speech.Hear(at, "", wav, seconds, tongue, 20000 + (int)(seconds * 2000), known, also);
            }
            catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is System.Text.Json.JsonException) { wrong = Speech.Why(e); }
        });
        if (quitting) return null;
        Hearing(null, Red);
        if (wrong != null) { Balloon(wrong, ToolTipIcon.Warning); return ""; }
        return words.Length > 0 ? words : null;
    }

    // What was said to a bot is its question. The selected text goes with it as it does with a typed one, except to a bot with
    // one job: there, what was said is the text that it works on.
    async Task Spoken(Settings.Bot bot, string said, IntPtr from)
    {
        if (botsWindow != null) { botsWindow.Activate(); return; }
        if (bot.AtOnce) { OpenAsk(bot, said, IntPtr.Zero, "", true); return; }
        if (bot.Kind == Settings.Voice)
        {
            // Its conversation goes on, and no window comes for it: the voice says the answer, and the note by the mouse shows
            // what it says. Without a voice on this PC the window has to show it.
            AskWindow kept = Voiced();
            if (kept == null) return;
            if (!mouth.Installed) ShowVoice(false);
            asked = kept.IsVisible ? "" : said;      // the note quotes it, and the window has it
            kept.Hear(said, false);
            return;
        }
        AskWindow open = Asked(bot);
        if (open != null && open.Bot == bot) { if (bot.Kind == Settings.Terminal) Lift(open, false); open.Hear(said); return; }
        string text = from == IntPtr.Zero || asks.Any(w => w.Handle == from) ? "" : await Selected();
        if (!quitting) OpenAsk(bot, text, from, said);
    }

    // The honeycomb's light is held down, or the shortcut that only listens: the bot that voice is set to is asked.
    async void Lit(Func<bool> held)
    {
        if (picking || quitting || settings.Bots.Count == 0) return;
        picking = true;
        try
        {
            IntPtr from = Native.GetForegroundWindow();
            string said = await Listen(held, 0);
            if (said == null && silent && !quitting) Unsaid();
            if (!string.IsNullOrEmpty(said) && !quitting) await Spoken(settings.Talked, said, from);
        }
        finally { picking = false; comb.Rested(); }
    }

    // The microphone was open and nobody spoke: a note says so for a moment. Without it, it is as if nothing had happened.
    async void Unsaid()
    {
        string note = Lang.T("{0} heard nothing", settings.Called);
        Hearing(note, ColorOf(State.Starting));
        await Task.Delay(2500);
        if (hearing == note && !quitting) Hearing(null, Red);
    }

    // Gets this PC its speech program, after a question. Returns what to tell the user meanwhile.
    string Voice()
    {
        if (ear.Installed) return Lang.T("The speech program is on this PC already.");
        if (busy) return Lang.T("Another job is running. Try again when it is done.");
        Work(Lang.T("Setting up voice input"), ear.Install, false);
        return Lang.T("Voice input is being set up on this PC.");
    }

    // Gets this PC its voice, after a question. Returns what to tell the user meanwhile.
    string Speaker()
    {
        if (mouth.Installed) return Lang.T("The voice is on this PC already.");
        if (busy) return Lang.T("Another job is running. Try again when it is done.");
        Work(Lang.T("Setting up the voice"), mouth.Install, false);
        return Lang.T("The voice is being set up on this PC.");
    }

    // The windows of the other bots lie over all others, or, while the one with the terminal is brought to the front, under that.
    void Lift(AskWindow terminal, bool up) { foreach (AskWindow w in asks) if (w != terminal && w.Topmost != up) w.Topmost = up; }

    // The open window whose place a bot's takes. The one with the terminal is apart: it has a shell in it that is worked with, and
    // stays while another bot is asked something.
    AskWindow Asked(Settings.Bot bot, AskWindow but = null) { return asks.Find(w => w != but && !w.Kept && w.Bot.Kind == Settings.Terminal == (bot.Kind == Settings.Terminal)); }

    // Makes room for a bot, in a new window or in the one that it was picked in. There is one terminal at most: when it is open
    // already, that window comes to the front in place of another one, with the text in its question, and this is false.
    bool Room(AskWindow into, Settings.Bot bot, string text)
    {
        AskWindow open = Asked(bot, into);
        if (open == null) return true;
        if (bot.Kind == Settings.Terminal) { Lift(open, false); open.Bring(text); return false; }
        open.Close();
        return true;
    }

    // Whether a command runs in the terminal.
    bool Working { get { return asks.Any(w => w.Working); } }

    // The bots are changed while none is asked. Says whether all the windows are closed now.
    bool Unasked()
    {
        foreach (AskWindow w in asks) if (!w.MayClose()) { Lift(w, false); w.Bring(); return false; }
        foreach (AskWindow w in asks.ToArray()) w.Close();
        return true;
    }

    void ShowBots(Settings.Bot at)
    {
        if (botsWindow != null) { botsWindow.Activate(); return; }
        var w = botsWindow = new BotsWindow(settings, at) { Servers = () => ShowServers(1) };
        signals.Watch(w);
        // With other bots than before, the conversation that stays would go on with one that is no more.
        w.Closed += (s, e) => { botsWindow = null; if (w.Saved && !quitting) { if (voice != null) voice.End(); Rekey(); } };
        w.Show();
    }

    // Makes this the Basalt that the tray and the overlay follow. Null: this PC's own.
    // Returns what to tell the user, or null when it is not done: they said no, or the server is on the list no more.
    string Follow(Settings.Remote r)
    {
        if (r != null)
        {
            string at = r.Address;
            r = settings.Servers.Find(x => x.Address == at);       // as it is on the list now
            if (r == null) return null;                             // taken off the list meanwhile, in settings.json
        }
        if (r != null && server.Running && !server.AsService
            && !Ask(Lang.T("Follow Basalt on {0}?\n\nBasalt on this PC would be stopped for that. A request that is running here would be cut off.", r.Name))) return null;
        settings.Following = r == null ? "" : r.Address;
        settings.Save();
        Refollow();
        return r == null ? Lang.T("The tray follows Basalt on this PC now.") : Lang.T("The tray follows Basalt on {0} now.", r.Name);
    }

    // After the settings changed: turns to the Basalt that they name, when that is another one than before.
    void Refollow()
    {
        Settings.Remote want = settings.Active, now = server.Far;
        if (want == null ? now == null : want.Same(now)) return;
        if (want != null) server.Leave();       // this PC's own is not needed meanwhile. As a Windows service it goes on.
        server.Follow(want);
        wantPause = false;      // not the trial of a new version: that is about this PC's own Basalt, whenever it starts next
        pauseAsked = 0;
        answeredAt = 0;
        missed = 0;
        keyFine = null;
        overlay.Forget();
        Name();
        if (want != null) { if (!busy) Show(State.Starting, Lang.T("Connecting")); Poll(); return; }
        if (busy) { owed = true; return; }      // the job starts this PC's Basalt when it is done
        if (server.Running) { Show(State.Starting, Lang.T("Checking")); Poll(); return; }
        Show(State.Stopped, Ready ? Lang.T("Stopped") : Lang.T("Not set up"));
        if (Ready) StartServer();
    }

    // ---- models, again ----

    // A download that the user started in the models window. Basalt is not started for it.
    void Download(string repo, string file)
    {
        var chosen = new ModelPack(root, settings, repo, file);
        Work(Lang.T("Downloading {0}", file), chosen.Download, false);
    }

    // Makes this file the model that Basalt runs. Returns what to tell the user, or null when they said no.
    string Use(string repo, string file, Catalog.Model model)
    {
        if (busy) return Lang.T("Basalt is downloading or installing right now. Try again when that is done.");
        if (window != null) return Lang.T("Close the settings window first.");
        bool running = server.Running;      // while another PC's is followed, that is Basalt as a Windows service
        if (running && !Ask(Lang.T("Restart Basalt now with {0}?\n\nA request that is running would be cut off.", file))) return null;
        // The question was open for a while, and the tray menu with it.
        if (busy) return Lang.T("Basalt is downloading or installing right now. Try again when that is done.");
        if (window != null) return Lang.T("Close the settings window first.");
        running = running && server.Running;
        Options o = Options.Parse(server.Args());
        Catalog known = Catalog.Local(root);
        Catalog.Model before = known == null ? null : known.Find(settings.ModelRepo, settings.ModelFile);
        // Another file of the same model keeps the options. Another model gets what Basalt recommends for it.
        bool advised = model != null && (before == null || before.Name != model.Name);
        if (advised)
        {
            if (model.Kv.Length > 0 && Array.IndexOf(model.Kv, o.Kv) < 0) o.Kv = model.Kv[0];
            if (model.Context > 0) o.Context = model.Context.ToString();
            o.Vision = model.Images ? "dynamic" : "off";
        }
        try
        {
            settings.ModelRepo = repo;
            settings.ModelFile = file;
            settings.Save();
            server.SaveArgs(o.ToString());
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return Lang.T("The settings could not be saved.") + " " + e.Message; }
        if (running) Again();
        else if (!server.Remote) Show(State.Stopped, Ready ? Lang.T("Stopped") : Lang.T("Not set up"));
        if (!running && server.Remote) return Lang.T("Basalt on this PC uses {0} when it starts the next time.", file);     // nothing runs here now
        return advised ? Lang.T("Basalt runs {0} now, with the options that Basalt recommends for it.", file) : Lang.T("Basalt runs {0} now.", file);
    }

    // The menu's words, in the language that is set.
    void Name()
    {
        open.Text = Lang.T("Open web page");
        copyKey.Text = Lang.T("Copy API key");
        log.Text = Lang.T("Show log");
        free.Text = Lang.T("Free GPU now");
        pause.Text = Lang.T("Pause (keep GPU free)");
        overlay.Menu.Text = Lang.T("Overlay");
        combItem.Text = settings.Called;
        startStop.Text = busy ? Lang.T("Cancel") : server.Running ? Lang.T("Stop") : Lang.T("Start");
        restart.Text = Lang.T("Restart");
        configure.Text = Lang.T("Settings…");
        manage.Text = Lang.T("Models…");
        farItem.Text = Lang.T("Servers…");
        askItem.Text = Lang.T("Quick ask…");
        botsItem.Text = Lang.T("Bots…");
        askItem.InputGestureText = settings.Bots[0].Hotkey;
        voiceItem.Text = Lang.T("Voice chat…");
        voiceItem.Shown = settings.Spoken != null;
        voiceItem.InputGestureText = settings.Spoken != null ? settings.Spoken.Hotkey : "";
        shotItem.Text = Lang.T("Screenshot");
        shotItem.InputGestureText = settings.ShotKey;
        shotItem.ToolTip = Lang.T("The screen stands still, and you pick the part to copy, save or have explained.");
        voiceItem.ToolTip = Lang.T("The conversation with what you speak to. It stays while BasaltTray runs, and answers without this window.");
        autostart.Text = Lang.T("Start with Windows");
        asService.Text = Lang.T("Run Basalt as a Windows service");
        autoupdate.Text = Lang.T("Update Basalt on start");
        autorenew.Text = Lang.T("Update BasaltTray on start");
        renew.Text = newer == null ? "" : Lang.T("Update BasaltTray to {0}…", newer.Name);
        rollback.Text = Lang.T("Go back to {0}", updater.Previous ?? "");
        about.Text = Lang.T("About");
        exit.Text = Lang.T("Exit");
        Settings.Remote far = server.Far;
        version.Text = far != null ? Lang.T("Basalt on {0}", far.Name) : updater.Installed == null ? Lang.T("Basalt is not installed") : "Basalt " + updater.Installed;
    }

    // Sets the language and the light or dark look that the settings ask for. True when that changed something.
    bool Look()
    {
        string wanted = settings.Language + " " + settings.Theme;
        if (wanted == look) return false;
        look = wanted;
        Lang.Use(settings.Language);
        Shell.Look(settings.Theme);
        return true;
    }

    // After the settings changed. The status of a running Basalt follows by itself, at the next poll.
    void Relook()
    {
        if (!Look()) return;
        Name();
        if (!busy && !server.Running && !server.Remote) Show(State.Stopped, Ready ? Lang.T("Stopped") : Lang.T("Not set up"));
    }

    // ---- server control ----

    void Start()
    {
        if (server.Remote || server.Running || busy) return;      // while another PC's Basalt is followed, none is started here
        if (Ready) StartServer();
        else Work(Lang.T("Setting up"), j => Prepare(j, false, false));     // asks, then downloads what is missing
    }

    void StartServer()
    {
        if (quitting) return;       // the end came while something else waited, and that goes on to here
        string problem = server.Start();
        if (problem != null) { trial = false; Balloon(problem, ToolTipIcon.Error); return; }
        wantPause = false;
        Show(State.Starting, Lang.T("Starting"));
    }

    void Stop()
    {
        if (server.Running) { Show(State.Starting, Lang.T("Stopping")); overlay.ShowNow(); }      // it may take a few seconds
        if (quitting) return;
        server.Stop();
        wantPause = false;
        Show(State.Stopped, Lang.T("Stopped"));
    }

    // Installs Basalt as a Windows service, or removes that service. Windows asks the user both times.
    void ToggleService()
    {
        if (busy || server.Remote) return;
        bool was = server.Running;
        string unfit = server.AsService ? null : Service.Unfit(server.Args());
        if (unfit != null) { Balloon(Service.Refuse(unfit), ToolTipIcon.Warning); return; }
        if (!server.AsService && !Place.Kept(root)) { OfferMove(false); return; }
        if (!server.AsService)
        {
            string other = service.Elsewhere;
            if (!Ask(Lang.T("Install Basalt as a Windows service?\n\nBasalt then starts with the PC, before anyone signs in, and keeps running when this program exits. "
                + "It runs under the Local System account. Windows asks for permission.")
                + (other == null ? "" : "\n\n" + Lang.T("The service runs {0} now, and would be moved to this folder.", other)))) return;
            if (busy || server.Remote) return;      // a job began while the question was open, or the tray turned to another PC
            Stop();
            if (quitting) return;
            bool done = service.Install();
            server.Refresh();
            if (!done) Balloon(Lang.T("The service was not installed. Details are in logs\\service.log."), ToolTipIcon.Warning);
            else Balloon(Lang.T("Basalt is now a Windows service."), ToolTipIcon.Info);
            if (done || was) Start();
            return;
        }
        if (!Ask(Lang.T("Remove the Basalt service?\n\nBasalt then runs only while this program does. Windows asks for permission.")) || busy || server.Remote) return;
        bool gone = service.Remove();
        server.Refresh();
        if (!gone) { Balloon(Lang.T("The service was not removed. Details are in logs\\service.log."), ToolTipIcon.Warning); return; }
        Show(State.Stopped, Lang.T("Stopped"));
        if (was) Start();
    }

    // A service has every right on this PC. What it runs must lie where nobody can change it without the user's permission.
    // quiet: nobody asked for this, the service is there already.
    void OfferMove(bool quiet)
    {
        bool on = server.AsService;
        string here = root.TrimEnd('\\'), there = Place.Home.TrimEnd('\\');
        var q = new Question(Lang.T("Basalt should not run as a Windows service from here, only from Program Files.\n\n"
            + "A service has full rights over this PC, and any program can change the files in {0}. In Program Files that takes your permission.", here) + "\n\n"
            + Lang.T("To move, BasaltTray closes completely, moves itself and its settings to {0}, and starts again from there with the service. "
            + "Basalt is downloaded again for that (about 100 MB, and its Python), and its old copy here is deleted. The models stay where they are.", there)
            + (Working ? "\n\n" + Lang.T("The command that is running in the terminal would be ended.") : ""),
            quiet, Lang.T("Move it now"), Lang.T("Cancel"), Lang.T("I'll move it myself"));
        Wait(q);
        if (quitting || !q.Yes && !q.Other) return;
        if (busy) { Balloon(Lang.T("Basalt is downloading or installing right now. Try again when that is done."), ToolTipIcon.Info); return; }
        if (q.Yes) { Move(); return; }
        // The models are found from the new place too.
        string was = settings.ModelFolder;
        settings.ModelFolder = settings.Models;
        if (!settings.Save()) { settings.ModelFolder = was; return; }
        server.Args();
        var steps = new List<string>();
        if (on) steps.Add(Lang.T("Turn off “Run Basalt as a Windows service” in the tray menu."));
        steps.Add(Lang.T("Exit BasaltTray."));
        steps.Add(Lang.T("Move BasaltTray.exe, settings.json, basalt-args.txt and, if it is there, api-key.txt from {0} to {1}.", here, there));
        steps.Add(Lang.T("Start BasaltTray there. It asks before it downloads Basalt."));
        steps.Add(Lang.T("Turn on “Run Basalt as a Windows service”."));
        var how = new Question(string.Join("\n\n", steps.Select((s, i) => i + 1 + ". " + s)) + "\n\n" + Lang.T("The models stay where they are."), false, Lang.T("Open the folders"), Lang.T("Close"));
        Wait(how);
        if (how.Yes && !quitting) { Launch(root); Launch(Place.Programs); }
    }

    // "Move installation…" in the settings window: to a folder that the user picks. Null, or why not.
    string Relocate(System.Windows.Window over)
    {
        bool kept = Place.Kept(root);
        if (!kept && server.AsService) return Lang.T("Turn off “Run Basalt as a Windows service” in the tray menu first.");
        // Out of Program Files, the folder that the models are in is likely the one it came from.
        string models = settings.Models.TrimEnd('\\'), to = kept && Path.GetFileName(models) == "models" ? Path.GetDirectoryName(models) : null;
        if (to != null && Mover.Unfit(root, to) != null) to = null;
        while (true)
        {
            to = to ?? Pick(over);
            if (to == null || quitting) return null;
            string not = Mover.Unfit(root, to);
            if (not != null) return not;
            var q = new Question(Lang.T("Move BasaltTray to {0}?\n\nBasaltTray closes completely, moves itself, its settings and Basalt there, and starts again from there. The models stay where they are.", to)
                + (server.AsService ? "\n\n" + Lang.T("The Windows service is removed, because it runs only from Program Files. Basalt then runs only while BasaltTray does.") : "")
                + (kept ? "\n\n" + Lang.T("Windows asks for permission to clear {0}.", root.TrimEnd('\\')) : "")
                + (Place.Files.Any(f => File.Exists(Path.Combine(to, f))) ? "\n\n" + Lang.T("The settings that are in {0} now are replaced.", to) : "")
                + (Working ? "\n\n" + Lang.T("The command that is running in the terminal would be ended.") : ""),
                false, Lang.T("Move it now"), Lang.T("Cancel"), Lang.T("Other folder…"));
            Wait(q);
            if (quitting || !q.Yes && !q.Other) return null;
            if (q.Yes) break;
            to = null;
        }
        if (busy) return Lang.T("Basalt is downloading or installing right now. Try again when that is done.");
        // The models are found from the new place too.
        string was = settings.ModelFolder, tag = updater.Installed;
        settings.ModelFolder = settings.Models;
        if (!settings.Save()) { settings.ModelFolder = was; return Lang.T("The settings could not be saved."); }
        server.Args();
        Next = () => Mover.Leave(root, data, to, tag, settings.Language, settings.Theme);
        End(false);
        return null;
    }

    Func<System.Windows.Window, string> Pick = over =>
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Lang.T("The folder that BasaltTray moves to.") };
        return d.ShowDialog(over) == true ? d.FolderName : null;
    };

    // Closes everything, as Exit does and the service too, and goes on in Mover when nothing of the tray is left.
    void Move()
    {
        if (server.AsService) Stop();
        string tag = updater.Installed;
        Next = () => Mover.Go(root, tag, settings.Language, settings.Theme);
        End(false);
    }

    // After the move: this program starts with Windows if the old one did, and the old folder is cleared.
    void Settle(string from)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            if (k != null && string.Equals(k.GetValue(RunName) as string, "\"" + Path.Combine(from, "BasaltTray.exe") + "\"", StringComparison.OrdinalIgnoreCase)) SetAutostart(true);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<string> left = Place.Kept(from) ? Mover.Rest(from) : Mover.Clear(from);
            string text = data != root ? Lang.T("BasaltTray is in {0} now, and Basalt is a Windows service. The models are where they were.", root.TrimEnd('\\'))
                : Lang.T("BasaltTray is in {0} now. The models are where they were.", root.TrimEnd('\\'));
            Later(() => Balloon(left.Count == 0 ? text : text + " " + Lang.T("Not removed from the old folder: {0}.", string.Join(", ", left)), left.Count == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning));
        });
    }

    // On a worker thread: another program puts this version of Basalt to use, with administrator rights and a window of its own.
    bool Hand(Job j, string tag, bool back)
    {
        if (!server.AsService) j.StopServer();      // the service is stopped by that program, as late as can be
        j.Progress(Lang.T("Installing Basalt {0}", tag));
        int code = Place.Raise(-1, "--basalt", tag, back ? "back" : "up", settings.Language, settings.Theme);
        server.Refresh();
        if (code == -1 || code == Mover.Cancelled) throw new OperationCanceledException();
        return code == 0;
    }

    void OnCrash(string lastLine)
    {
        if (lastLine == null && busy) return;       // a job had it stopped, and says how far it is
        Show(State.Stopped, Lang.T("Stopped"));
        if (lastLine == null) return;       // the service was stopped by someone, not by a fault
        if (trial) { GoBack(Lang.T("The new version did not start.") + " " + lastLine); return; }
        Balloon(Lang.T("Basalt stopped by itself.") + " " + lastLine, ToolTipIcon.Error);
    }

    void TogglePause()
    {
        wantPause = !wantPause;
        pauseAsked = wantPause ? Environment.TickCount64 : 0;
        if (wantPause) Post("/pause", "{\"unload\":true}", null);   // Poll repeats it until the GPU is free
        else Post("/wake", "{}", Lang.T("Could not resume yet. Try again in a moment."));
    }

    void Quit() { End(false); }

    // hurry: Windows shuts down or the user signs out, and ends this program after about five seconds.
    void End(bool hurry)
    {
        if (quitting) return;
        quitting = true;
        if (was != null) Renewal.Up();      // it was up, also when it ends this early
        try
        {
            timer.Stop();
            soon.Stop();
            if (job != null) job.Cancelled = true;
            foreach (Question q in questions.ToArray()) q.Close();
            if (window != null) window.Close();
            if (models != null) models.Close();
            if (others != null) others.Close();
            if (botsWindow != null) botsWindow.Close();
            if (aboutWindow != null) aboutWindow.Close();
            if (Shot.Now != null) Shot.Now.Close();
            reading.Stop();
            foreach (AskWindow w in asks.ToArray()) w.End();
            hotkeys.Dispose();
            AskWindow.Settle(hurry ? 1000 : 4000);
            menu.IsOpen = false;
            overlay.Close();
            comb.Close();
            // A recording that is going on ends here: what would end it does not get its turn any more.
            Mic held = recording;
            if (held != null) ThreadPool.QueueUserWorkItem(_ => held.Dispose());
            if (toast != null) toast.Close();
            ear.Stop();
            mouth.Stop();
            // A job starts the Basalt that it had to stop again at its end, and Exit cuts that end off. A Windows service
            // is there to run without this program, so it is started here.
            if (!hurry && busy && idled && server.AsService && !server.Running)
            {
                string problem = server.Start();
                job.Log(problem == null ? "Exit during the job: the Basalt service is started again." : "Exit during the job: " + problem);
            }
        }
        finally
        {
            // Whatever went wrong above: Basalt is stopped as it should be, and the program ends. It could not be ended a second time.
            server.Leave(hurry ? 2500 : 10000);     // Basalt as a Windows service goes on
            icon.Visible = false;
            icon.Dispose();
            signals.Dispose();
            ExitThread();
        }
    }

    // From any thread: on the tray's own, later. Not once the tray is closing: the icon and the bar are gone then, and the
    // end of a job would start Basalt again.
    void Later(Action what)
    {
        try { ui.Post(_ => { if (!quitting) what(); }, null); }
        catch (InvalidOperationException) { }       // the program has ended meanwhile
    }

    // ---- installing and updating ----

    bool Ready { get { return updater.Installed != null && pack.Present; } }

    // At each look of the timer. Once a day, and soon after the start, GitHub is asked for a newer BasaltTray.
    void Glance()
    {
        if (!tidied)
        {
            tidied = true;
            if (was != null) Renewal.Up();      // the messages are handled, so this one is up
            ThreadPool.QueueUserWorkItem(_ => Renewal.Tidy(root));
        }
        if (Renewal.Able && settings.TrayUpdates != Renewal.Off && Environment.TickCount64 >= lookAt) AskGitHub();
    }

    void AskGitHub()
    {
        if (looking) return;
        looking = true;
        lookAt = Environment.TickCount64 + 3600 * 1000;     // when this one gets no answer
        Tell();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Renewal.Found f = null;
            string wrong = null;
            try { f = Renewal.Newest(); }
            catch (Exception e) when (Renewal.Lost(e)) { wrong = e.Message; }
            Later(() =>
            {
                looking = false;
                unknown = wrong;
                if (wrong == null) Know(f);
                Tell();
            });
        });
    }

    // f: the newer BasaltTray that GitHub has, or null for none. It is told once, and stays in the menu.
    void Know(Renewal.Found f, bool quiet = false)
    {
        looked = true;
        unknown = null;
        lookAt = Environment.TickCount64 + 24 * 3600 * 1000;
        bool news = f != null && (newer == null || newer.Tag != f.Tag);
        newer = f;
        Name();
        if (news && !quiet && f.Tag != settings.SkippedTray) Balloon(Lang.T("BasaltTray {0} is out. Click here to update.", f.Name), ToolTipIcon.Info, null, Offer);
    }

    // What the About window says about it.
    void Tell()
    {
        AboutWindow w = aboutWindow;
        if (w == null) return;
        w.Has(updater.Installed);
        w.May(!busy, !server.Remote ? Lang.T("Looks for a newer BasaltTray, a newer Basalt and a newer model file.") : Renewal.Able ? Lang.T("Looks for a newer BasaltTray.") : null);
        if (searching) w.Say(status.Text);
        else if (looking) w.Say(Lang.T("Checking for updates"));
        else if (newer != null) w.Say(Lang.T("BasaltTray {0} is out.", newer.Name), Lang.T("Update…"), Offer);
        else w.Say(answer ?? (unknown != null ? Lang.T("GitHub did not answer.") : looked ? Lang.T("BasaltTray is up to date.") : ""));
    }

    // For the button in the About window, which then also says what it came to.
    void Search()
    {
        if (busy || quitting) return;
        searching = true;
        answer = null;
        Work(Lang.T("Checking for updates"), Check, false);
    }

    // Asks whether to update BasaltTray, and does it.
    void Offer()
    {
        Renewal.Found f = newer;
        if (f == null || offering || quitting) return;
        if (busy) { Balloon(Lang.T("Basalt is downloading or installing right now. Try again when that is done."), ToolTipIcon.Info); return; }
        offering = true;
        bool ends = Working;
        try
        {
            var q = new Question(Lang.T("Update BasaltTray from {0} to {1}?\n\nIt closes, and starts again as the new version.", Renewal.Own, f.Name)
                + (server.Running && !server.AsService ? " " + Lang.T("Basalt restarts with it. A request that is running would be cut off.") : "")
                + (ends ? " " + Lang.T("The command that is running in the terminal would be ended.") : "")
                + (Place.Kept(root) && placed != f.Tag ? "\n\n" + Lang.T("Windows asks for permission, because BasaltTray is in Program Files.") : ""),
                false, Lang.T("Update now"), Lang.T("Not now"), Lang.T("What is new")) { Aside = () => Launch(f.Page) };
            Wait(q);
            if (quitting || !q.Yes) return;
        }
        finally { offering = false; }
        if (busy) { Balloon(Lang.T("Basalt is downloading or installing right now. Try again when that is done."), ToolTipIcon.Info); return; }
        Work(Lang.T("Updating BasaltTray"), j => { Outcome o = Take(j, f); o.Ends = ends; return o; }, false);
    }

    // The release that is in this program's place already, under Program Files, while this one goes on: a command ran in the terminal.
    string placed;

    // On a worker thread. Has the new BasaltTray ready. What is left takes place after the tray has closed.
    Outcome Take(Job j, Renewal.Found f)
    {
        string exe = Environment.ProcessPath, fresh = null, update = Place.Log(data, "update.log"), language = settings.Language, theme = settings.Theme;
        if (Place.Kept(root))
        {
            // Once it is in its place it is not fetched again: the program there is the new one, for which nothing newer is out.
            int code = placed == f.Tag ? 0 : Place.Raise(-1, "--renew", f.Tag, language, theme);
            if (code == -1 || code == Mover.Cancelled) throw new OperationCanceledException();
            if (code != 0) return new Outcome { Error = Lang.T("BasaltTray could not be updated to {0}. Details are in logs\\update.log.", f.Name) };
            placed = f.Tag;
        }
        else fresh = Renewal.Fetch(j, f, Path.GetDirectoryName(exe));
        return new Outcome { Then = () => Renewal.Go(exe, fresh, f.Tag, update, language, theme) };
    }

    // On a worker thread, at the start of the tray. Null: it stays as it is. lost: GitHub could not be reached.
    Outcome Renewed(Job j, out bool lost)
    {
        lost = false;
        try
        {
            Renewal.Found f = Renewal.Newest(j);
            if (f == null || f.Tag == settings.SkippedTray) return null;
            if (Place.Kept(root) && !j.Confirm(Lang.T("Update BasaltTray from {0} to {1}?", Renewal.Own, f.Name) + "\n\n" + Lang.T("Windows asks for permission, because BasaltTray is in Program Files.")))
            {
                Later(() => Know(f, true));
                return null;
            }
            Outcome o = Take(j, f);
            if (o.Then == null) return null;
            Later(() => Know(f, true));     // for when it has to wait
            return o;
        }
        catch (OperationCanceledException) when (!j.Cancelled) { return null; }      // no permission: Basalt starts all the same
        catch (Exception e) when (Renewal.Lost(e) || e is UnauthorizedAccessException)
        {
            j.Log(e.Message);
            lost = e is System.Net.Http.HttpRequestException http && http.StatusCode == null;
            return null;
        }
    }

    // On a worker thread, for "Check for updates": BasaltTray, Basalt and the model. While another PC's Basalt is followed,
    // BasaltTray alone.
    Outcome Check(Job j)
    {
        Renewal.Found f = null;
        if (Renewal.Able)
        {
            try { f = Renewal.Newest(); }
            catch (Exception e) when (Renewal.Lost(e)) { return new Outcome { Error = Lang.T("Could not look for updates.") + " " + e.Message }; }
            Later(() => { Know(f, true); Tell(); });
        }
        Outcome o = server.Remote ? new Outcome() : Prepare(j, true, true);
        o.Offer = f;
        if (f == null && o.Error == null && o.Message == null && !o.Declined) o.Message = Lang.T("Everything is up to date.");
        return o;
    }

    // On a worker thread. Installs what is missing. update: also moves to a newer Basalt. all: and to a newer model.
    Outcome Prepare(Job j, bool update, bool all)
    {
        Outcome a = updater.Prepare(j, update), b = new Outcome();
        if (updater.Installed != null && !a.Declined) b = pack.Prepare(j, all);
        var o = new Outcome { Updated = a.Updated, Declined = a.Declined || b.Declined, Link = a.Link,
            Error = Join(a.Error, b.Error), Message = Join(a.Message, b.Message) };
        // The program that speaks is the newest one too, where Basalt is and answers are read aloud. By itself, after this
        // job: Basalt does not wait for it, and what goes wrong with it is not this job's.
        if (update && !o.Declined && !quitting && settings.VoiceAloud) ThreadPool.QueueUserWorkItem(_ => mouth.Renew(new Job(null)));
        return o;
    }

    static string Join(string a, string b) { return a == null ? b : b == null ? a : a + " " + b; }

    // Runs a job in the background, then starts the server when it is not running and everything is here.
    // thenStart false: only when the job itself had to stop it, or when the tray turned back to this PC's Basalt meanwhile.
    // While another PC's Basalt is followed, none is started here but the Windows service that the job stopped.
    void Work(string text, Func<Job, Outcome> work, bool thenStart = true)
    {
        if (busy || quitting) return;
        bool was = server.Running;
        busy = true;
        Show(State.Updating, text);
        idled = false;
        var j = job = new Job(Place.Log(data, "update.log"));
        j.Progress = t => Later(() => { if (busy && job == j) Show(State.Updating, t); });
        j.Amount = (done, total, downloading) => Later(() =>
        {
            if (!busy || job != j) return;
            overlay.SetFetch(total > 0 ? (double)done / total : 0, !downloading);
            if (models != null) models.Amount(done, total, downloading);
        });
        j.Confirm = question => Ask(j, question);
        j.StopServer = () =>
        {
            ui.Send(_ =>
            {
                if (quitting) return;       // the tray is closing, and leaves Basalt as it runs
                idled = server.AsService && server.Running;
                server.Stop();
                wantPause = false;
            }, null);
            j.Check();
        };
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Outcome o;
            try { o = work(j); }
            catch (OperationCanceledException) { o = new Outcome { Message = Lang.T("Cancelled. A download goes on from where it stopped next time.") }; }
            catch (Exception e) { j.Log(e.ToString()); o = new Outcome { Error = e.Message }; }
            Later(() =>
            {
                busy = idled = false;
                overlay.SetFetch(-1, false);
                if (o.Then != null && (o.Ends || !Working)) { Next = o.Then; End(false); return; }
                // A command in the terminal would end with the tray. The user has not agreed to that: it runs only since.
                if (o.Then != null) Balloon(Lang.T("BasaltTray was not updated, because a command is running in the terminal. Click here to update it when that is done."), ToolTipIcon.Info, null, Offer);
                if (o.Offer != null) Later(Offer);      // once this is done
                trial = o.Updated;
                // The About window says it itself while it is open. A newer BasaltTray has its line there, and what can be clicked is a notification.
                bool said = searching && aboutWindow != null && newer == null && o.Link == null;
                searching = false;
                answer = said ? o.Error ?? o.Message : null;
                if (said) { }
                else if (o.Error != null) Balloon(o.Error, ToolTipIcon.Warning);
                else if (o.Message != null) Balloon(o.Message, ToolTipIcon.Info, o.Link);
                if (models != null) models.Finished(o.Error ?? o.Message);
                bool start = thenStart || was || owed;
                owed = false;
                if (server.Remote)
                {
                    // Basalt as a Windows service runs whoever is followed, and the job had to stop it.
                    if (was && server.AsService && !server.Running)
                    {
                        string problem = server.Start();
                        if (problem != null) Balloon(problem, ToolTipIcon.Error);
                    }
                    Show(State.Starting, Lang.T("Connecting"));
                    Poll();
                    return;
                }
                if (server.Running) { Show(State.Starting, Lang.T("Checking")); Poll(); return; }      // it ran all along
                Show(State.Stopped, Ready ? Lang.T("Stopped") : Lang.T("Not set up"));
                if (Ready && start) StartServer();
            });
        });
    }

    // A question that follows from something the user just did. Waits for the answer.
    bool Ask(string question)
    {
        var q = new Question(question, false);
        Wait(q);
        return q.Yes;
    }

    void Wait(Question q)
    {
        signals.Watch(q);
        questions.Add(q);
        try { q.Wait(IntPtr.Zero); }
        finally { questions.Remove(q); }
    }

    // A question from the background work, on its thread. The tray goes on meanwhile: its menu says what is
    // waited for, and Cancel or Exit there takes the question away.
    bool Ask(Job j, string question)
    {
        Question q = null;
        var answered = new ManualResetEventSlim();
        ui.Send(_ =>
        {
            if (quitting || j.Cancelled) { answered.Set(); return; }
            string before = status.Text;
            q = new Question(question, true);
            signals.Watch(q);
            questions.Add(q);
            q.Closed += (s, e) =>
            {
                questions.Remove(q);
                if (busy && job == j && !quitting) Show(State.Updating, before);
                answered.Set();
            };
            Show(State.Updating, Lang.T("Waiting for your answer"));
            q.Show();
        }, null);
        answered.Wait();
        bool yes = q != null && q.Yes;
        j.Check();          // cancelled meanwhile: not a no, the work ends
        return yes;
    }

    void Cancel()
    {
        job.Cancelled = true;
        foreach (Question q in questions.ToArray()) if (!q.Modal) q.Close();
    }

    void GoBack(string reason, bool thenStart = true)
    {
        trial = false;
        if (reason != null) Balloon(reason, ToolTipIcon.Warning);
        Work(Lang.T("Going back"), updater.Rollback, thenStart);
    }

    // ---- status ----

    void Poll()
    {
        Settings.Remote at = server.Far;
        // This PC's own Basalt is not asked while a job runs here, which may have stopped it. Another PC's is asked all the
        // same: it is given its key only for as long as it goes on answering as Basalt.
        if (polling || (at == null && (busy || !server.Running))) return;
        polling = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Server.Look look = null;
            string why = null;
            try
            {
                // Without the key: that is for a server that has said it is Basalt.
                look = at == null ? server.AskHere() : Server.Ask(at.Address, 4000);
                if (at != null && look.Health != null) why = Doubt(at, look.Health);
            }
            catch (Exception) { look = look ?? new Server.Look { Silent = true }; }     // whatever an answer does to this, it ends here
            Later(() =>
            {
                polling = false;
                if (at != server.Far) { Poll(); return; }       // another Basalt is followed since
                Update(look, why);
            });
        });
    }

    // On a worker thread. What is wrong with another PC's key, or null. The key is tried until it is taken, and again
    // after a request that it was turned down for.
    string Doubt(Settings.Remote at, Dictionary<string, object> h)
    {
        if (!Flag(h, "api_key") || (keyFine == at && !server.Refused(at))) return null;
        if (at.Key.Length == 0) return Lang.T("It asks for an API key");
        try
        {
            Server.Send(at.Address, at.Key, "GET", "/metrics?format=prometheus", null);
            keyFine = at;
            server.Taken(at);
            return null;
        }
        catch (System.Net.Http.HttpRequestException e)
        {
            return e.StatusCode == System.Net.HttpStatusCode.Unauthorized || e.StatusCode == System.Net.HttpStatusCode.Forbidden ? Lang.T("The API key is not accepted") : null;
        }
        catch (Exception e) when (e is TimeoutException || e is IOException) { return null; }       // the next look tries again
    }

    // look: what the Basalt that is followed said about itself. why: what is wrong with another PC's key, if anything.
    void Update(Server.Look look, string why)
    {
        Settings.Remote far = server.Far;
        Dictionary<string, object> h = look.Health;
        if (far != null)
        {
            why = why ?? look.Why;
            // One look without an answer, as over a slow connection, changes nothing yet.
            if (look.Silent && server.Answers(far) && ++missed < 2) return;
            missed = 0;
            server.Met(why == null ? far : null);       // also while a job runs here: the overlay asks it meanwhile
            if (why == null)
            {
                // Back after a long time out of reach: how it is paused now may be someone else's doing, and is left alone.
                long now = Environment.TickCount64;
                if (answeredAt != 0 && now - answeredAt > forgetPause) pauseAsked = 0;
                answeredAt = now;
            }
        }
        if (busy || (far == null && !server.Running)) return;       // while a job runs, the status is the job's
        if (far != null && why != null) { Show(look.Starting ? State.Starting : State.Stopped, why); return; }
        if (h == null)
        {
            if (state != State.Starting) Show(State.Starting, Lang.T("Not answering"));
            return;
        }
        if (far == null) trial = false;     // this PC's own new version has answered
        bool loaded = Flag(h, "loaded"), paused = Flag(h, "paused");
        wantPause = paused;
        // Done, lifted, or never taken: the pause is this tray's doing no longer.
        if (pauseAsked != 0 && (paused ? !loaded : Environment.TickCount64 - pauseAsked > 10000)) pauseAsked = 0;
        if (paused && loaded)
        {
            // This PC's own is asked again at each look, one at a time, until the request that holds the GPU is done.
            // Another PC's only when the pause was asked for here: following it changes nothing there.
            bool mine = far == null || pauseAsked != 0;
            if (mine && !repeating)
            {
                repeating = true;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { server.Request(far, "POST", "/pause", "{\"unload\":true}"); } catch (Exception) { }
                    Later(() => repeating = false);
                });
            }
            Show(State.Paused, mine ? Lang.T("Pausing, finishing a request") : Lang.T("Paused, model on GPU"));
        }
        else if (paused) Show(State.Paused, Lang.T("Paused, GPU free"));
        else if (Flag(h, "loading"))
        {
            int percent = Json.Percent(h);      // -1: Basalt gives none
            loading = Math.Max(0, percent);
            Show(State.Loading, percent < 0 ? Lang.T("Loading model") : Lang.T("Loading model {0}%", percent));
            soon.Start();       // not only every three seconds, so that the percent moves on evenly
        }
        else if (loaded) Show(State.Loaded, Lang.T("Ready, model on GPU"));
        else Show(State.Idle, Lang.T("Ready, GPU free"));
    }

    static bool Flag(Dictionary<string, object> h, string key)
    {
        object v;
        return h.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    void Show(State s, string text)
    {
        bool up = server.Running, answering = s >= State.Idle;
        status.Text = text;
        if (s == State.Updating && models != null) models.Status(text);
        Settings.Remote far = s == State.Updating ? null : server.Far;      // a job is this PC's own work, whoever is followed
        string tip = (far == null ? "Basalt" : far.Name) + ": " + text;
        icon.Text = tip.Length > 120 ? tip.Substring(0, 120) + "…" : tip;      // Windows takes 127 characters
        // The overlay has little room: while the other PC is ready, its name and the dot's colour say enough.
        if (hearing != null) overlay.SetStatus(hearing, hearingInk);
        else overlay.SetStatus(far == null ? text : s == State.Idle || s == State.Loaded ? far.Name : far.Name + ": " + text, ColorOf(s));
        overlay.SetLoad(s == State.Loading ? loading : -1, s == State.Loaded);
        startStop.Text = busy ? Lang.T("Cancel") : up ? Lang.T("Stop") : Lang.T("Start");
        restart.IsEnabled = up && !busy;
        open.IsEnabled = answering;
        free.IsEnabled = s == State.Loaded;
        pause.IsEnabled = answering;
        pause.IsChecked = s == State.Paused;
        if (s != state || icon.Icon == null) SetIcon(s);
        state = s;
        Tell();
    }

    static Color ColorOf(State s)
    {
        return s == State.Loaded ? Color.FromArgb(60, 190, 90)
                : s == State.Idle ? Color.FromArgb(70, 140, 230)
                : s == State.Paused ? Color.FromArgb(150, 100, 210)
                : s == State.Stopped ? Color.Gray : Color.FromArgb(240, 180, 40);
    }

    string LogoFile
    {
        get { return Path.Combine(root, "current", "serve", "web", "favicon-32.png"); }
    }

    void SetIcon(State s)
    {
        Color c = ColorOf(s);
        Icon old = icon.Icon;
        using (var bmp = new Bitmap(32, 32))
        {
            using (var g = Graphics.FromImage(bmp))
            using (var fill = new SolidBrush(c))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // Basalt's own icon, read from the installed version, or this program's until there is one. With a dot for the state.
                try
                {
                    using (var m = new MemoryStream(File.ReadAllBytes(LogoFile)))
                    using (var logo = Image.FromStream(m)) g.DrawImage(logo, 0, 0, 32, 32);
                }
                catch (Exception) { using (Bitmap own = AppIcon.At(32)) g.DrawImage(own, 0, 0, 32, 32); }
                g.FillEllipse(Brushes.Black, 17, 17, 15, 15);
                g.FillEllipse(fill, 19, 19, 11, 11);
            }
            IntPtr handle = bmp.GetHicon();
            using (var temp = Icon.FromHandle(handle)) icon.Icon = (Icon)temp.Clone();
            Native.DestroyIcon(handle);
        }
        if (old != null) old.Dispose();
    }

    // ---- menu actions ----

    void Post(string path, string body, string failure)
    {
        Settings.Remote at = server.Far;        // the one that the menu was opened for
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string error = null;
            try { server.Request(at, "POST", path, body); } catch (Exception) { error = failure; }
            Later(() => { if (error != null) Balloon(error, ToolTipIcon.Warning); Poll(); });
        });
    }

    void OpenPage() { if (open.IsEnabled) Launch(server.Url); }

    void ShowLog()
    {
        if (File.Exists(server.LogFile)) Launch(server.LogFile);
        else Balloon(Lang.T("There is no log yet."), ToolTipIcon.Info);
    }

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (Exception e) { Balloon(e.Message, ToolTipIcon.Error); }
    }

    void CopyKey()
    {
        try
        {
            Clipboard.SetText(server.Key);
            Balloon(Lang.T("API key copied. The web page asks for it once."), ToolTipIcon.Info);
        }
        catch (Exception e) { Balloon(e.Message, ToolTipIcon.Error); }
    }

    // link: what a click on it opens. does: what a click does in place of that.
    void Balloon(string text, ToolTipIcon kind, string link = null, Action does = null)
    {
        balloonLink = link;
        balloonDoes = does;
        icon.ShowBalloonTip(6000, "Basalt", text.Length > 250 ? text.Substring(0, 250) : text, kind);
    }

    // ---- start with Windows ----

    static string OldShortcut
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Basalt.lnk"); }
    }

    static string RunCommand { get { return "\"" + Application.ExecutablePath + "\""; } }

    static bool AutostartOn()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && string.Equals(k.GetValue(RunName) as string, RunCommand, StringComparison.OrdinalIgnoreCase);
    }

    void SetAutostart(bool on)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, RunCommand);
                else k.DeleteValue(RunName, false);
            }
            if (File.Exists(OldShortcut)) File.Delete(OldShortcut);
        }
        catch (Exception e) { Balloon(e.Message, ToolTipIcon.Error); }
    }
}
