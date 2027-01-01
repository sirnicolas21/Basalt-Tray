using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using static Light;
using Brush = System.Windows.Media.SolidColorBrush;
using Key_ = System.Windows.Input.Key;

// How the page for screenshots is: its light, its state and a line about it. Green: the shortcut takes one. Amber: something
// else has the shortcut. Grey: there is none.
sealed class ShotCard : INotifyPropertyChanged
{
    public string Name { get { return Lang.T("Screenshots"); } }
    public string State { get; private set; }
    public string Facts { get; private set; }
    public Brush Fill { get; private set; }
    public Brush StateInk { get; private set; }
    public Brush StateTint { get; private set; }
    public bool Busy { get { return false; } }
    public event PropertyChangedEventHandler PropertyChanged;
    public override string ToString() { return Name + ", " + State; }       // for screen readers
    string shown;

    // key: the shortcut. held: the tray has it. windows: Windows gives that key to its own tool.
    public void Show(string key, bool held, bool windows)
    {
        string mark = key + "\n" + held + windows + Shell.Dark + Lang.IsGreek;
        if (mark == shown) return;
        shown = mark;
        System.Drawing.Color c = key.Length == 0 ? Grey : held && !windows ? Green : Amber;
        State = key.Length == 0 ? Lang.T("No shortcut") : !held ? Lang.T("Shortcut taken") : windows ? Lang.T("Windows has the key") : Lang.T("Ready");
        Facts = key.Length == 0 ? Lang.T("No shortcut takes a screenshot. Screenshot in the tray's menu does.")
            : !held ? Lang.T("Another program has {0}, and only one can. Exit that program, or pick another shortcut here.", key)
            : windows ? Lang.T("Windows opens its own Snipping Tool with PrintScreen. Turn off “Use the Print screen key to open screen capture” in its keyboard settings, or pick another shortcut here.")
            : Lang.T("Press {0} in any program: the screen stands still, and you pick the part to copy, save or have explained.", key);
        Fill = Ui.Cells.Frozen(c);
        StateInk = Ink(c);
        StateTint = Tint(c);
        PropertyChangedEventHandler h = PropertyChanged;
        if (h != null) h(this, new PropertyChangedEventArgs(null));
    }
}

// The page of the servers window for screenshots: the shortcut, the folder that Save writes to, and the bot that explains one.
// It has no OK: what is chosen is kept at once, and what is typed when its box is left.
sealed partial class ShotPage : UserControl
{
    // What the page asks of the tray.
    public sealed class Links
    {
        public Action Rekey = () => { };                // the shortcut was changed
        public Action<bool> Rest = on => { };           // the tray's shortcuts rest while one is being set, so that they reach the box
        public Func<bool> Held = () => false;           // the tray has the shortcut, and no other program
        public Action Take = () => { };                 // takes a screenshot
    }

    // Whether Windows opens its own tool with PrintScreen. It does unless that was turned off, since its spring of 2023.
    internal static Func<bool> Snips = () =>
    {
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard"))
            {
                object v = k == null ? null : k.GetValue("PrintScreenKeyForSnippingEnabled");
                return v is int ? (int)v != 0 : Environment.OSVersion.Version.Build >= 22621;
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException || e is IOException || e is UnauthorizedAccessException) { return false; }
    };

    readonly Settings settings;
    Links links = new Links();
    string seen;        // the settings that the page was filled from
    bool filling, gone;

    public ShotCard Card { get; private set; }

    public ShotPage(Settings settings)
    {
        InitializeComponent();
        this.settings = settings;
        Card = new ShotCard();
        DataContext = Card;
        none.Click += (s, e) => Key("");
        usual.Click += (s, e) => Key("PrintScreen");
        hotkey.GotKeyboardFocus += (s, e) => links.Rest(true);
        hotkey.LostKeyboardFocus += (s, e) => { if (!gone) links.Rest(false); };
        hotkey.PreviewKeyDown += (s, e) => { if (Pressed(e) != Key_.Tab && Pressed(e) != Key_.Escape) { e.Handled = true; Press(e); } };
        // Windows tells a window of PrintScreen only when it is let go.
        hotkey.PreviewKeyUp += (s, e) => { if (Pressed(e) == Key_.Snapshot) { e.Handled = true; Press(e); } };
        windows.Click += (s, e) => Launch("ms-settings:easeofaccess-keyboard");
        folder.LostFocus += (s, e) => Keep();
        ask.LostFocus += (s, e) => Keep();
        browse.Click += (s, e) =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = Lang.T("Folder for screenshots") };
            if (Directory.Exists(settings.Shots)) d.InitialDirectory = settings.Shots;
            if (d.ShowDialog(System.Windows.Window.GetWindow(this)) != true) return;
            folder.Text = d.FolderName;
            Keep();
        };
        show.Click += (s, e) => { if (Directory.Exists(settings.Shots)) Launch(settings.Shots); else Say(Lang.T("The folder is made with the first screenshot that is saved."), false); };
        bot.SelectionChanged += (s, e) => { if (filling || bot.SelectedIndex < 0) return; settings.ShotBot = (string)bot.SelectedItem; Save(); };
        take.Click += (s, e) => { Keep(); links.Take(); };
        Fill();
        Look();
    }

    public void Use(Links l) { links = l; Look(); }
    public void Enter() { folder.Focus(); }
    public void End() { gone = true; links.Rest(false); }

    void Say(string text, bool bad) { Ui.Tone.Say(says, text, bad); }
    void Save() { settings.Save(); seen = Mark; }

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception || e is InvalidOperationException || e is FileNotFoundException) { Say(e.Message, true); }
    }

    static Key_ Pressed(KeyEventArgs e) { return e.Key == Key_.System ? e.SystemKey : e.Key; }

    // The keys that are down, as a shortcut. Less than one is nothing yet.
    void Press(KeyEventArgs e)
    {
        ModifierKeys m = Keyboard.Modifiers;
        var held = ((m & ModifierKeys.Control) != 0 ? System.Windows.Forms.Keys.Control : 0) | ((m & ModifierKeys.Alt) != 0 ? System.Windows.Forms.Keys.Alt : 0)
            | ((m & ModifierKeys.Shift) != 0 ? System.Windows.Forms.Keys.Shift : 0);
        string keys = Hotkey.From(new System.Windows.Forms.KeyEventArgs(held | (System.Windows.Forms.Keys)KeyInterop.VirtualKeyFromKey(Pressed(e))));
        if (keys != null) Key(keys);
    }

    string Mark { get { return string.Join("\n", settings.ShotKey, settings.ShotFolder, settings.ShotBot, settings.ShotAsk, string.Join("|", settings.Bots.Select(b => b.Name + b.Kind))); } }

    void Fill()
    {
        filling = true;
        hotkey.Text = settings.ShotKey;
        folder.Text = settings.Shots;
        ask.Text = settings.ShotAsk;
        bot.ItemsSource = settings.Bots.Where(Settings.Sees).Select(b => b.Name).ToArray();
        bot.SelectedItem = settings.Explainer.Name;
        filling = false;
        seen = Mark;
    }

    // Called every one and a half seconds while the window is open.
    public void Look()
    {
        if (gone) return;
        bool windows = settings.ShotKey == "PrintScreen" && Snips();
        Card.Show(settings.ShotKey, links.Held(), windows);
        this.windows.Visibility = windows ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // The settings file was edited, or a bot was renamed: the page follows, unless something is being typed or a list is open.
        if (seen != Mark && !folder.IsKeyboardFocused && !ask.IsKeyboardFocused && !hotkey.IsKeyboardFocused && !bot.IsDropDownOpen) Fill();
    }

    // Saves what was typed. A folder that cannot be one is said and not kept.
    public void Keep()
    {
        if (gone) return;
        string typed = folder.Text.Trim().Trim('"'), question = ask.Text.Trim();
        // The folder that it is without one is not written down: it is another one for another user.
        string into = typed.Length == 0 || string.Equals(Path.TrimEndingDirectorySeparator(typed), Settings.FirstShots, StringComparison.OrdinalIgnoreCase) ? "" : typed;
        if (into.Length > 0 && !Settings.Rooted(into)) { Say(Lang.T("Give the folder with its whole path, like D:\\Pictures\\Screenshots."), true); return; }
        if (into == settings.ShotFolder && question == settings.ShotAsk) return;
        settings.ShotFolder = into;
        settings.ShotAsk = question;
        Say("", false);
        Save();
        if (!folder.IsKeyboardFocused) folder.Text = settings.Shots;
    }

    void Key(string keys)
    {
        if (keys.Length > 0 && settings.Bots.Any(b => b.Hotkey == keys)) { Say(Lang.T("A bot has the shortcut {0} already.", keys), true); return; }
        if (keys.Length > 0 && settings.VoiceKey == keys) { Say(Lang.T("The shortcut {0} is the one that listens already.", keys), true); return; }
        hotkey.Text = keys;
        if (settings.ShotKey == keys) return;
        settings.ShotKey = keys;
        Say(keys.Length > 0 ? Lang.T("Press {0} in any program for a screenshot.", keys) : "", false);
        Save();
        // Taken at once, so that the page says of this one whether the tray has it. With the keyboard still in the box they rest again.
        links.Rekey();
        if (hotkey.IsKeyboardFocused) links.Rest(true);
        Look();
    }
}
