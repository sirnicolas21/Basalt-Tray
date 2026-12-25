using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

// The page of the servers window with the two servers that Quick ask uses besides Basalt: Hindsight for memory, and SearXNG
// for web search. It has no OK: what is typed is kept when its box is left, and when the window closes.
sealed class HelpersPage : Panel
{
    const int Caption = 110, Box = 330, Line = 24, Row = 32, Wide = 640;

    readonly Settings settings;
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    readonly TextBox address = new TextBox(), key = new TextBox { UseSystemPasswordChar = true }, search = new TextBox();
    readonly CheckBox show = new CheckBox { FlatStyle = FlatStyle.System };
    readonly Button connect = new Button { FlatStyle = FlatStyle.System }, test = new Button { FlatStyle = FlatStyle.System };
    readonly Label memorySays = new Label { UseMnemonic = false }, searchSays = new Label { UseMnemonic = false };
    readonly List<KeyValuePair<Control, Rectangle>> places = new List<KeyValuePair<Control, Rectangle>>();
    readonly List<Label> heads = new List<Label>();
    readonly ToolTip tips = new ToolTip();
    Settings.Remote seen;           // what the boxes were filled from
    string seenSearch, filled, filledSearch;

    public Action Kept = () => { };     // another server is set up now

    public HelpersPage(Settings settings)
    {
        this.settings = settings;
        AutoScroll = true;
        int y = 6;
        Head(Lang.T("Memory: Hindsight"), y); y += 26;
        Words(Lang.T("Quick ask's bots remember conversations on this server. Each of them can have a bank of its own."), 0, y, Wide, 36); y += 42;
        Words(Lang.T("Address"), 0, y, Caption, Line); Put(address, Caption, y, Box, Line); Put(connect, Caption + Box + 10, y - 1, 100, Line + 2); y += Row;
        Words(Lang.T("API key"), 0, y, Caption, Line); Put(key, Caption, y, Box, Line); Put(show, Caption + Box + 12, y, 110, Line); y += Row - 2;
        Put(memorySays, Caption, y, Wide - Caption, 36); y += 56;
        Head(Lang.T("Web search: SearXNG"), y); y += 26;
        Words(Lang.T("The model may search the web through this server. It passes the words on to public search engines."), 0, y, Wide, 36); y += 42;
        Words(Lang.T("Address"), 0, y, Caption, Line); Put(search, Caption, y, Box, Line); Put(test, Caption + Box + 10, y - 1, 100, Line + 2); y += Row - 2;
        Put(searchSays, Caption, y, Wide - Caption, 36); y += 56;
        Words(Lang.T("What you type here is kept when you leave its box. Empty: Quick ask works without that server."), 0, y, Wide, 36);

        connect.Text = Lang.T("Connect");
        test.Text = Lang.T("Test");
        show.Text = Lang.T("Show");
        tips.SetToolTip(address, Lang.T("Like 192.168.1.20 or pc-name:8890. Without a port it is 8888."));
        tips.SetToolTip(search, Lang.T("Like 192.168.1.20 or pc-name:8890. Without a port it is 8888."));
        tips.SetToolTip(key, Lang.T("Only when your Hindsight asks for one."));
        tips.SetToolTip(connect, Lang.T("Asks Hindsight for its memory banks, to see that the address and the key are right."));
        tips.SetToolTip(test, Lang.T("Asks whether SearXNG is there and gives its results to programs. It searches for nothing."));
        connect.Click += (s, e) => Connect();
        test.Click += (s, e) => Test();
        show.CheckedChanged += (s, e) => key.UseSystemPasswordChar = !show.Checked;
        address.Leave += (s, e) => Keep(false);
        key.Leave += (s, e) => Keep(false);
        search.Leave += (s, e) => Keep(false);
        Fill();
        if (settings.Memory == null)
        {
            // Only offered: it is kept once Connect is pressed, or something is changed.
            string there = Memory.Suggested(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (there != null) { address.Text = there; filled = Now; Say(memorySays, Lang.T("Hindsight's add-on for coding agents uses this one. Press Connect to use it here too."), false); }
        }
    }

    void Put(Control c, int x, int y, int w, int h) { places.Add(new KeyValuePair<Control, Rectangle>(c, new Rectangle(x, y, w, h))); Controls.Add(c); }
    void Words(string t, int x, int y, int w, int h) { Put(new Label { Text = t, UseMnemonic = false, TextAlign = h == Line ? ContentAlignment.MiddleLeft : ContentAlignment.TopLeft, ForeColor = h == Line ? ForeColor : SystemColors.GrayText }, x, y, w, h); }
    void Head(string t, int y) { var l = new Label { Text = t, UseMnemonic = false }; heads.Add(l); Put(l, 0, y, Wide, 22); }

    public void Arrange(float scale, Font plain, Font bold)
    {
        Func<int, int> px = v => (int)Math.Round(v * scale);
        SuspendLayout();
        AutoScrollPosition = Point.Empty;
        foreach (var p in places) { p.Key.Font = heads.Contains(p.Key as Label) ? bold : plain; p.Key.SetBounds(px(p.Value.X), px(p.Value.Y), px(p.Value.Width), px(p.Value.Height)); }
        ResumeLayout();
    }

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

    static void Say(Label l, string t, bool bad)
    {
        l.ForeColor = bad ? (Application.IsDarkModeEnabled ? Color.FromArgb(240, 150, 120) : Color.FromArgb(180, 50, 30)) : SystemColors.GrayText;
        l.Text = t;
    }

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
        connect.Enabled = false;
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
        test.Enabled = false;
        Say(searchSays, Lang.T("Asking {0}", at), false);
        ThreadPool.QueueUserWorkItem(_ => Answer(test, searchSays, WebSearch.Wrong(at), Lang.T("SearXNG is there and can be used.")));
    }

    void Answer(Button b, Label l, string wrong, string fine)
    {
        try { ui.Post(x => { if (IsDisposed) return; b.Enabled = true; Say(l, wrong ?? fine, wrong != null); }, null); }
        catch (InvalidOperationException) { }       // the program is closing
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }
}
