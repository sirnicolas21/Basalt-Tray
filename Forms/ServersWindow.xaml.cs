using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

// The window with the Basalt servers: this PC's own and the ones on other PCs that the user named.
// While it is open each of them is asked for its state and figures. One of them is the one that the tray
// and the overlay follow, and it is chosen here. Two more pages have the servers that Quick ask uses besides Basalt.
// Each page has a light at its name: the first one for the Basalt that is followed.
sealed partial class ServersWindow : Ui.Pane
{
    const int MostFound = 24;       // as many servers from a search are shown: each one is asked for as long as the window is open

    // Set by the tray.
    public Func<Settings.Remote, string> Follow = r => null;        // null for this PC. Returns what to say, or null after a no
    public Func<Settings.Remote, string> Voice = r => null;         // gives that one the tag for voice, null for this PC. Returns what to say
    public Func<bool> Hears = () => false;                          // this PC has a speech program of its own
    public Action Changed = () => { };                              // the list in the settings was changed here
    public Action Kept = () => { };                                 // another server for memory or web search is set up

    readonly Settings settings;
    readonly Server server;
    readonly HelperCard[] helped;
    readonly HelperPage[] helpers;       // the second page and the third
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly SynchronizationContext ui;
    // The servers that are silent have a crew of their own: each look at one waits until its time has run out, and the ones
    // that do answer are not to wait behind a row of those.
    readonly Crew crew = new Crew(8), slow = new Crew(4);
    readonly ObservableCollection<ServerCard> cards = new ObservableCollection<ServerCard>();
    List<Settings.Remote> seen;         // the settings' list that the cards were made from
    string seenFollowing, seenHearing;
    bool seenHears, asking;         // asking: a server is being asked whether it takes speech
    ServerCard chosen;
    int tick, mapMissed;
    bool finding, building, gone;

    // page: 0 for the Basalt servers, 1 for the memory server, 2 for the web search.
    public ServersWindow(Settings settings, Server server, int page = 0)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.settings = settings;
        this.server = server;
        helped = new HelperCard[] { new MemoryCard(settings, ui), new SearchCard(settings, ui) };
        helpers = helped.Select(c => new HelperPage(settings, c) { Kept = () => Kept() }).ToArray();
        second.Content = helpers[0]; second.Header = helped[0];
        third.Content = helpers[1]; third.Header = helped[1];
        Start(1120, 720);

        list.ItemsSource = cards;
        list.SelectionChanged += (s, e) =>
        {
            if (building) return;
            // One of them is always the selected one, also after a click with Ctrl.
            if (list.SelectedItem == null) list.SelectedItem = chosen; else Choose((ServerCard)list.SelectedItem);
        };
        list.MouseDoubleClick += (s, e) =>
        {
            bool on = e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) != null;     // and not on the scroll bar
            if (on && follow.IsEnabled) Turn();
        };
        list.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter && follow.IsEnabled) Turn();
            else if (e.Key == Key.Enter && chosen != null && chosen.Found) Edit(chosen);
            else if (e.Key == Key.Delete && remove.IsEnabled) Remove();
            else if (e.Key == Key.F2 && edit.IsEnabled) Edit(chosen);
            else return;
            e.Handled = true;
        };
        map.Turned += Board;
        StateChanged += (s, e) => map.Still = WindowState == WindowState.Minimized;       // nobody sees it move then
        tabs.SelectionChanged += (s, e) => { if (e.OriginalSource == tabs) Turned(); };
        add.Click += (s, e) => Edit(null);
        find.Click += (s, e) => Find();
        edit.Click += (s, e) => Edit(chosen);
        remove.Click += (s, e) => Remove();
        open.Click += (s, e) => { if (chosen != null) Launch(chosen.Address + "/"); };
        follow.Click += (s, e) => Turn();
        voice.Click += (s, e) => Hear();
        close.Click += (s, e) => Close();
        timer.Tick += (s, e) => Look();
        Loaded += (s, e) =>
        {
            Native.SetForegroundWindow(Handle);
            Enter();
            Told(null);     // the tray has said by now whether this PC has a speech program
        };
        Closed += (s, e) => { gone = true; foreach (HelperCard c in helped) c.End(); timer.Stop(); crew.End(); slow.End(); };

        Build(settings.Following);
        timer.Start();
        Page = page;
    }

    public int Page { get { return tabs.SelectedIndex; } set { tabs.SelectedIndex = value; } }

    void Turned()
    {
        bool basalt = Page == 0;
        foreach (HelperPage p in helpers) p.Keep(false);
        left.Visibility = open.Visibility = voice.Visibility = follow.Visibility = basalt ? Visibility.Visible : Visibility.Hidden;
        // The keyboard goes along to the page, as when another window asked for it. On the tab itself it stays, for the arrow keys.
        // Later: what is on the page is not there yet.
        if (IsLoaded) Dispatcher.BeginInvoke(new Action(() => { if (gone || Keyboard.FocusedElement is TabItem) return; Enter(); }), DispatcherPriority.Loaded);
    }

    void Enter() { if (Page == 0) Hold(); else helpers[Page - 1].Enter(); }

    // The keyboard goes to the chosen card. The arrow keys go on from the card that has it, and from the first one when none has.
    void Hold()
    {
        ListBoxItem line = chosen == null ? null : list.ItemContainerGenerator.ContainerFromItem(chosen) as ListBoxItem;
        if (line == null && chosen != null) { list.UpdateLayout(); line = list.ItemContainerGenerator.ContainerFromItem(chosen) as ListBoxItem; }
        if (line != null) line.Focus(); else list.Focus();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        foreach (HelperPage p in helpers) p.Keep(false);
        base.OnClosing(e);
    }

    // ---- the cards ----

    // Makes the cards from the settings. A card that was there keeps what it knows, but for what another key brought.
    // select: the address to choose, "" for this PC, null for the one that is chosen now.
    void Build(string select)
    {
        seen = settings.Servers;
        seenFollowing = settings.Following;
        seenHearing = settings.Hearing;
        seenHears = Hears();
        ServerCard[] before = cards.ToArray();
        var now = new List<ServerCard> { before.FirstOrDefault(c => c.Here) ?? new ServerCard() };
        now[0].Name = Lang.T("This PC");
        now[0].Address = server.Here;
        foreach (Settings.Remote r in seen)
        {
            ServerCard c = before.FirstOrDefault(o => !o.Here && o.Address == r.Address) ?? new ServerCard();
            if (c.At != null && c.At.Key != r.Key) { c.Stats = null; c.NoKey = c.BadKey = false; }      // those were the old key's
            c.At = r; c.Found = false; c.Name = r.Name; c.Address = r.Address;
            now.Add(c);
        }
        foreach (ServerCard c in before) if (c.Found && now.All(o => o.Address != c.Address)) now.Add(c);
        // Those that stay are not taken out: the list keeps its place.
        building = true;
        foreach (ServerCard c in before) if (!now.Contains(c)) cards.Remove(c);
        for (int i = 0; i < now.Count; i++)
        {
            int at = cards.IndexOf(now[i]);
            if (at < 0) cards.Insert(i, now[i]); else if (at != i) cards.Move(at, i);
        }
        building = false;
        // This PC's own is the first card. A listed one may have the same address, and is looked for after it.
        ServerCard want = select == null ? null : select.Length == 0 ? cards[0] : cards.Skip(1).FirstOrDefault(c => c.Address == select);
        if (!cards.Contains(chosen)) chosen = null;
        Choose(want ?? chosen ?? cards[0]);
        ShowAll();          // a new card says nothing of itself before it was shown once
        Look();
    }

    void Choose(ServerCard c)
    {
        if (c != chosen)
        {
            chosen = c;
            map.Reset();
            mapMissed = 0;
            c.Mapless = false;
            TakeMap(c, null);
            // Asked at once, for its map. What is known of it stays on show meanwhile.
            if (c.Asking) c.Again = true; else Ask(c);
        }
        if (list.SelectedItem != c) { building = true; list.SelectedItem = c; building = false; }
        list.ScrollIntoView(c);
        if (list.IsKeyboardFocusWithin) Hold();
        Show(c);
        detail.DataContext = c;
        Sync();
    }

    bool Followed(ServerCard c) { return c.Here ? settings.Following.Length == 0 : c.At != null && c.At.Address == settings.Following; }

    // It has the tag for voice. This PC has it when no other has, once its speech program is here.
    bool Heard(ServerCard c) { return c.Here ? settings.Hearing.Length == 0 && Hears() : c.At != null && c.At.Address == settings.Hearing; }

    void Show(ServerCard c)
    {
        c.Show(Followed(c), Heard(c));
        if (c.Followed) first.Header = c;
        if (c == chosen) Board();
    }

    // The map, or why there is none.
    void Board()
    {
        why.Text = map.Empty && chosen != null ? chosen.Mapped : "";
        double share = map.Map.Vram;
        vram.Text = double.IsNaN(share) ? "" : (share * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "% " + Lang.T("in VRAM");
    }

    void Sync()
    {
        ServerCard c = chosen;
        bool on = c != null, followed = on && Followed(c);
        edit.IsEnabled = on && !c.Here && !c.Found;
        remove.IsEnabled = on && !c.Here;
        open.IsEnabled = on && c.Health != null;
        follow.Content = followed ? Lang.T("Followed") : Lang.T("Follow this server");
        follow.IsEnabled = on && !c.Found && !followed;
        bool heard = on && Heard(c);
        voice.Content = heard ? Lang.T("Used for voice") : on && c.Here && !Hears() ? Lang.T("Set up voice…") : Lang.T("Use for voice");
        voice.IsEnabled = on && !c.Found && !heard && !asking;
        find.IsEnabled = !finding;
    }

    void ShowAll()
    {
        foreach (ServerCard c in cards) Show(c);
        Sync();
    }

    // ---- asking the servers ----

    void Look()
    {
        foreach (HelperPage p in helpers) p.Look();
        // The settings file was edited, or the tray followed another one.
        if (settings.Servers != seen) { Build(null); return; }
        if (settings.Following != seenFollowing) { seenFollowing = settings.Following; ShowAll(); }
        // The tag for voice went elsewhere, or this PC's speech program has arrived.
        if (settings.Hearing != seenHearing || Hears() != seenHears) { seenHearing = settings.Hearing; seenHears = Hears(); ShowAll(); }
        cards[0].Address = server.Here;
        tick++;
        foreach (ServerCard c in cards.ToArray())
        {
            // One that is silent, or that was only found, is asked every fourth time: each look waits for its answer.
            bool seldom = c != chosen && c.Look != null && (c.Found || c.Missed > 1);
            if (!seldom || tick % 4 == 0) Ask(c, seldom);
        }
    }

    static bool Same(Settings.Remote a, Settings.Remote b)
    {
        return a == b || a != null && b != null && a.Address == b.Address && a.Key == b.Key;
    }

    // seldom: it did not answer the last times, so this look is likely to wait for nothing as well.
    void Ask(ServerCard c, bool seldom = false)
    {
        if (c.Asking) return;
        string at = c.Address, key = c.At != null ? c.At.Key : "";
        Settings.Remote asked = c.At;
        if (c.Here)
        {
            if (!server.Running) { c.Down = true; c.Absent = !server.Installed; Take(c, null); return; }
            try { key = server.HereKey; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { key = ""; }
        }
        c.Down = false;
        c.Asking = true;
        // One that was only found is asked for its figures while it is the chosen one. The map is the chosen one's alone.
        bool figures = !c.Found || c == chosen, wantMap = c == chosen;
        (seldom ? slow : crew).Do(() =>
        {
            Probe a = Probe.Safe(at, key, figures, wantMap);
            ui.Post(x =>
            {
                c.Asking = false;
                if (gone || !cards.Contains(c)) return;
                bool again = c.Again;
                c.Again = false;
                // Edited meanwhile: that was the answer for the old address or key.
                if (c.Address != at || !Same(c.At, asked)) { Ask(c); return; }
                Take(c, a);
                if (again) Ask(c);
            }, null);
        });
    }

    // a: what the look brought. Null: this PC's Basalt does not run, so there was nothing to ask.
    void Take(ServerCard c, Probe a)
    {
        if (!c.Take(a)) return;
        if (c == chosen) { TakeMap(c, a); Sync(); }
        Show(c);
    }

    // a: the look that was just taken. Null: the card was only chosen, and what it knows is shown.
    void TakeMap(ServerCard c, Probe a)
    {
        bool loading = Probe.Flag(c.Health, "loading"), loaded = Probe.Flag(c.Health, "loaded") && !loading;
        if (loading) map.Map.Load(Math.Max(0, Json.Percent(c.Health)) / 100.0);
        else map.Map.EndLoad(loaded && c.Stats != null);
        ExpertMap.Sample sample = a == null ? null : a.Sample;
        if (a != null && c.Stats != null && loaded) c.Mapless = a.Mapless;
        if (sample != null) mapMissed = 0;
        // A map that did not come this once does not take the last one away.
        else if (a != null && !a.Mapless && loaded && c.Stats != null && map.Map.HasData && ++mapMissed <= 3) return;
        map.Map.Show(sample);
        map.Changed();
    }

    // ---- what the buttons do ----

    void Turn()
    {
        ServerCard c = chosen;
        if (c == null || c.Found) return;
        string said = Follow(c.At);
        if (gone) return;
        if (said != null) line.Text = said;
        seenFollowing = settings.Following;
        ShowAll();
    }

    // Gives the selected server the tag for voice. Another PC's is asked first whether it takes speech: Basalt does not.
    void Hear()
    {
        ServerCard c = chosen;
        if (c == null || c.Found || asking) return;
        if (c.Here) { Told(Voice(null)); return; }
        Settings.Remote at = c.At;
        asking = true;
        Sync();
        line.Text = Lang.T("Asking {0}", at.Address);
        crew.Do(() =>
        {
            string no = Speech.Cannot(at.Address, at.Key);
            ui.Post(_ =>
            {
                if (gone) return;
                asking = false;
                if (no == null) Told(Voice(at)); else { line.Text = no; Sync(); }
            }, null);
        });
    }

    void Told(string said)
    {
        if (gone) return;
        if (said != null) line.Text = said;
        seenHearing = settings.Hearing;
        seenHears = Hears();
        ShowAll();
    }

    // The button on the card of one that was found.
    void Add(object sender, RoutedEventArgs e)
    {
        var c = (ServerCard)((FrameworkElement)sender).DataContext;
        Choose(c);
        Edit(c);
    }

    // For someone who has no Basalt on this PC and wants to follow another one: asks for it at once.
    public void Welcome()
    {
        line.Text = Lang.T("Add the server by its address, or press Find on my network.");
        Edit(null);
    }

    // Adds a server (null), or changes one. One that was found is added with what is known of it.
    void Edit(ServerCard c)
    {
        Settings.Remote old = c == null ? null : c.At;
        var d = new ServerDialog(settings, old, c == null ? "" : c.Name, c == null ? "" : c.Address, server.Here);
        d.Wait(Handle);
        Settings.Remote made = d.Result;
        if (made == null || gone) return;
        var all = new List<Settings.Remote>(settings.Servers);
        int at = old == null ? -1 : all.FindIndex(r => r.Address == old.Address);
        if (at >= 0) all[at] = made; else all.Add(made);
        if (old != null && settings.Following == old.Address) settings.Following = made.Address;
        if (old != null && settings.Hearing == old.Address) settings.Hearing = made.Address;
        settings.Servers = all;
        settings.Save();
        // One that was only found, or that has another address now, starts anew: what its card knew was about another server.
        if (c != null && (c.Found || c.Address != made.Address)) Forget(c);
        Changed();
        line.Text = "";
        Build(made.Address);
        // Without a Basalt on this PC there is nothing else to follow.
        if (old == null && settings.Following.Length == 0 && !server.Installed) Turn();
    }

    void Forget(ServerCard c)
    {
        building = true;
        cards.Remove(c);
        building = false;
        if (c == chosen) chosen = null;
    }

    void Remove()
    {
        ServerCard c = chosen;
        if (c == null || c.Here) return;
        if (c.Found) { Forget(c); Build(""); return; }
        bool followed = Followed(c);
        var q = new Question(Lang.T("Remove {0} from the list?", c.Name)
            + (followed ? "\n\n" + Lang.T("The tray follows it now, and goes back to Basalt on this PC.") : ""), false);
        q.Wait(Handle);
        if (!q.Yes || gone) return;
        var all = new List<Settings.Remote>(settings.Servers);
        all.RemoveAll(r => r.Address == c.Address);
        if (followed) settings.Following = "";
        if (settings.Hearing == c.Address) settings.Hearing = "";
        settings.Servers = all;
        settings.Save();
        Changed();
        line.Text = "";
        chosen = null;
        Build("");
    }

    void Find()
    {
        if (finding) return;
        finding = true;
        Sync();
        line.Text = Lang.T("Looking for Basalt on this PC's network");
        int port = 11434;
        try { port = server.Port; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        string[] listed = settings.Servers.Select(r => r.Address).ToArray();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<string[]> got = null;
            bool looked = false;
            try { got = Discover.Run(port == 11434 ? new[] { 11434 } : new[] { 11434, port }, listed); looked = true; }
            catch (Exception) { }       // whatever Windows says about its networks, it ends here
            ui.Post(x => Found(got, looked), null);
        });
    }

    // What a search brought, each as name, address and the name that the list has for it. got null: there was nothing to
    // search in, or with looked false the search could not be done.
    void Found(List<string[]> got, bool looked)
    {
        if (gone) return;
        finding = false;
        Sync();
        if (got == null) { line.Text = looked ? Lang.T("This PC is on no private network to look in.") : Lang.T("The search could not be done."); return; }
        // New is one that is not on the list, under its number or under the name that the list has for it.
        var fresh = got.Where(f => f[2] == null && cards.All(c => c.Address != f[1])).ToList();
        // One that an earlier search found, and that still waits here to be added, is found this time as well.
        int waiting = got.Count(f => f[2] == null && cards.Any(c => c.Found && c.Address == f[1]));
        var shown = fresh.Take(Math.Max(0, MostFound - cards.Count(c => c.Found))).ToList();
        foreach (string[] f in shown) { var c = new ServerCard { Found = true, Name = f[0], Address = f[1] }; c.Show(false); cards.Add(c); }
        int all = fresh.Count + waiting, there = shown.Count + waiting;
        line.Text = all == 0 ? got.Count > 0 ? Lang.T("Every Basalt that answered is on the list already.") : Lang.T("No other Basalt answered on this PC's network.")
            : Lang.T("Found {0} on the network. Add the ones that are yours, with their API key.", all)
                + (there < all ? " " + Lang.T("Only {0} of them are shown.", there) : "");
        if (shown.Count > 0) Choose(cards.First(c => c.Address == shown[0][1]));
        Look();
    }

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { line.Text = e.Message; }
    }
}
