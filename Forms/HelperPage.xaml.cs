using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

// A page of the servers window for a server that Quick ask uses besides Basalt: Hindsight for memory, or SearXNG for web search.
// It shows how that server is while the window is open. It has no OK: what is typed is kept when its box is left, and when the window closes.
sealed partial class HelperPage : UserControl
{
    readonly Settings settings;
    readonly HelperCard card;
    string seen, filled;            // what the boxes were filled from, and with
    bool told;                      // the line says what a test brought

    public Action Kept = () => { };     // another server is set up now

    public HelperPage(Settings settings, HelperCard card)
    {
        InitializeComponent();
        this.settings = settings;
        this.card = card;
        DataContext = card;
        var search = card as SearchCard;
        about.Text = search == null ? Lang.T("Quick ask's bots remember conversations on this server. Each of them can have a bank of its own.")
            : Lang.T("The model may search the web through this server. It passes the words on to public search engines.");
        test.Content = search == null ? Lang.T("Connect") : Lang.T("Test");
        test.ToolTip = search == null ? Lang.T("Asks Hindsight for its memory banks, to see that the address and the key are right.")
            : Lang.T("Asks whether SearXNG is there and gives its results to programs. It searches for nothing.");
        listed.Text = search == null ? Lang.T("Memory banks") : Lang.T("Search engines");
        items.ItemTemplate = (DataTemplate)Resources[search == null ? "Bank" : "Engine"];
        items.ItemsPanel = (ItemsPanelTemplate)Resources[search == null ? "Rows" : "Wrap"];
        keyRow.Visibility = card.Keyed ? Visibility.Visible : Visibility.Collapsed;
        more.Visibility = triedSays.Visibility = search == null ? Visibility.Collapsed : Visibility.Visible;
        test.Click += (s, e) => Test();
        tried.Click += (s, e) => Try(search);
        web.Click += (s, e) => { if (card.At != null) Open(card.At.Address + "/"); };
        show.Click += (s, e) => key.Shown = show.IsChecked == true;
        address.LostFocus += (s, e) => Keep(false);
        key.LostFocus += (s, e) => Keep(false);
        // What a test said is old once the state is another one.
        card.Turned += () => { if (told) Say("", false); tried.IsEnabled = web.IsEnabled = card.At != null; };
        card.Show();
        Fill();
        if (search == null && settings.Memory == null)
        {
            // Only offered: it is kept once Connect is pressed, or something is changed.
            string there = Memory.Suggested(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (there != null) { address.Text = there; filled = Now; Say(Lang.T("Hindsight's add-on for coding agents uses this one. Press Connect to use it here too."), false); }
        }
    }

    public void Enter() { address.Focus(); }

    string Now { get { return address.Text.Trim() + "\n" + key.Text.Trim(); } }
    static string Mark(Settings.Remote r) { return r == null ? "" : r.Address + "\n" + r.Key; }

    void Fill()
    {
        Settings.Remote at = card.At;
        seen = Mark(at);
        address.Text = at == null ? "" : at.Address;
        key.Text = at == null ? "" : at.Key;
        filled = Now;
    }

    // Called every one and a half seconds while the window is open.
    public void Look()
    {
        // The settings file was edited: the boxes follow, unless something is being typed.
        if (seen != Mark(card.At) && filled == Now) Fill();
        card.Tick();
    }

    void Say(string words, bool bad) { told = false; Ui.Tone.Say(says, words, bad); }

    static string Form { get { return Lang.T("Give the address like 192.168.1.20:8888."); } }

    // The server as it is typed. Null with wrong false: none. A key that only another Windows account can read stays as it is.
    Settings.Remote Typed(out bool wrong)
    {
        string t = address.Text.Trim(), k = card.Keyed ? key.Text.Trim() : "", a = Settings.Address(t, 8888);
        wrong = t.Length > 0 && a == null;
        if (a == null) return null;
        Settings.Remote old = card.At;
        return new Settings.Remote(card.Name, a, k, old != null && old.Address == a && k.Length == 0 ? old.Kept : null);
    }

    // Saves what was changed. An address that cannot be one is said and not kept. use: also the one that was only offered.
    public void Keep(bool use)
    {
        if (!use && Now == filled) return;
        bool wrong;
        Settings.Remote now = Typed(out wrong), old = card.At;
        if (wrong) { Say(Form, true); return; }
        filled = Now;
        if (now == null ? old == null : now.Same(old)) return;
        card.At = now;
        seen = Mark(now);
        Say("", false);
        settings.Save();
        card.Tick();
        Kept();
    }

    void Test()
    {
        bool wrong;
        Settings.Remote at = Typed(out wrong);
        if (at == null) { if (!wrong) Keep(false); Say(Form, true); return; }
        Keep(true);
        test.IsEnabled = false;
        Say(Lang.T("Asking {0}", at.Address), false);
        card.Test((words, bad) => { test.IsEnabled = true; Say(words, bad); told = true; });
    }

    void Try(SearchCard search)
    {
        Keep(false);
        tried.IsEnabled = false;
        Ui.Tone.Say(triedSays, Lang.T("Searching the web"), false);
        search.Try((words, bad) => { tried.IsEnabled = card.At != null; Ui.Tone.Say(triedSays, words, bad); });
    }

    static void Open(string address)
    {
        try { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is System.IO.IOException) { }
    }
}
