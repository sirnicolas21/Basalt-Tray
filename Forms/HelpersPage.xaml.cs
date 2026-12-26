using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;

// The page of the servers window with the two servers that Quick ask uses besides Basalt: Hindsight for memory, and SearXNG
// for web search. It has no OK: what is typed is kept when its box is left, and when the window closes.
sealed partial class HelpersPage : UserControl
{
    readonly Settings settings;
    readonly SynchronizationContext ui;
    Settings.Remote seen;           // what the boxes were filled from
    string seenSearch, filled, filledSearch;

    public Action Kept = () => { };     // another server is set up now

    public HelpersPage(Settings settings)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.settings = settings;
        connect.Click += (s, e) => Connect();
        test.Click += (s, e) => Test();
        show.Click += (s, e) => key.Shown = show.IsChecked == true;
        address.LostFocus += (s, e) => Keep(false);
        key.LostFocus += (s, e) => Keep(false);
        search.LostFocus += (s, e) => Keep(false);
        Fill();
        if (settings.Memory == null)
        {
            // Only offered: it is kept once Connect is pressed, or something is changed.
            string there = Memory.Suggested(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (there != null) { address.Text = there; filled = Now; Say(memorySays, Lang.T("Hindsight's add-on for coding agents uses this one. Press Connect to use it here too."), false); }
        }
    }

    public void Enter() { address.Focus(); }

    string Now { get { return address.Text.Trim() + "\n" + key.Text.Trim(); } }

    void Fill()
    {
        seen = settings.Memory;
        seenSearch = settings.Search;
        address.Text = seen == null ? "" : seen.Address;
        key.Text = seen == null ? "" : seen.Key;
        search.Text = seenSearch;
        filled = Now;
        filledSearch = search.Text.Trim();
    }

    // The settings file was edited: the boxes follow, unless something is being typed.
    public void Look()
    {
        if ((seen != settings.Memory || seenSearch != settings.Search) && filled == Now && filledSearch == search.Text.Trim()) Fill();
    }

    static void Say(TextBlock line, string words, bool bad) { Ui.Tone.Say(line, words, bad); }

    static string Form { get { return Lang.T("Give the address like 192.168.1.20:8888."); } }

    // Hindsight as it is typed. Null with wrong false: none. A key that only another Windows account can read stays as it is.
    Settings.Remote Typed(out bool wrong)
    {
        string t = address.Text.Trim(), k = key.Text.Trim(), a = Settings.Address(t, 8888);
        wrong = t.Length > 0 && a == null;
        if (a == null) return null;
        Settings.Remote old = settings.Memory;
        return new Settings.Remote("Hindsight", a, k, old != null && old.Address == a && k.Length == 0 ? old.Kept : null);
    }

    // Saves what was changed. An address that cannot be one is said and not kept. use: also the one that was only offered.
    public void Keep(bool use)
    {
        bool wrong, changed = false;
        if (use || Now != filled)
        {
            Settings.Remote now = Typed(out wrong), old = settings.Memory;
            if (wrong) Say(memorySays, Form, true);
            else
            {
                if (now == null ? old != null : !now.Same(old)) { settings.Memory = now; changed = true; Say(memorySays, "", false); }
                filled = Now;
            }
        }
        string s = search.Text.Trim(), finder = s.Length == 0 ? "" : Settings.Address(s, 8888);
        if (s != filledSearch)
        {
            if (finder == null) Say(searchSays, Form, true);
            else
            {
                if (finder != settings.Search) { settings.Search = finder; changed = true; Say(searchSays, "", false); }
                filledSearch = s;
            }
        }
        if (!changed) return;
        seen = settings.Memory;
        seenSearch = settings.Search;
        settings.Save();
        Kept();
    }

    void Connect()
    {
        bool wrong;
        Settings.Remote at = Typed(out wrong);
        if (at == null) { if (!wrong) Keep(false); Say(memorySays, Form, true); return; }
        Keep(true);
        connect.IsEnabled = false;
        Say(memorySays, Lang.T("Asking {0}", at.Address), false);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Memory.Bank> got;
            string why = Memory.Ask(at, out got);
            Answer(connect, memorySays, why, why != null ? null : got.Count == 1 ? Lang.T("Connected. It has 1 memory bank.") : Lang.T("Connected. It has {0} memory banks.", got.Count));
        });
    }

    void Test()
    {
        string at = Settings.Address(search.Text, 8888);
        if (at == null) { if (search.Text.Trim().Length == 0) Keep(false); Say(searchSays, Form, true); return; }
        Keep(false);
        test.IsEnabled = false;
        Say(searchSays, Lang.T("Asking {0}", at), false);
        ThreadPool.QueueUserWorkItem(_ => Answer(test, searchSays, WebSearch.Wrong(at), Lang.T("SearXNG is there and can be used.")));
    }

    void Answer(Button b, TextBlock line, string wrong, string fine)
    {
        ui.Post(x => { b.IsEnabled = true; Say(line, wrong ?? fine, wrong != null); }, null);
    }
}
