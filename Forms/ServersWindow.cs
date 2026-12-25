using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// The window with the Basalt servers: this PC's own and the ones on other PCs that the user named.
// While it is open each of them is asked for its state and figures. One of them is the one that the tray
// and the overlay follow, and it is chosen here. A second page has the servers that Quick ask uses besides Basalt.
class ServersWindow : Form
{
    const int Edge = 14, CardHigh = 84, CardGap = 8, ListWide = 372;
    const int MostFound = 24;       // as many servers from a search are shown: each one is asked for as long as the window is open

    // Set by the tray.
    public Func<Settings.Remote, string> Follow = r => null;        // null for this PC. Returns what to say, or null after a no
    public Action Changed = () => { };                              // the list in the settings was changed here
    public Action Kept = () => { };                                 // another server for memory or web search is set up

    class Card
    {
        public Settings.Remote At;          // null: this PC, or one that was only found
        public bool Found;                  // found on the network, and not on the user's list
        public string Name, Address;
        public Server.Look Look;            // the last look at it. Null: none yet, or this PC's Basalt does not run
        public Dictionary<string, object> Health;       // what it said of itself then, or null
        public Dictionary<string, double> Stats;        // its figures, or null
        public bool NoKey, BadKey;          // it asks for a key and none is kept for it, it turned its key down
        public bool Mapless;                // its model has no expert map
        public bool Asking, Again, Down;    // a look is on its way, one more is wanted right after it, this PC's Basalt does not run
        public bool Asked;                  // the last look asked for its figures
        public int Missed;                  // looks in a row that nothing answered
        public int Lost;                    // looks in a row whose figures did not come, though they were asked for and no key was in the way
        public long Ms = -1;
        public readonly List<float> Speeds = new List<float>();     // tokens a second at each look, the newest last
        public bool Here { get { return At == null && !Found; } }
        public double Stat(string name) { double v; return Stats != null && Stats.TryGetValue("basalt_" + name, out v) ? v : double.NaN; }
        public bool Busy { get { return Stat("requests_running") > 0; } }
        // Tokens a second as a figure that can be drawn: 0 where the server gives none.
        public double Speed { get { double v = Stat("decode_tokens_per_second"); return v > 0 ? v : 0; } }
    }

    // What one look at a server brought.
    public class Answer
    {
        public Server.Look Look;                        // how it is, or why that is not known
        public Dictionary<string, double> Figures;      // null: none came
        public ExpertMap.Sample Sample;                 // its map, when that was asked for and it has one
        public bool NoKey, BadKey;                      // it asks for a key and none was given, it turned the key down
        public bool Asked, Lost;                        // its figures were asked for. Lost: and did not come, though no key was in the way
        public bool Mapless;                            // it was asked for its map, and its model has none
    }

    // Draws itself, and takes the arrow keys.
    class Canvas : Control
    {
        public Canvas(bool keys)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, keys);
            TabStop = keys;
        }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    }

    // The window's own few threads. A server that is slow to answer, or does not answer at all, keeps one of these waiting,
    // and not one of the shared ones that the tray's and the overlay's own looks run on.
    sealed class Crew
    {
        readonly int most;
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        volatile bool over;
        int threads, open;      // open: the jobs that were given and are not done yet

        public Crew(int most) { this.most = most; }

        // Called on the window's thread.
        public void Do(Action job)
        {
            if (over) return;
            int now = Interlocked.Increment(ref open);
            work.Add(job);
            if (threads >= most || threads >= now) return;
            threads++;
            new Thread(Run) { IsBackground = true, Name = "Basalt servers" }.Start();
        }

        void Run()
        {
            foreach (Action job in work.GetConsumingEnumerable())
            {
                try { if (!over) job(); }
                catch (Exception) { }       // a job ends its own errors. Should one not, this thread goes on, and the tray with it
                Interlocked.Decrement(ref open);
            }
        }

        // The window closes: what still waits is not done, and the threads end.
        public void End() { over = true; work.CompleteAdding(); }
    }

    readonly Settings settings;
    readonly Server server;
    readonly Canvas list = new Canvas(true), detail = new Canvas(false);
    readonly TabStrip tabs = new TabStrip("Basalt", Lang.T("Memory and web search"));
    readonly HelpersPage helpers;
    readonly ToolTip tips = new ToolTip();
    readonly Label hint = new Label { AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft },
        line = new Label { AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };        // a server's name may have an & in it
    readonly Button add = new Button(), find = new Button(), edit = new Button(), remove = new Button(), open = new Button(), follow = new Button(), close = new Button();
    // A look at the servers every second and a half. A frame of what moves as often as the overlay's bar has one:
    // twice as often was measured at a third of a processor core on a large monitor at 200%, and this at half of that.
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1500 }, frames = new System.Windows.Forms.Timer { Interval = 80 };
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    // The servers that are silent have a crew of their own: each look at one waits until its time has run out, and the ones
    // that do answer are not to wait behind a row of those.
    readonly Crew crew = new Crew(8), slow = new Crew(4);
    readonly List<Card> cards = new List<Card>();
    readonly List<Font> fonts = new List<Font>();
    readonly bool dark = Application.IsDarkModeEnabled;
    readonly Color back, card, picked, edge, text, dim, accent, screen = Color.FromArgb(15, 17, 21);
    static readonly Color Green = Color.FromArgb(60, 190, 90), Blue = Color.FromArgb(70, 140, 230), Purple = Color.FromArgb(150, 100, 210),
        Amber = Color.FromArgb(235, 165, 35), Red = Color.FromArgb(225, 85, 75), Grey = Color.FromArgb(135, 140, 150);
    List<Settings.Remote> seen;         // the settings' list that the cards were made from
    string seenFollowing;
    Card chosen;
    ExpertMap map = new ExpertMap();    // the chosen one's
    Rectangle mapArea, dotArea;         // where the map and the chosen one's dot are drawn: between two looks only they move
    Font plain, small, bold, name, big, number;
    float scale = 1, phase;
    float owedScale, owedFrom;      // the scale changed while the window was minimized: the new one, and the one it had before
    Size owedSize;                  // and how large the window was before that
    int scroll, lastFrame, tick, mapMissed, wheel;
    int dragFrom = -1, dragScroll;      // the bar at the list's side is held: where the mouse took it, and the scroll then
    bool finding;
    Size inside;        // the size the window opens with

    // page: 0 for the Basalt servers, 1 for the ones that Quick ask uses.
    public ServersWindow(Settings settings, Server server, int page = 0)
    {
        this.settings = settings;
        helpers = new HelpersPage(settings) { Visible = false, Kept = () => Kept() };
        this.server = server;
        Text = Lang.T("Servers");
        AutoScaleMode = AutoScaleMode.None;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        back = BackColor;
        text = ForeColor;
        card = dark ? Mix(back, Color.White, .07) : Color.White;
        picked = dark ? Mix(back, Color.FromArgb(90, 150, 255), .22) : Color.FromArgb(232, 240, 255);
        edge = dark ? Mix(back, Color.White, .16) : Color.FromArgb(214, 218, 226);
        dim = Mix(text, back, .42);
        accent = dark ? Color.FromArgb(110, 165, 255) : Color.FromArgb(0, 102, 204);

        hint.Text = Lang.T("The tray and the overlay follow one Basalt at a time. Double-click a server to follow it.");
        add.Text = Lang.T("Add server…");
        find.Text = Lang.T("Find on my network");
        remove.Text = Lang.T("Remove");
        open.Text = Lang.T("Open web page");
        close.Text = Lang.T("Close");
        foreach (Button b in new[] { add, find, edit, remove, open, follow, close }) b.FlatStyle = FlatStyle.System;
        Controls.AddRange(new Control[] { tabs, helpers, hint, list, detail, line, add, find, edit, remove, open, follow, close });

        tips.SetToolTip(add, Lang.T("Adds the Basalt of another PC by its address."));
        tips.SetToolTip(find, Lang.T("Asks the addresses around this PC's own whether a Basalt answers there. It adds nothing by itself."));
        tips.SetToolTip(edit, Lang.T("Changes the selected server's name, address or key."));
        tips.SetToolTip(remove, Lang.T("Takes the selected server off this list. Nothing changes on that PC."));
        tips.SetToolTip(open, Lang.T("Opens the selected server's own chat page in your browser."));
        tips.SetToolTip(follow, Lang.T("The tray, the overlay and Quick ask then work with the selected server."));
        tabs.Turned += () => Turned();

        list.Paint += (s, e) => Drawn(() => PaintCards(e.Graphics, e.ClipRectangle));
        detail.Paint += (s, e) => Drawn(() => PaintDetail(e.Graphics, e.ClipRectangle));
        list.MouseDown += (s, e) => Press(e);
        list.MouseMove += (s, e) => Drag(e);
        list.MouseUp += (s, e) => dragFrom = -1;
        list.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left && !OnBar(e.X) && CardAt(e.Y) != null && follow.Enabled) Turn(); };
        // One notch of the wheel is one card. A touchpad sends less at a time, and more often: what is too little to move
        // the list by a pixel is kept for the next time.
        list.MouseWheel += (s, e) =>
        {
            wheel += e.Delta * S(CardHigh + CardGap);
            int by = wheel / 120;
            wheel -= by * 120;
            if (by == 0) return;
            scroll -= by;
            Clamp();
            list.Invalidate();
        };
        list.KeyDown += (s, e) =>
        {
            int at = cards.IndexOf(chosen);
            if (e.KeyCode == Keys.Down && at < cards.Count - 1) Choose(cards[at + 1]);
            else if (e.KeyCode == Keys.Up && at > 0) Choose(cards[at - 1]);
            else if (e.KeyCode == Keys.Enter && follow.Enabled) Turn();
            else if (e.KeyCode == Keys.Delete && remove.Enabled) Remove();
            else if (e.KeyCode == Keys.F2 && edit.Enabled) Edit(chosen);
            else return;
            e.Handled = true;
        };
        list.GotFocus += (s, e) => list.Invalidate();
        list.LostFocus += (s, e) => list.Invalidate();
        detail.MouseDown += (s, e) => list.Focus();
        add.Click += (s, e) => Edit(null);
        find.Click += (s, e) => Find();
        edit.Click += (s, e) => Edit(chosen);
        remove.Click += (s, e) => Remove();
        open.Click += (s, e) => { if (chosen != null) Launch(chosen.Address + "/"); };
        follow.Click += (s, e) => Turn();
        close.Click += (s, e) => Close();
        CancelButton = close;
        Resize += (s, e) => { Settle(); Place(); };
        timer.Tick += (s, e) => Look();
        frames.Tick += (s, e) => Animate();

        Screen screenAt = Screen.FromPoint(Cursor.Position);
        Location = screenAt.WorkingArea.Location;
        Arrange(Native.Scale(screenAt.Bounds));
        inside = new Size(Math.Min(S(1060), screenAt.WorkingArea.Width - S(80)), Math.Min(S(680), screenAt.WorkingArea.Height - S(120)));
        ClientSize = inside;

        Build(settings.Following);
        ActiveControl = list;
        timer.Start();
        Page = page;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Page { get { return tabs.Page; } set { tabs.Page = value; } }

    void Turned()
    {
        bool first = tabs.Page == 0;
        if (first) helpers.Keep(false);
        foreach (Control c in new Control[] { hint, list, detail, line, add, find, edit, remove, open, follow }) c.Visible = first;
        helpers.Visible = !first;
        if (IsHandleCreated && !tabs.Focused) { if (first) list.Focus(); else helpers.Focus(); }
    }

    protected override bool ProcessCmdKey(ref Message m, Keys keys)
    {
        if (keys == (Keys.Control | Keys.Tab) || keys == (Keys.Control | Keys.Shift | Keys.Tab)) { tabs.Page++; return true; }
        return base.ProcessCmdKey(ref m, keys);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        helpers.Keep(false);
        base.OnFormClosing(e);
    }

    static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    // ---- the cards ----

    // Makes the cards from the settings. A card that was there keeps what it knows, but for what another key brought.
    // select: the address to choose, "" for this PC, null for the one that is chosen now.
    void Build(string select)
    {
        seen = settings.Servers;
        seenFollowing = settings.Following;
        var before = new List<Card>(cards);
        cards.Clear();
        cards.Add(before.FirstOrDefault(c => c.Here) ?? new Card());
        cards[0].Name = Lang.T("This PC");
        cards[0].Address = server.Here;
        foreach (Settings.Remote r in seen)
        {
            Card c = before.FirstOrDefault(o => !o.Here && o.Address == r.Address) ?? new Card();
            if (c.At != null && c.At.Key != r.Key) { c.Stats = null; c.NoKey = c.BadKey = false; }      // those were the old key's
            c.At = r; c.Found = false; c.Name = r.Name; c.Address = r.Address;
            cards.Add(c);
        }
        foreach (Card c in before) if (c.Found && cards.All(o => o.Address != c.Address)) cards.Add(c);
        // This PC's own is the first card. A listed one may have the same address, and is looked for after it.
        Card want = select == null ? null : select.Length == 0 ? cards[0] : cards.Skip(1).FirstOrDefault(c => c.Address == select);
        if (!cards.Contains(chosen)) chosen = null;
        Choose(want ?? chosen ?? cards[0]);
        Clamp();
        Look();
    }

    void Choose(Card c)
    {
        if (c != chosen)
        {
            chosen = c;
            map.Release();
            map = new ExpertMap();
            mapArea = Rectangle.Empty;
            mapMissed = 0;
            c.Mapless = false;
            TakeMap(c, null);
            // Asked at once, for its map. What is known of it stays on show meanwhile.
            if (c.Asking) c.Again = true; else Ask(c);
        }
        // Scrolled so that it is in view.
        int top = cards.IndexOf(c) * S(CardHigh + CardGap);
        if (top < scroll) scroll = top;
        if (top + S(CardHigh) > scroll + list.Height) scroll = top + S(CardHigh) - list.Height;
        Clamp();
        Sync();
        list.Invalidate();
        detail.Invalidate();
    }

    // How high all the cards are together.
    int All { get { return cards.Count * S(CardHigh + CardGap) - S(CardGap); } }

    void Clamp()
    {
        scroll = Math.Max(0, Math.Min(scroll, All - list.Height));
    }

    Card CardAt(int y)
    {
        int step = S(CardHigh + CardGap), at = (y + scroll) / step;
        return y + scroll >= 0 && at < cards.Count && (y + scroll) % step < S(CardHigh) ? cards[at] : null;
    }

    // The bar at the list's side, which is there when the cards do not all fit: how high its thumb is, and where.
    void Thumb(out float high, out float at)
    {
        int all = All;
        high = Math.Max(S(24), (float)list.Height * list.Height / Math.Max(1, all));
        at = (list.Height - high) * scroll / Math.Max(1, all - list.Height);
    }

    bool OnBar(int x) { return All > list.Height && x >= list.Width - S(10); }

    void Press(MouseEventArgs e)
    {
        list.Focus();
        if (!OnBar(e.X))
        {
            Card c = CardAt(e.Y);
            if (c != null) Choose(c);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        float high, at;
        Thumb(out high, out at);
        // Beside the thumb: it comes to the mouse first. Then it goes where the mouse goes.
        if (e.Y < at || e.Y > at + high)
        {
            scroll = (int)((e.Y - high / 2) * (All - list.Height) / Math.Max(1, list.Height - high));
            Clamp();
            list.Invalidate();
        }
        dragFrom = e.Y;
        dragScroll = scroll;
    }

    void Drag(MouseEventArgs e)
    {
        if (dragFrom < 0) return;
        if ((e.Button & MouseButtons.Left) == 0) { dragFrom = -1; return; }
        float high, at;
        Thumb(out high, out at);
        scroll = dragScroll + (int)((e.Y - dragFrom) * (double)(All - list.Height) / Math.Max(1, list.Height - high));
        Clamp();
        list.Invalidate();
    }

    bool Followed(Card c) { return c.Here ? settings.Following.Length == 0 : c.At != null && c.At.Address == settings.Following; }

    void Sync()
    {
        Card c = chosen;
        bool on = c != null, followed = on && Followed(c);
        edit.Text = on && c.Found ? Lang.T("Add this one…") : Lang.T("Edit…");
        edit.Enabled = on && !c.Here;
        remove.Enabled = on && !c.Here;
        open.Enabled = on && c.Health != null;
        follow.Text = followed ? Lang.T("Followed") : Lang.T("Follow this server");
        follow.Enabled = on && !c.Found && !followed;
        find.Enabled = !finding;
    }

    // ---- asking the servers ----

    void Look()
    {
        helpers.Look();
        // The settings file was edited, or the tray followed another one.
        if (settings.Servers != seen) { Build(null); return; }
        if (settings.Following != seenFollowing) { seenFollowing = settings.Following; Sync(); list.Invalidate(); detail.Invalidate(); }
        cards[0].Address = server.Here;
        tick++;
        foreach (Card c in cards.ToArray())
        {
            // One that is silent, or that was only found, is asked every fourth time: each look waits for its answer.
            bool seldom = c != chosen && c.Look != null && (c.Found || c.Missed > 1);
            if (!seldom || tick % 4 == 0) Ask(c, seldom);
        }
    }

    public static bool Flag(Dictionary<string, object> h, string key)
    {
        object v;
        return h != null && h.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    // A text of an answer, as one line of a length that can be shown: the answer may be another PC's.
    public static string Word(Dictionary<string, object> h, string key)
    {
        object v;
        string s = h != null && h.TryGetValue(key, out v) ? v as string : null;
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Length > 80) s = s.Substring(0, 80) + "…";
        return s.Any(char.IsControl) ? new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()) : s;
    }

    static bool Same(Settings.Remote a, Settings.Remote b)
    {
        return a == b || a != null && b != null && a.Address == b.Address && a.Key == b.Key;
    }

    // seldom: it did not answer the last times, so this look is likely to wait for nothing as well.
    void Ask(Card c, bool seldom = false)
    {
        if (c.Asking) return;
        string at = c.Address, key = c.At != null ? c.At.Key : "";
        Settings.Remote asked = c.At;
        if (c.Here)
        {
            if (!server.Running) { c.Down = true; Take(c, null); return; }
            try { key = server.HereKey; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { key = ""; }
        }
        c.Down = false;
        c.Asking = true;
        // One that was only found is asked for its figures while it is the chosen one. The map is the chosen one's alone.
        bool figures = !c.Found || c == chosen, wantMap = c == chosen;
        (seldom ? slow : crew).Do(() =>
        {
            Answer a;
            try { a = Probe(at, key, figures, wantMap); }
            catch (Exception) { a = new Answer { Look = new Server.Look { Silent = true } }; }      // whatever an answer does to this, it ends here
            ui.Post(x =>
            {
                c.Asking = false;
                if (IsDisposed || !cards.Contains(c)) return;
                bool again = c.Again;
                c.Again = false;
                // Edited meanwhile: that was the answer for the old address or key.
                if (c.Address != at || !Same(c.At, asked)) { Ask(c); return; }
                Take(c, a);
                if (again) Ask(c);
            }, null);
        });
    }

    // On a worker thread. Asks one Basalt how it is, and for its figures once it has said that it is Basalt:
    // only then is it given the key. figures and wantMap: what to ask for after that.
    public static Answer Probe(string at, string key, bool figures, bool wantMap)
    {
        var a = new Answer { Look = Server.Ask(at) };
        Dictionary<string, object> h = a.Look.Health;
        if (h == null) return a;
        if (Flag(h, "api_key") && key.Length == 0) { a.NoKey = true; return a; }
        if (!figures) return a;
        a.Asked = true;
        try
        {
            Dictionary<string, double> d = Overlay.Parse(Server.Send(at, key, "GET", "/metrics?format=prometheus", null, 6000));
            if (d.ContainsKey("basalt_requests_running")) a.Figures = d;
        }
        catch (HttpRequestException e)
        {
            bool no = e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden;
            a.NoKey = no && key.Length == 0;
            a.BadKey = no && key.Length > 0;
        }
        catch (Exception e) when (e is TimeoutException || e is IOException) { }       // the state is shown without figures
        a.Lost = a.Figures == null && !a.NoKey && !a.BadKey;
        if (a.Figures == null || !wantMap || !Flag(h, "loaded")) return a;
        try
        {
            a.Sample = ExpertMap.Read(Server.Send(at, key, "GET", "/metrics", null, 6000));
            a.Mapless = a.Sample == null;
        }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is System.Text.Json.JsonException) { }    // and without a map
        return a;
    }

    // a: what the look brought. Null: this PC's Basalt does not run, so there was nothing to ask.
    void Take(Card c, Answer a)
    {
        Server.Look look = a == null ? null : a.Look;
        if (look != null)
        {
            // One look that nothing answered is no news yet: a busy PC or a network does that now and then.
            if (look.Silent && c.Health != null && c.Missed == 0) { c.Missed = 1; return; }
            c.Missed = look.Silent ? Math.Min(9, c.Missed + 1) : 0;
        }
        c.Look = look;
        c.Health = look == null ? null : look.Health;
        // Its figures did not come this once, as when one request runs into its time: the last ones stay for one more look.
        c.Lost = a != null && a.Lost ? Math.Min(9, c.Lost + 1) : 0;
        if (c.Lost != 1 || c.Stats == null) c.Stats = a == null ? null : a.Figures;
        c.Asked = a != null && a.Asked;
        c.NoKey = a != null && a.NoKey;
        c.BadKey = a != null && a.BadKey;
        c.Ms = look == null ? -1 : look.Ms;
        c.Speeds.Add((float)c.Speed);
        if (c.Speeds.Count > 90) c.Speeds.RemoveAt(0);
        if (c == chosen) { TakeMap(c, a); Sync(); detail.Invalidate(); }
        list.Invalidate();
        if (!frames.Enabled) { lastFrame = Environment.TickCount; frames.Start(); }
    }

    // a: the look that was just taken. Null: the card was only chosen, and what it knows is shown.
    void TakeMap(Card c, Answer a)
    {
        Dictionary<string, object> h = c.Health;
        bool loading = Flag(h, "loading"), loaded = Flag(h, "loaded") && !loading;
        if (loading) map.Load(Math.Max(0, Json.Percent(h)) / 100.0);
        else map.EndLoad(loaded && c.Stats != null);
        ExpertMap.Sample sample = a == null ? null : a.Sample;
        if (a != null && c.Stats != null && loaded) c.Mapless = a.Mapless;
        if (sample != null) mapMissed = 0;
        // A map that did not come this once does not take the last one away.
        else if (a != null && !a.Mapless && loaded && c.Stats != null && map.HasData && ++mapMissed <= 3) return;
        map.Show(sample);
    }

    void Animate()
    {
        int now = Environment.TickCount;
        float dt = Math.Max(0, Math.Min(.25f, (now - lastFrame) / 1000f));
        lastFrame = now;
        phase += dt;
        bool loading = map.Loading, moving = map.Step(dt) || map.Loading, pulse = false;
        // Each part that moves is drawn by itself, so that the rest of the window is not drawn again with it.
        if (loading && !map.Loading) detail.Invalidate();       // the full comb waited for a map, and none came: the words take its place
        else if (moving && !mapArea.IsEmpty) { detail.Invalidate(Rectangle.Intersect(map.Area, mapArea)); detail.Update(); }
        if (chosen != null && chosen.Busy) { pulse = true; detail.Invalidate(dotArea); detail.Update(); }
        int step = S(CardHigh + CardGap);
        for (int i = 0; i < cards.Count; i++)
        {
            if (!cards[i].Busy) continue;
            pulse = true;
            list.Invalidate(new Rectangle(0, i * step - scroll, S(36), S(44)));
            list.Update();      // each dot by itself: two of them together would be drawn as one area, with every card between them
        }
        if (!moving && !pulse) frames.Stop();       // the next answer starts it again
    }

    // What a server is doing, in words and as a colour.
    string State(Card c, out Color colour)
    {
        colour = Grey;
        if (c.Down) return Lang.T("Stopped");
        Server.Look look = c.Look;
        if (look == null) return Lang.T("Connecting");
        Dictionary<string, object> h = c.Health;
        if (h == null) { colour = look.Silent ? Grey : look.Starting ? Amber : Red; return look.Why; }
        if (c.NoKey) { colour = Amber; return Lang.T("It asks for an API key"); }
        if (c.BadKey) { colour = Amber; return Lang.T("The API key is not accepted"); }
        if (Flag(h, "paused"))
        {
            colour = Purple;
            return !Flag(h, "loaded") ? Lang.T("Paused, GPU free") : c.Busy ? Lang.T("Pausing, finishing a request") : Lang.T("Paused, model on GPU");
        }
        if (Flag(h, "loading"))
        {
            colour = Amber;
            int percent = Json.Percent(h);
            return percent < 0 ? Lang.T("Loading model") : Lang.T("Loading model {0}%", percent);
        }
        if (!Flag(h, "loaded")) { colour = Blue; return Lang.T("Ready, GPU free"); }
        colour = Green;
        return c.Busy ? Lang.T("Generating") : Lang.T("Ready, model on GPU");
    }

    // ---- drawing ----

    // A figure that cannot be drawn leaves its place empty this once. An error that leaves a paint would have Windows Forms
    // offer to quit the tray, and the figures may be another PC's.
    static void Drawn(Action paint)
    {
        try { paint(); }
        catch (Exception) { }
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Max(.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));     // an arc needs a size, also where there is no room
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void Box(Graphics g, RectangleF r, Color fill, Color border, float width = 1)
    {
        using (GraphicsPath p = Round(r, S(8)))
        using (var b = new SolidBrush(fill))
        using (var pen = new Pen(border, width))
        {
            g.FillPath(b, p);
            g.DrawPath(pen, p);
        }
    }

    void Put(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment align = StringAlignment.Near)
    {
        if (r.Width <= 0) return;
        using (var b = new SolidBrush(c))
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, Alignment = align, LineAlignment = StringAlignment.Near })
            g.DrawString(s, f, b, r, format);
    }

    // As wide as Put draws it, so that nothing is cut off.
    float Wide(Graphics g, string s, Font f) { return (float)Math.Ceiling(g.MeasureString(s, f).Width) + 1; }

    // A small label with a tinted background. Returns its width.
    float Pill(Graphics g, string s, Color c, float right, float top)
    {
        float w = Wide(g, s, small) + S(8), h = S(18);
        var r = new RectangleF(right - w, top, w, h);
        using (GraphicsPath p = Round(r, h / 2))
        using (var b = new SolidBrush(Color.FromArgb(dark ? 60 : 36, c)))
            g.FillPath(b, p);
        Put(g, s, small, dark ? Mix(c, Color.White, .35) : Mix(c, Color.Black, .25), new RectangleF(r.X, r.Y + S(1), w, h), StringAlignment.Center);
        return w;
    }

    Color SpeedColour(Card c, double speed)
    {
        if (!(speed > 0)) return dim;
        if (!dark) return Color.FromArgb(200, 90, 0);
        double top = Math.Max(400, Math.Ceiling(Math.Max(c.Speeds.Count == 0 ? 0 : c.Speeds.Max(), speed) * 1.1 / 100) * 100);
        return Comb.HeatAt(Math.Max(.56, speed / top), 1);
    }

    static string Speed(double speed) { return speed.ToString(speed < 100 ? "0.0" : "#,0", CultureInfo.InvariantCulture); }

    // The speed over the last looks, as a line with its area filled.
    void Spark(Graphics g, RectangleF r, Card c, Color colour)
    {
        const int Most = 60;
        int n = Math.Min(Most, c.Speeds.Count);
        if (n < 2 || r.Width < 4) return;
        float top = Math.Max(1, c.Speeds.Skip(c.Speeds.Count - n).Max()), step = r.Width / (Most - 1);
        var points = new PointF[n];
        for (int i = 0; i < n; i++)
            points[i] = new PointF(r.Right - (n - 1 - i) * step, r.Bottom - 1 - c.Speeds[c.Speeds.Count - n + i] / top * (r.Height - 2));
        using (var area = new GraphicsPath())
        using (var fill = new SolidBrush(Color.FromArgb(46, colour)))
        using (var pen = new Pen(colour, Math.Max(1, 1.4f * scale)) { LineJoin = LineJoin.Round })
        {
            area.AddLines(points);
            area.AddLine(points[n - 1].X, r.Bottom, points[0].X, r.Bottom);
            area.CloseFigure();
            g.FillPath(fill, area);
            g.DrawLines(pen, points);
        }
    }

    void Dot(Graphics g, float x, float y, Color c, bool pulse)
    {
        float r = S(5);
        if (pulse)
        {
            float t = phase * 1.1f % 1;
            using (var ring = new SolidBrush(Color.FromArgb((int)(110 * (1 - t)), c))) g.FillEllipse(ring, x - r - r * 1.6f * t, y - r - r * 1.6f * t, 2 * (r + r * 1.6f * t), 2 * (r + r * 1.6f * t));
        }
        using (var halo = new SolidBrush(Color.FromArgb(55, c))) g.FillEllipse(halo, x - r - S(3), y - r - S(3), 2 * r + S(6), 2 * r + S(6));
        using (var b = new SolidBrush(c)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
    }

    static string Host(string address) { return address.Substring(address.IndexOf("//") + 2); }

    void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    // clip: the part that is drawn anew. Cards outside it are left out.
    void PaintCards(Graphics g, Rectangle clip)
    {
        g.Clear(back);
        if (plain == null) return;
        Smooth(g);
        int step = S(CardHigh + CardGap);
        bool bar = All > list.Height;
        float wide = list.Width - 1 - (bar ? S(8) : 0);
        for (int i = 0; i < cards.Count; i++)
        {
            var r = new RectangleF(.5f, i * step - scroll + .5f, wide - 1, S(CardHigh) - 1);
            if (r.Bottom < clip.Top || r.Top > clip.Bottom) continue;
            PaintCard(g, cards[i], r);
        }
        if (!bar) return;
        float high, at;
        Thumb(out high, out at);
        using (GraphicsPath p = Round(new RectangleF(list.Width - S(5), at, S(4), high), S(2)))
        using (var b = new SolidBrush(edge)) g.FillPath(b, p);
    }

    void PaintCard(Graphics g, Card c, RectangleF r)
    {
        bool on = c == chosen, followed = Followed(c);
        Color colour;
        string state = State(c, out colour);
        Box(g, r, on ? picked : card, on ? accent : edge, on && list.Focused ? Math.Max(1.6f, 1.6f * scale) : 1);
        if (followed)
        {
            // The one that the tray follows has its state's colour down the side.
            var clip = g.Save();
            using (GraphicsPath p = Round(r, S(8))) g.SetClip(p, CombineMode.Intersect);
            using (var b = new SolidBrush(colour)) g.FillRectangle(b, r.X, r.Y, S(4), r.Height);
            g.Restore(clip);
        }
        float left = r.X + S(34), right = r.Right - S(12), top = r.Y;
        Dot(g, r.X + S(19), top + S(21), colour, c.Busy);

        float label = 0;
        if (followed) label = Pill(g, Lang.T("Followed"), accent, right, top + S(11)) + S(8);
        else if (c.Found) label = Pill(g, Lang.T("Found"), Amber, right, top + S(11)) + S(8);
        Put(g, c.Name, name, text, new RectangleF(left, top + S(9), right - left - label, S(24)));

        // On the right: the speed, and how it went.
        float side = 0;
        if (c.Stats != null)
        {
            side = S(104);
            double speed = c.Speed;
            Color hot = SpeedColour(c, speed);
            float unit = Wide(g, "tok/s", small);
            Put(g, "tok/s", small, dim, new RectangleF(right - unit, top + S(43), unit + S(4), S(16)));
            Put(g, Speed(speed), bold, hot, new RectangleF(right - side, top + S(41), side - unit - S(2), S(18)), StringAlignment.Far);
            Spark(g, new RectangleF(right - side, top + S(60), side, S(16)), c, speed > 0 ? hot : dim);
            side += S(10);
        }
        // Under the name: where it is and what it runs. Then how it is, and how long its answer took where there is room for that.
        float room = right - left - side;
        string model = Word(c.Health, "model");
        Put(g, Host(c.Address) + (model.Length > 0 ? "  ·  " + model : ""), small, dim, new RectangleF(left, top + S(34), room, S(18)));
        float stateWide = Math.Min(Wide(g, state, plain), room);
        Put(g, state, plain, dark ? Mix(colour, Color.White, .25) : Mix(colour, Color.Black, .3), new RectangleF(left, top + S(55), stateWide, S(20)));
        if (c.Ms < 0) return;
        string took = "·  " + c.Ms + " ms";
        if (stateWide + S(6) + Wide(g, took, small) <= room) Put(g, took, small, dim, new RectangleF(left + stateWide + S(6), top + S(57), room - stateWide - S(6), S(18)));
    }

    // clip: the part that is drawn anew. Between two looks that is the dot or the map, and then the rest is left out.
    void PaintDetail(Graphics g, Rectangle clip)
    {
        g.Clear(back);
        Card c = chosen;
        if (plain == null || c == null) return;
        Smooth(g);
        int w = detail.Width, h = detail.Height, top = S(88), high = S(92), gap = S(8);
        Color colour;
        string state = State(c, out colour);
        if (dotArea.Contains(clip)) { Dot(g, S(9), S(18), colour, c.Busy); return; }
        if (mapArea.IsEmpty || !mapArea.Contains(clip))
        {
            Head(g, c, w, state, colour);
            Tiles(g, c, w, top, high, gap);
        }
        Board(g, c, new RectangleF(.5f, top + high + gap, w - 1, h - top - high - gap - 1));
    }

    // Who it is, where, and what it runs.
    void Head(Graphics g, Card c, int w, string state, Color colour)
    {
        Dot(g, S(9), S(18), colour, c.Busy);
        float right = w - 1;
        right -= Pill(g, state, colour, right, S(9)) + S(8);
        if (Followed(c)) right -= Pill(g, Lang.T("Followed"), accent, right, S(9)) + S(8);
        Put(g, c.Name, big, text, new RectangleF(S(24), 0, right - S(24), S(34)));
        Put(g, c.Address + (c.Ms >= 0 ? "  ·  " + c.Ms + " ms" : ""), plain, accent, new RectangleF(S(25), S(36), w - S(25), S(20)));
        var facts = new List<string>();
        string model = Word(c.Health, "model");
        if (model.Length > 0) facts.Add(model);
        object room;
        if (c.Health != null && c.Health.TryGetValue("max_context", out room) && (room is int || room is long) && Convert.ToInt64(room) > 0 && Convert.ToInt64(room) <= 100000000)
            facts.Add(Lang.T("{0}k context", (Convert.ToInt64(room) / 1000).ToString("#,0", CultureInfo.InvariantCulture)));
        if (Flag(c.Health, "images")) facts.Add(Lang.T("reads images"));
        if (c.Health != null) facts.Add(Flag(c.Health, "api_key") ? Lang.T("asks for a key") : Lang.T("asks for no key"));
        Put(g, string.Join("  ·  ", facts), plain, dim, new RectangleF(S(25), S(57), w - S(25), S(20)));
    }

    // Four figures.
    void Tiles(Graphics g, Card c, int w, int top, int high, int gap)
    {
        float each = (w - 1 - 3 * gap) / 4f;
        RectangleF[] t = { new RectangleF(.5f, top, each, high), new RectangleF(.5f + each + gap, top, each, high),
            new RectangleF(.5f + 2 * (each + gap), top, each, high), new RectangleF(.5f + 3 * (each + gap), top, each, high) };
        string[] titles = { Lang.T("Speed"), Lang.T("GPU memory"), Lang.T("Temperature"), Lang.T("Requests") };
        for (int i = 0; i < 4; i++)
        {
            Box(g, t[i], card, edge);
            Put(g, titles[i], small, dim, new RectangleF(t[i].X + S(11), top + S(8), each - S(20), S(16)));
        }
        var inv = CultureInfo.InvariantCulture;
        Func<int, RectangleF> value = i => new RectangleF(t[i].X + S(9), top + S(25), each - S(18), S(32));
        Func<int, RectangleF> under = i => new RectangleF(t[i].X + S(11), top + S(66), each - S(22), S(18));
        if (c.Stats == null)
        {
            for (int i = 0; i < 4; i++) Put(g, "–", number, dim, value(i));
            return;
        }
        double speed = c.Speed, reading = c.Stat("prefill_tokens_per_second");
        Color hot = SpeedColour(c, speed);
        string n = Speed(speed);
        Put(g, n, number, speed > 0 ? hot : text, value(0));
        float nw = Wide(g, n, number);
        Put(g, "tok/s", small, dim, new RectangleF(t[0].X + S(9) + nw, top + S(39), each - nw - S(18), S(16)));
        // While it reads a prompt it writes nothing, and that speed is said where the line of the writing speed is else.
        if (reading > 0 && !(speed > 0)) Put(g, Lang.T("reading {0} tok/s", reading.ToString("#,0", inv)), small, dim, under(0));
        else Spark(g, new RectangleF(t[0].X + S(11), top + S(60), each - S(22), S(24)), c, speed > 0 ? hot : dim);

        double used = c.Stat("gpu_memory_used_bytes"), total = c.Stat("gpu_memory_total_bytes");
        if (double.IsNaN(used)) Put(g, "–", number, dim, value(1));
        else
        {
            string gb = (used / 1073741824).ToString("0.0", inv);
            Put(g, gb, number, text, value(1));
            float gw = Wide(g, gb, number);
            if (total > 0) Put(g, "/ " + (total / 1073741824).ToString("0.0", inv) + " GB", small, dim, new RectangleF(t[1].X + S(9) + gw, top + S(39), each - gw - S(18), S(16)));
            double share = total > 0 ? used / total : 0;
            Meter(g, new RectangleF(t[1].X + S(11), top + S(70), each - S(22), S(7)), share, share > .92 ? Red : share > .75 ? Amber : Green);
        }

        double temp = c.Stat("gpu_temperature_celsius");
        if (double.IsNaN(temp)) Put(g, "–", number, dim, value(2));
        else
        {
            string deg = temp.ToString("0", inv);
            Put(g, deg, number, text, value(2));
            float dw = Wide(g, deg, number);
            Put(g, "°C", small, dim, new RectangleF(t[2].X + S(9) + dw, top + S(39), Math.Max(0, each - dw - S(18)), S(16)));
            Meter(g, new RectangleF(t[2].X + S(11), top + S(70), each - S(22), S(7)), (temp - 30) / 60, temp >= 83 ? Red : temp >= 72 ? Amber : Blue);
        }

        double running = c.Stat("requests_running"), slots = c.Stat("request_slots"), waiting = c.Stat("requests_waiting");
        string busy = running.ToString("0", inv);
        Put(g, busy, number, running > 0 ? (dark ? Mix(Green, Color.White, .2) : Mix(Green, Color.Black, .25)) : text, value(3));
        float bw = Wide(g, busy, number);
        if (!double.IsNaN(slots)) Put(g, Lang.T("of {0} slots", slots.ToString("0", inv)), small, dim, new RectangleF(t[3].X + S(9) + bw, top + S(39), Math.Max(0, each - bw - S(18)), S(16)));
        double kv = c.Stat("kv_cache_used_tokens"), cap = c.Stat("kv_cache_capacity_tokens");
        string below = waiting > 0 ? Lang.T("{0} waiting", waiting.ToString("0", inv))
            : double.IsNaN(kv) ? "" : Lang.T("Context {0}", (kv / 1000).ToString("#,0", inv) + "k" + (cap > 0 ? " / " + (cap / 1000).ToString("#,0", inv) + "k" : ""));
        Put(g, below, small, waiting > 0 ? Amber : dim, under(3));
    }

    // The expert map, on a dark screen in either theme: that is what its colours are made for.
    void Board(Graphics g, Card c, RectangleF board)
    {
        mapArea = Rectangle.Empty;
        if (board.Height < S(60)) return;
        Box(g, board, screen, dark ? edge : Color.FromArgb(40, 44, 52));
        Color faint = Color.FromArgb(150, 156, 168);
        Put(g, Lang.T("Expert map"), small, faint, new RectangleF(board.X + S(11), board.Y + S(8), board.Width / 2, S(16)));
        if (!double.IsNaN(map.Vram))
            Put(g, (map.Vram * 100).ToString("0.0", CultureInfo.InvariantCulture) + "% " + Lang.T("in VRAM"), small, faint, new RectangleF(board.X + board.Width / 2, board.Y + S(8), board.Width / 2 - S(11), S(16)), StringAlignment.Far);
        var space = RectangleF.Inflate(board, -S(18), -S(18));
        space.Y += S(14); space.Height -= S(14);
        // A cell is no larger than this, however large the window: every frame draws them all.
        if (map.Place(space, scale, 24, 34 * scale))
        {
            mapArea = Rectangle.Ceiling(RectangleF.Inflate(board, -1, -1));
            var clip = g.Save();
            g.SetClip(RectangleF.Inflate(board, -S(2), -S(2)), CombineMode.Intersect);
            map.Paint(g);
            g.Restore(clip);
            return;
        }
        Server.Look look = c.Look;
        string why = c.Down ? Lang.T("Basalt on this PC is stopped.")
            : look == null ? Lang.T("Connecting")
            : c.Health == null ? look.Why + (look.Said != null ? "\n\n" + look.Said : "")       // its own words for why, as it sent them
            : c.NoKey || c.BadKey ? (c.Found ? Lang.T("Add it with its API key to see its figures.") : Lang.T("Give its API key with Edit to see its figures."))
            : c.Stats == null ? (c.Asked ? Lang.T("Its figures did not come.") : Lang.T("Connecting"))
            : !Flag(c.Health, "loaded") ? Lang.T("The map shows while the model is on the GPU.")
            : c.Mapless ? Lang.T("This model has no expert map.") : Lang.T("Waiting for the map");
        using (var b = new SolidBrush(faint))
        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(why, plain, b, space, format);
    }

    void Meter(Graphics g, RectangleF r, double share, Color c)
    {
        using (GraphicsPath whole = Round(r, r.Height / 2))
        using (var b = new SolidBrush(edge)) g.FillPath(b, whole);
        if (!(share > 0)) return;       // also when it is no number
        using (GraphicsPath part = Round(new RectangleF(r.X, r.Y, Math.Max(r.Height, (float)(r.Width * Math.Min(1, share))), r.Height), r.Height / 2))
        using (var b = new SolidBrush(c)) g.FillPath(b, part);
    }

    // ---- what the buttons do ----

    void Turn()
    {
        Card c = chosen;
        if (c == null || c.Found) return;
        string said = Follow(c.At);
        if (IsDisposed) return;
        if (said != null) line.Text = said;
        seenFollowing = settings.Following;
        Sync();
        list.Invalidate();
        detail.Invalidate();
    }

    // Adds a server (null), or changes one. One that was found is added with what is known of it.
    void Edit(Card c)
    {
        Settings.Remote old = c == null ? null : c.At;
        using (var d = new ServerDialog(settings, old, c == null ? "" : c.Name, c == null ? "" : c.Address, server.Here, scale))
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            Settings.Remote made = d.Result;
            var all = new List<Settings.Remote>(settings.Servers);
            int at = old == null ? -1 : all.FindIndex(r => r.Address == old.Address);
            if (at >= 0) all[at] = made; else all.Add(made);
            if (old != null && settings.Following == old.Address) settings.Following = made.Address;
            settings.Servers = all;
            settings.Save();
            // One that was only found, or that has another address now, starts anew: what its card knew was about another server.
            if (c != null && (c.Found || c.Address != made.Address)) cards.Remove(c);
            Changed();
            line.Text = "";
            Build(made.Address);
        }
    }

    void Remove()
    {
        Card c = chosen;
        if (c == null || c.Here) return;
        if (c.Found) { cards.Remove(c); chosen = null; Build(""); return; }
        bool followed = Followed(c);
        using (var q = new Question(Lang.T("Remove {0} from the list?", c.Name)
            + (followed ? "\n\n" + Lang.T("The tray follows it now, and goes back to Basalt on this PC.") : ""), false))
        {
            q.ShowDialog(this);
            if (!q.Yes) return;
        }
        var all = new List<Settings.Remote>(settings.Servers);
        all.RemoveAll(r => r.Address == c.Address);
        if (followed) settings.Following = "";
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
            try { ui.Post(x => Found(got, looked), null); }
            catch (InvalidOperationException) { }       // the program is closing, and nobody is there to tell
        });
    }

    // What a search brought, each as name, address and the name that the list has for it. got null: there was nothing to
    // search in, or with looked false the search could not be done.
    void Found(List<string[]> got, bool looked)
    {
        if (IsDisposed) return;
        finding = false;
        Sync();
        if (got == null) { line.Text = looked ? Lang.T("This PC is on no private network to look in.") : Lang.T("The search could not be done."); return; }
        // New is one that is not on the list, under its number or under the name that the list has for it.
        var fresh = got.Where(f => f[2] == null && cards.All(c => c.Address != f[1])).ToList();
        // One that an earlier search found, and that still waits here to be added, is found this time as well.
        int waiting = got.Count(f => f[2] == null && cards.Any(c => c.Found && c.Address == f[1]));
        var shown = fresh.Take(Math.Max(0, MostFound - cards.Count(c => c.Found))).ToList();
        foreach (string[] f in shown) cards.Add(new Card { Found = true, Name = f[0], Address = f[1] });
        int all = fresh.Count + waiting, there = shown.Count + waiting;
        line.Text = all == 0 ? got.Count > 0 ? Lang.T("Every Basalt that answered is on the list already.") : Lang.T("No other Basalt answered on this PC's network.")
            : Lang.T("Found {0} on the network. Add the ones that are yours, with their API key.", all)
                + (there < all ? " " + Lang.T("Only {0} of them are shown.", there) : "");
        if (shown.Count > 0) Choose(cards.First(c => c.Address == shown[0][1]));
        Clamp();
        Look();
        list.Invalidate();
    }

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { line.Text = e.Message; }
    }

    // ---- sizes ----

    int S(int v) { return (int)Math.Round(v * scale); }

    int Wide(Button b, params string[] texts)
    {
        return texts.Concat(new[] { b.Text }).Max(t => TextRenderer.MeasureText(t, plain).Width) + S(28);
    }

    void Arrange(float to)
    {
        // What was scrolled away stays scrolled away, in the new size.
        if (to != scale) scroll = (int)Math.Round(scroll * to / scale);
        scale = to;
        dotArea = new Rectangle(0, 0, S(23), S(36));
        // The fonts of an earlier scale are kept until the window closes: a control may still hold one.
        fonts.Add(plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel));
        fonts.Add(small = new Font("Segoe UI", 11 * scale, GraphicsUnit.Pixel));
        fonts.Add(bold = new Font("Segoe UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel));
        fonts.Add(name = new Font("Segoe UI Semibold", 15 * scale, GraphicsUnit.Pixel));
        fonts.Add(big = new Font("Segoe UI Semibold", 22 * scale, GraphicsUnit.Pixel));
        fonts.Add(number = new Font("Segoe UI Semibold", 24 * scale, GraphicsUnit.Pixel));
        Font = plain;
        MinimumSize = new Size(Math.Max(S(940), Buttons().Sum() + S(8) * 5 + S(24) + 2 * S(Edge) + Width - ClientSize.Width), S(560));
        helpers.Arrange(scale, plain, bold);
        tabs.Font = bold;
        Place();
    }

    // How wide each button at the bottom is, from the left: four on the left side, three on the right.
    int[] Buttons()
    {
        return new[] { Wide(add), Wide(find), Wide(edit, Lang.T("Add this one…"), Lang.T("Edit…")), Wide(remove),
            Math.Max(S(84), Wide(open)), Wide(follow, Lang.T("Followed"), Lang.T("Follow this server")), Math.Max(S(84), Wide(close)) };
    }

    void Place()
    {
        if (plain == null || WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height, e = S(Edge), gap = S(10), row = S(22), button = S(28);
        int buttons = h - e - button, lineTop = buttons - gap - row, under = S(6) + S(32), top = under + S(8) + row + S(8), listWide = S(ListWide);
        SuspendLayout();
        tabs.SetBounds(e, S(6), w - 2 * e, S(32));
        helpers.SetBounds(e, under + S(10), w - 2 * e, buttons - gap - under - S(10));
        hint.SetBounds(e, under + S(8), w - 2 * e, row);
        list.SetBounds(e, top, listWide, lineTop - gap - top);
        detail.SetBounds(e + listWide + S(14), top, w - 2 * e - listWide - S(14), lineTop - gap - top);
        line.SetBounds(e, lineTop, w - 2 * e, row);
        int[] wide = Buttons();
        // On a screen that is too narrow for them all, they give way evenly and do not cover each other.
        double fit = Math.Min(1, (w - 2 * e - S(8) * 5 - S(24)) / (double)Math.Max(1, wide.Sum()));
        Button[] all = { add, find, edit, remove, open, follow, close };
        int x = e;
        for (int i = 0; i < 4; i++)
        {
            int width = (int)(wide[i] * fit);
            all[i].SetBounds(x, buttons, width, button);
            x += width + S(8);
        }
        x = w - e;
        for (int i = 6; i >= 4; i--)
        {
            int width = (int)(wide[i] * fit);
            x -= width;
            all[i].SetBounds(x, buttons, width, button);
            x -= S(8);
        }
        ResumeLayout();
        Clamp();
        list.Invalidate();
        detail.Invalidate();
    }

    // WinForms takes a font to be meant for the main monitor, and resizes it when the window is made on
    // another one. So the layout is set once more here, after that, with the sizes this monitor needs.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        ClientSize = inside;
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + (a.Width - Width) / 2, a.Y + Math.Max(0, (a.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetForegroundWindow(Handle);
        if (tabs.Page == 0) list.Focus(); else helpers.Focus();
    }

    // Windows asks how large the window is to be on a monitor with another scale. Its own answer is the right one: the same
    // share of the screen, and for a window that is maximized or at a side of the screen what that takes there. WinForms
    // would go by the size of its font, and the window would be another one after every move.
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        // On a monitor with another scale, or its monitor's scale was changed: Windows names the new scale, and WinForms takes the new size.
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        if (WindowState == FormWindowState.Minimized)
        {
            // Nothing of it shows, and the size that it has now is not its own. It is arranged when it is back.
            if (owedScale == 0) { owedSize = RestoreBounds.Size; owedFrom = scale; }
            base.WndProc(ref m);
            owedScale = to;
            return;
        }
        base.WndProc(ref m);
        Arrange(to);
    }

    // Back from being minimized, after the scale changed meanwhile: arranged for it, with the share of the screen that it had.
    void Settle()
    {
        if (owedScale == 0 || WindowState == FormWindowState.Minimized) return;
        float to = owedScale;
        owedScale = 0;
        Arrange(to);
        if (WindowState != FormWindowState.Normal) return;
        Rectangle area = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(area.Width, (int)Math.Round(owedSize.Width * to / owedFrom)), Math.Min(area.Height, (int)Math.Round(owedSize.Height * to / owedFrom)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); timer.Dispose(); frames.Dispose(); crew.End(); slow.End(); map.Release(); foreach (Font f in fonts) f.Dispose(); }
        base.Dispose(disposing);
    }
}

// Asks for a server's name, address and key.
sealed class ServerDialog : Form
{
    public Settings.Remote Result;

    readonly Settings settings;
    readonly Settings.Remote old;
    readonly string here;           // where this PC's own Basalt answers: that one is not added as a server
    readonly TextBox name = new TextBox(), address = new TextBox(), key = new TextBox { UseSystemPasswordChar = true };
    readonly CheckBox show = new CheckBox { FlatStyle = FlatStyle.System };
    readonly Label result = new Label { UseMnemonic = false }, note = new Label { UseMnemonic = false };
    readonly Button test = new Button { FlatStyle = FlatStyle.System }, ok = new Button { FlatStyle = FlatStyle.System }, cancel = new Button { FlatStyle = FlatStyle.System };
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    readonly Label[] captions = { new Label(), new Label(), new Label() }, hints = { new Label(), new Label(), new Label() };
    readonly List<Font> fonts = new List<Font>();
    float scale;
    bool testing;

    public ServerDialog(Settings settings, Settings.Remote old, string called, string at, string here, float scale)
    {
        this.settings = settings;
        this.old = old;
        this.here = here;
        Text = old == null ? Lang.T("Add a server") : Lang.T("Edit the server");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowIcon = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        string[] names = { Lang.T("Address"), Lang.T("Name"), Lang.T("API key") };
        // What goes into a box is said under it. Said inside the box, it would be gone as soon as the box is clicked.
        string[] helps = { Lang.T("Like 192.168.1.20 or pc-name:11434"), Lang.T("What to call it, such as Workshop PC"), Lang.T("From Copy API key in that PC's tray menu") };
        TextBox[] boxes = { address, name, key };
        Color soft = Color.FromArgb(ForeColor.A, (ForeColor.R + BackColor.R) / 2, (ForeColor.G + BackColor.G) / 2, (ForeColor.B + BackColor.B) / 2);
        for (int i = 0; i < 3; i++)
        {
            captions[i].Text = names[i];
            captions[i].TextAlign = ContentAlignment.MiddleLeft;
            hints[i].Text = helps[i];
            hints[i].ForeColor = soft;
            hints[i].UseMnemonic = false;
            Controls.Add(captions[i]);
            Controls.Add(boxes[i]);
            Controls.Add(hints[i]);
        }
        show.Text = Lang.T("Show");
        address.Text = at.StartsWith("http://") && at.EndsWith(":11434") ? at.Substring(7, at.Length - 13) : at.StartsWith("http://") ? at.Substring(7) : at;
        name.Text = called;
        key.Text = old == null ? "" : old.Key;

        note.Text = Lang.T("The other PC must let other devices connect: that is the box under Network in its own Settings. Over plain http the key travels "
            + "unprotected, which is fine on your own network. Across the internet use https or a VPN.");
        note.ForeColor = soft;
        test.Text = Lang.T("Test");
        ok.Text = Lang.T("OK");
        cancel.Text = Lang.T("Cancel");
        Controls.AddRange(new Control[] { show, note, result, test, ok, cancel });
        Lay(scale);

        show.CheckedChanged += (s, e) => key.UseSystemPasswordChar = !show.Checked;
        test.Click += (s, e) => Test();
        ok.Click += (s, e) => Accept();
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = at.Length == 0 ? address : key;
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    void Lay(float to)
    {
        const int Edge = 16, Field = 110, Wide = 330, Line = 23;
        scale = to;
        // The fonts of an earlier scale are kept until the window closes: a control may still hold one.
        Font plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel), small = new Font("Segoe UI", 11 * scale, GraphicsUnit.Pixel);
        fonts.Add(plain);
        fonts.Add(small);
        Font = plain;
        int y = Edge, keyRow = 0;
        TextBox[] boxes = { address, name, key };
        for (int i = 0; i < 3; i++)
        {
            captions[i].Bounds = new Rectangle(S(Edge), S(y), S(Field - 6), S(Line));
            boxes[i].Bounds = new Rectangle(S(Edge + Field), S(y), S(i == 2 ? Wide - 80 : Wide), S(Line));
            keyRow = y;
            hints[i].Font = small;
            int high = Math.Max(15, (int)Math.Ceiling(hints[i].GetPreferredSize(new Size(S(Wide), 0)).Height / scale));
            hints[i].Bounds = new Rectangle(S(Edge + Field), S(y + Line + 2), S(Wide), S(high));
            y += Line + 2 + high + 8;
        }
        show.Bounds = new Rectangle(S(Edge + Field + Wide - 72), S(keyRow), S(72), S(Line));
        int noteHigh = (int)Math.Ceiling(note.GetPreferredSize(new Size(S(Field + Wide), 0)).Height / scale) + 2;
        note.Bounds = new Rectangle(S(Edge), S(y + 2), S(Field + Wide), S(noteHigh));
        y += noteHigh + 10;
        result.Bounds = new Rectangle(S(Edge), S(y), S(Field + Wide), S(66));
        y += 72;
        test.Bounds = new Rectangle(S(Edge), S(y), S(96), S(28));
        ok.Bounds = new Rectangle(S(Edge + Field + Wide - 180), S(y), S(86), S(28));
        cancel.Bounds = new Rectangle(S(Edge + Field + Wide - 86), S(y), S(86), S(28));
        ClientSize = new Size(S(2 * Edge + Field + Wide), S(y + 28 + Edge));
    }

    // WinForms resizes the font when the window is made on another monitor than the main one: the layout is set once more after that.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Lay(scale);
        if (Owner != null) CenterToParent();
    }

    // Windows asks how large the dialog is to be on a monitor with another scale, and places it by the answer, under the
    // pointer that drags it. Its own answer, the same share of the screen, is the size that Lay gives it there.
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        // Dragged to a monitor with another scale: Windows names the new scale and place.
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        var at = new Point(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4));
        base.WndProc(ref m);        // WinForms resizes the fonts its own way first
        Lay(to);
        Location = at;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (Font f in fonts) f.Dispose();
        base.Dispose(disposing);
    }

    void Say(string words, bool bad)
    {
        result.ForeColor = bad ? (Application.IsDarkModeEnabled ? Color.FromArgb(240, 150, 120) : Color.FromArgb(180, 50, 30)) : ForeColor;
        result.Text = words;
    }

    // The address as it is kept, or null after saying what is wrong with it.
    string Typed()
    {
        string a = Settings.Address(address.Text);
        if (a == null) { Say(Lang.T("Give the address like 192.168.1.20 or pc-name:11434."), true); address.Focus(); return null; }
        if (settings.Servers.Any(r => r.Address == a && (old == null || r.Address != old.Address))) { Say(Lang.T("That server is on the list already."), true); address.Focus(); return null; }
        // Following this PC under another name would stop its Basalt, and then ask it.
        // (A port of this PC's own that someone wrote into basalt-args.txt may be no port at all: then there is none to compare.)
        Uri to = new Uri(a), own;
        if (Uri.TryCreate(here, UriKind.Absolute, out own) && to.Port == own.Port && Discover.Own(to.Host)) { Say(Lang.T("That is this PC's own Basalt, which the list has as This PC."), true); address.Focus(); return null; }
        return a;
    }

    void Accept()
    {
        string a = Typed();
        if (a == null) return;
        string called = name.Text.Trim(), k = key.Text.Trim();
        if (called.Length > 60) called = called.Substring(0, 60);
        // A key that only another Windows account can read stays in the file as it is, until one is typed in its place.
        string kept = old != null && old.Address == a && k.Length == 0 ? old.Kept : null;
        Result = new Settings.Remote(called.Length > 0 ? called : new Uri(a).Host, a, k, kept);
        DialogResult = DialogResult.OK;
    }

    void Test()
    {
        string a = Typed(), k = key.Text.Trim();
        if (a == null || testing) return;
        testing = true;
        test.Enabled = false;
        Say(Lang.T("Asking {0}", a), false);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            ServersWindow.Answer r;
            try { r = ServersWindow.Probe(a, k, true, false); }
            catch (Exception) { r = new ServersWindow.Answer { Look = new Server.Look { Silent = true } }; }
            try { ui.Post(x => Tested(r), null); }
            catch (InvalidOperationException) { }       // the program is closing, and nobody is there to tell
        });
    }

    // What the test brought, on the dialog's own thread.
    void Tested(ServersWindow.Answer r)
    {
        if (IsDisposed) return;
        testing = false;
        test.Enabled = true;
        Dictionary<string, object> h = r.Look.Health;
        // Its own words for turning the address away are shown as it sent them, cut to what fits here.
        string said = r.Look.Said == null ? "" : " " + (r.Look.Said.Length > 150 ? r.Look.Said.Substring(0, 150) + "…" : r.Look.Said);
        if (h == null) { Say(r.Look.Why + "." + said, true); return; }
        string model = ServersWindow.Word(h, "model");
        string runs = model.Length > 0 ? Lang.T("Basalt answers in {0} ms, with {1}.", r.Look.Ms, model) : Lang.T("Basalt answers in {0} ms.", r.Look.Ms);
        if (r.NoKey) Say(runs + " " + Lang.T("It asks for an API key") + ".", true);
        else if (r.BadKey) Say(runs + " " + Lang.T("The API key is not accepted") + ".", true);
        else if (r.Figures == null) Say(runs + " " + Lang.T("Its figures did not come, so the key was not tried."), true);
        else Say(runs + " " + (ServersWindow.Flag(h, "api_key") ? Lang.T("The API key is accepted.") : Lang.T("It asks for no API key.")), false);
    }
}

// Looks for Basalt on the networks that this PC is on.
static class Discover
{
    // Asks the 253 other addresses around each of this PC's own whether Basalt answers there, on private networks only:
    // those are 10.x, 172.16 to 172.31 and 192.168.x, a VPN's among them. No key is sent.
    // listed: the addresses on the user's list. Returns a name and an address for each Basalt that answered, and as a third part
    // the listed address when it is that one, which the list has by its name. Null when this PC is on no such network.
    public static List<string[]> Run(int[] ports, string[] listed)
    {
        var hosts = new List<string>();
        var own = new HashSet<string>();
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                byte[] b = a.Address.GetAddressBytes();
                bool home = b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
                if (!home) continue;
                own.Add(a.Address.ToString());
                for (int i = 1; i < 255; i++) hosts.Add(b[0] + "." + b[1] + "." + b[2] + "." + i);
            }
        }
        if (own.Count == 0) return null;
        var found = new List<string[]>();
        // An answer is short. Whatever sends more is not taken in. And the addresses are not all tried in the same moment.
        using (var gate = new SemaphoreSlim(96))
        using (var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromMilliseconds(700) })
            { Timeout = TimeSpan.FromMilliseconds(2500), MaxResponseContentBufferSize = 65536 })
        {
            Task<Dictionary<string, string>> names = Numbers(listed);
            var asked = new List<Task<string[]>>();
            foreach (string host in hosts.Distinct().Where(h => !own.Contains(h)))
                foreach (int port in ports) asked.Add(One(http, gate, host, port));
            Task.WaitAll(asked.ToArray());
            Dictionary<string, string> known = names.Result;
            foreach (Task<string[]> t in asked)
            {
                string[] f = t.Result;
                if (f == null || found.Any(o => o[1] == f[1])) continue;
                string same;
                known.TryGetValue(f[1], out same);
                found.Add(new[] { f[0], f[1], same });
            }
        }
        return found;
    }

    // The servers that the list has by name, under the number that each name stands for now: http://number:port, to the listed address.
    // A name that is not found in a moment is left out. Throws nothing.
    static async Task<Dictionary<string, string>> Numbers(string[] listed)
    {
        var known = new Dictionary<string, string>();
        var asked = new List<Tuple<string, int, Task<IPAddress[]>>>();
        foreach (string address in listed)
        {
            Uri u;
            IPAddress ip;
            if (!Uri.TryCreate(address, UriKind.Absolute, out u) || u.Scheme != "http" || IPAddress.TryParse(u.Host.Trim('[', ']'), out ip)) continue;
            try { asked.Add(Tuple.Create(address, u.Port, Dns.GetHostAddressesAsync(u.Host))); }
            catch (Exception e) when (e is SocketException || e is ArgumentException) { }
        }
        if (asked.Count == 0) return known;
        Task all = Task.WhenAll(asked.Select(a => a.Item3));
        Forget(all);
        await Task.WhenAny(all, Task.Delay(1500)).ConfigureAwait(false);
        foreach (var a in asked)
        {
            if (a.Item3.Status != TaskStatus.RanToCompletion) { Forget(a.Item3); continue; }
            foreach (IPAddress ip in a.Item3.Result)
                if (ip.AddressFamily == AddressFamily.InterNetwork) known["http://" + ip + ":" + a.Item2] = a.Item1;
        }
        return known;
    }

    // pc itself, or pc with a network's ending, as in pc.local or pc.lan.
    static bool Named(string host, string pc)
    {
        return pc.Length > 0 && host.StartsWith(pc, StringComparison.OrdinalIgnoreCase) && (host.Length == pc.Length || host[pc.Length] == '.');
    }

    // The host is this PC itself: its name, with or without what a network adds to it, or one of its own addresses.
    public static bool Own(string host)
    {
        string h = host.Trim('[', ']'), whole = "";
        try { whole = Dns.GetHostName(); } catch (SocketException) { }      // the name in full: Windows' short one ends after 15 letters
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || Named(h, Environment.MachineName) || Named(h, whole)) return true;
        IPAddress ip;
        if (!IPAddress.TryParse(h, out ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        try
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                    if (a.Address.Equals(ip)) return true;
        }
        catch (NetworkInformationException) { }
        return false;
    }

    static async Task<string[]> One(HttpClient http, SemaphoreSlim gate, string host, int port)
    {
        bool held = false;
        try
        {
            await gate.WaitAsync().ConfigureAwait(false);
            held = true;
            using (var probe = new TcpClient())
            {
                Task connect = probe.ConnectAsync(host, port);
                if (await Task.WhenAny(connect, Task.Delay(600)).ConfigureAwait(false) != connect) { Forget(connect); return null; }
                await connect.ConfigureAwait(false);
            }
            string at = "http://" + host + ":" + port;
            using (HttpResponseMessage a = await http.GetAsync(at + "/health").ConfigureAwait(false))
            {
                if ((int)a.StatusCode != 200) return null;
                string body = await a.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (body.Length > 4000 || !Json.Object(body).ContainsKey("loaded")) return null;
            }
            string name = host;
            try
            {
                Task<IPHostEntry> who = Dns.GetHostEntryAsync(host);
                if (await Task.WhenAny(who, Task.Delay(900)).ConfigureAwait(false) == who)
                {
                    string full = (await who.ConfigureAwait(false)).HostName ?? "";
                    IPAddress ip;
                    if (full.Length > 0 && !IPAddress.TryParse(full, out ip)) name = Plain(full.Split('.')[0], host);
                }
                else Forget(who);
            }
            catch (Exception e) when (e is SocketException || e is ArgumentException) { }
            return new[] { name, at };
        }
        catch (Exception)
        {
            return null;        // any device may be at an address, and answer anything: that is then no Basalt, and the search goes on
        }
        finally
        {
            if (held) gate.Release();
        }
    }

    // A device's name for itself, as a name to show: letters, digits and hyphens, and not long. Else its number.
    static string Plain(string name, string number)
    {
        string kept = new string(name.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(40).ToArray());
        return kept.Length > 0 ? kept : number;
    }

    // A task that is waited for no longer may still fail: that is looked at, so that it is no unobserved error.
    static void Forget(Task t) { t.ContinueWith(x => { var ignored = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
}
