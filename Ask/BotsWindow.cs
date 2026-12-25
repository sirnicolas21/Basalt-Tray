using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// The bots of Quick ask: what each is told, its shortcut and its memory banks. The servers that they use, for
// memory and for web search, are named in the servers window.
sealed class BotsWindow : Form
{
    const int Edge = 16, Left0 = 190, Caption = 150, Field = 370, Line = 24, Row = 32;

    // A bot while it is edited.
    class Draft
    {
        public string Name = "", Hotkey = "", Instructions = "", Bank = "";
        public List<string> Also = new List<string>();
        public bool Remember, AtOnce, Web;
        public override string ToString() { return Name.Trim().Length > 0 ? Name.Trim() : "…"; }
    }

    readonly Settings settings;
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    readonly List<KeyValuePair<Control, Rectangle>> places = new List<KeyValuePair<Control, Rectangle>>();
    readonly List<Font> fonts = new List<Font>();
    readonly List<Label> heads = new List<Label>();
    readonly ToolTip tips = new ToolTip();
    readonly ListBox list = new ListBox { IntegralHeight = false };
    readonly TextBox name = new TextBox(), hotkey = new TextBox { ReadOnly = true, ShortcutsEnabled = false },
        told = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
    readonly ComboBox bank = new ComboBox();
    readonly CheckedListBox also = new CheckedListBox { CheckOnClick = true, IntegralHeight = false };
    readonly CheckBox atOnce = new CheckBox(), remember = new CheckBox(), web = new CheckBox();
    readonly Label result = new Label { UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, finder = new Label { UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly LinkLabel servers = new LinkLabel { TextAlign = ContentAlignment.MiddleRight };
    readonly Button add = new Button(), remove = new Button(), none = new Button(), ok = new Button(), cancel = new Button();
    readonly List<Draft> bots;
    List<Memory.Bank> known = new List<Memory.Bank>();      // the banks on the server, once it was asked
    Draft shown;
    bool filling;
    int asked;              // counts the times that the server was asked for its banks: only the last answer is taken
    int high;
    float scale = 1;

    public bool Saved;
    public Action Servers = () => { };      // opens the page with the servers for memory and web search

    public BotsWindow(Settings settings, Settings.Bot first)
    {
        this.settings = settings;
        Text = Lang.T("Quick ask bots");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;
        bots = settings.Bots.Select(b => new Draft { Name = b.Name, Hotkey = b.Hotkey, Instructions = b.Instructions.Replace("\r\n", "\n").Replace("\n", "\r\n"), Bank = b.Bank, Also = b.Also.ToList(), Remember = b.Remember, AtOnce = b.AtOnce, Web = b.Web }).ToList();

        int y = 12, x = Edge + Left0, all = Left0 + Caption + Field;
        Words(Lang.T("Memory"), Edge, y); Put(result, Edge + Caption, y, all - Caption - 110, Line); Put(servers, Edge + all - 110, y, 110, Line); y += Line;
        Words(Lang.T("Web search"), Edge, y); Put(finder, Edge + Caption, y, all - Caption, Line); y += Row + 4;

        Head(Lang.T("Bots"), Edge, y); Head(Lang.T("The selected bot"), x, y); y += Row - 4;
        int start = y;
        Words(Lang.T("Name"), x, y); Put(name, x + Caption, y, Field, Line); y += Row;
        Words(Lang.T("Shortcut"), x, y); Put(hotkey, x + Caption, y, 170, Line); Put(none, x + Caption + 178, y - 1, 80, Line + 2); y += Row;
        Words(Lang.T("Instructions"), x, y); Put(told, x + Caption, y, Field, 104); y += 112;
        Put(atOnce, x + Caption, y, Field, Line); y += Row;
        Words(Lang.T("Memory bank"), x, y); Put(bank, x + Caption, y, Field, Line); y += Row - 4;
        Put(new Label { Text = Lang.T("Any name. A new one starts empty, and the old bank stays as it is. Leave empty for no memory."), ForeColor = SystemColors.GrayText }, x + Caption, y, Field, 34); y += 40;
        Words(Lang.T("Also reads"), x, y); Put(also, x + Caption, y, Field, 92); y += 100;
        Put(remember, x + Caption, y, Field, Line); y += Line;
        Put(web, x + Caption, y, Field, Line); y += Row;
        Put(list, Edge, start, Left0 - 16, y - start - 40);
        Put(add, Edge, y - 32, 83, Line + 2); Put(remove, Edge + 91, y - 32, 83, Line + 2);
        y += 8;
        Put(ok, Edge + all - 180, y, 86, 27); Put(cancel, Edge + all - 86, y, 86, 27);
        high = y + 27 + Edge;

        servers.Text = Lang.T("Servers…"); add.Text = Lang.T("Add"); remove.Text = Lang.T("Remove"); none.Text = Lang.T("None");
        ok.Text = Lang.T("OK"); cancel.Text = Lang.T("Cancel");
        atOnce.Text = Lang.T("Does its one job at once on the selected text");
        remember.Text = Lang.T("Remember its conversations unless I untick it");
        web.Text = Lang.T("May search the web");
        foreach (Button b in new[] { add, remove, none, ok, cancel }) b.FlatStyle = FlatStyle.System;
        tips.SetToolTip(hotkey, Lang.T("Click here and press the keys, such as Ctrl+Alt+Q. It then opens this bot from any program."));
        tips.SetToolTip(told, Lang.T("What the bot is and does, in your own words. Empty: a general assistant."));
        tips.SetToolTip(also, Lang.T("Banks of your other programs, to read from only. Large ones can take several seconds on a small server."));
        tips.SetToolTip(web, Lang.T("The model searches when a question needs it. The jobs on a text never do. This needs a SearXNG server."));
        tips.SetToolTip(servers, Lang.T("Opens the page where Hindsight, for memory, and SearXNG, for web search, are set up."));
        tips.SetToolTip(add, Lang.T("Adds a new bot."));
        tips.SetToolTip(remove, Lang.T("Removes the selected bot. Its memory bank stays on the server."));
        tips.SetToolTip(none, Lang.T("The bot then has no shortcut."));
        servers.LinkColor = servers.ActiveLinkColor = servers.VisitedLinkColor = Application.IsDarkModeEnabled ? Color.FromArgb(110, 165, 255) : Color.FromArgb(0, 102, 204);
        servers.LinkBehavior = LinkBehavior.HoverUnderline;
        servers.LinkClicked += (s, e) => Servers();
        none.Click += (s, e) => hotkey.Text = "";
        hotkey.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Tab) return;
            e.SuppressKeyPress = e.Handled = true;
            string keys = Hotkey.From(e);
            if (keys != null) hotkey.Text = keys;
        };
        name.TextChanged += (s, e) => { if (filling || shown == null) return; shown.Name = name.Text; int i = bots.IndexOf(shown); filling = true; list.Items[i] = shown; list.SelectedIndex = i; filling = false; };
        list.SelectedIndexChanged += (s, e) => { if (!filling && list.SelectedIndex >= 0) Show(bots[list.SelectedIndex]); };
        add.Click += (s, e) => { Take(); var d = new Draft { Name = Lang.T("New bot"), Remember = true, Web = true }; bots.Add(d); Fill(d); name.Focus(); name.SelectAll(); };
        remove.Click += (s, e) => { int i = bots.IndexOf(shown); if (bots.Count < 2) return; bots.RemoveAt(i); shown = null; Fill(bots[Math.Min(i, bots.Count - 1)]); };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        CancelButton = cancel;

        int at = settings.Bots.IndexOf(first);
        Fill(bots[Math.Max(0, at)]);
        Screen screen = Screen.FromPoint(Cursor.Position);
        Location = screen.WorkingArea.Location;
        Arrange(Native.Scale(screen.Bounds));
    }

    // ---- layout, at 100% and scaled for the monitor ----

    void Put(Control c, int x, int y, int w, int h) { places.Add(new KeyValuePair<Control, Rectangle>(c, new Rectangle(x, y, w, h))); Controls.Add(c); }
    void Words(string t, int x, int y, int w = Caption - 8) { Put(new Label { Text = t, TextAlign = ContentAlignment.MiddleLeft }, x, y, w, Line); }
    void Head(string t, int x, int y) { var l = new Label { Text = t, TextAlign = ContentAlignment.MiddleLeft }; heads.Add(l); Put(l, x, y, 340, Line); }
    int S(int v) { return (int)Math.Round(v * scale); }

    void Arrange(float to)
    {
        scale = to;
        Font plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel), bold = new Font(plain, FontStyle.Bold);
        fonts.Add(plain); fonts.Add(bold);
        SuspendLayout();
        Font = plain;
        foreach (var p in places) { p.Key.Font = heads.Contains(p.Key) ? bold : plain; p.Key.SetBounds(S(p.Value.X), S(p.Value.Y), S(p.Value.Width), S(p.Value.Height)); }
        ResumeLayout();
        if (bank.IsHandleCreated && !bank.Focused) bank.SelectionLength = 0;
        var want = new Size(S(2 * Edge + Left0 + Caption + Field), S(high));
        ClientSize = want;
        if (IsHandleCreated && ClientSize != want) Size = new Size(Width + want.Width - ClientSize.Width, Height + want.Height - ClientSize.Height);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + Math.Max(0, (a.Width - Width) / 2), a.Y + Math.Max(0, (a.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetForegroundWindow(Handle);
        Ask();
    }

    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize) { return false; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        var at = new Point(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4));
        base.WndProc(ref m);
        Arrange(to);
        Location = at;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); foreach (Font f in fonts) f.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- the bots ----

    void Fill(Draft select)
    {
        filling = true;
        list.Items.Clear();
        list.Items.AddRange(bots.ToArray());
        list.SelectedIndex = bots.IndexOf(select);
        filling = false;
        remove.Enabled = bots.Count > 1;
        Show(select);
    }

    // What is in the fields goes into the bot that they show.
    void Take()
    {
        if (shown == null) return;
        shown.Name = name.Text; shown.Hotkey = hotkey.Text; shown.Instructions = told.Text; shown.Bank = bank.Text.Trim();
        shown.Remember = remember.Checked; shown.AtOnce = atOnce.Checked; shown.Web = web.Checked;
        shown.Also = also.CheckedItems.Cast<string>().ToList();
    }

    void Show(Draft d)
    {
        Take();
        shown = d;
        filling = true;
        name.Text = d.Name; hotkey.Text = d.Hotkey; told.Text = d.Instructions; remember.Checked = d.Remember; atOnce.Checked = d.AtOnce; web.Checked = d.Web;
        // The banks that the server has, and those that the bots name: they stay to pick also while it does not answer.
        string[] every = known.Select(b => b.Id).Concat(bots.SelectMany(b => b.Also)).Concat(bots.Select(b => b.Bank)).Where(b => b.Length > 0).Distinct().OrderBy(b => b, StringComparer.OrdinalIgnoreCase).ToArray();
        bank.Items.Clear();
        bank.Items.AddRange(every);
        bank.Text = d.Bank;
        also.Items.Clear();
        foreach (string b in every) if (b != d.Bank) also.Items.Add(b, d.Also.Contains(b));
        filling = false;
    }

    void Say(string t, bool bad)
    {
        result.ForeColor = bad ? (Application.IsDarkModeEnabled ? Color.FromArgb(240, 150, 120) : Color.FromArgb(180, 50, 30)) : SystemColors.GrayText;
        result.Text = t;
    }

    // Asks the Hindsight server that is set up for its banks. Again after another one was set up while this window is open.
    public void Ask()
    {
        Settings.Remote at = settings.Memory;
        int mine = ++asked;
        finder.ForeColor = SystemColors.GrayText;
        finder.Text = settings.Search.Length > 0 ? Lang.T("SearXNG on {0}", settings.Search) : Lang.T("No SearXNG server is set up, so the bots cannot search the web.");
        if (at == null) { known = new List<Memory.Bank>(); Say(Lang.T("No Hindsight server is set up, so the bots remember nothing."), false); Again(); return; }
        Say(Lang.T("Asking {0}", at.Address), false);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Memory.Bank> got;
            string why = Memory.Ask(at, out got);
            try
            {
                ui.Post(x =>
                {
                    if (IsDisposed || mine != asked) return;
                    known = got ?? new List<Memory.Bank>();
                    Say(why ?? (got.Count == 1 ? Lang.T("Connected. It has 1 memory bank.") : Lang.T("Connected. It has {0} memory banks.", got.Count)), why != null);
                    Again();
                }, null);
            }
            catch (InvalidOperationException) { }
        });
    }

    // Shows the same bot once more, with the banks that there are to pick now.
    void Again()
    {
        Take();
        Draft d = shown;
        shown = null;
        Show(d);
    }

    // What is wrong with the bots, or null. at: the one it is about.
    string Wrong(out Draft at)
    {
        at = null;
        foreach (Draft d in bots)
        {
            at = d;
            string n = d.Name.Trim();
            if (n.Length == 0 || n.Length > 60) return Lang.T("Give each bot a name of at most 60 characters.");
            if (bots.Any(o => o != d && string.Equals(o.Name.Trim(), n, StringComparison.CurrentCultureIgnoreCase))) return Lang.T("Two bots are named {0}.", n);
            if (d.Hotkey.Length > 0 && bots.Any(o => o != d && o.Hotkey == d.Hotkey)) return Lang.T("Two bots have the shortcut {0}.", d.Hotkey);
            if (d.Bank.Length > 0 && !Settings.BankName(d.Bank)) return Lang.T("The name of a memory bank has at most 120 characters.");
            if (d.Instructions.Length > Settings.LongestInstructions) return Lang.T("The instructions are longer than {0} characters.", Settings.LongestInstructions);
        }
        return null;
    }

    void Accept()
    {
        Take();
        Draft at;
        string wrong = Wrong(out at);
        if (wrong != null)
        {
            if (at != shown) { filling = true; list.SelectedIndex = bots.IndexOf(at); filling = false; Show(at); }
            MessageBox.Show(this, wrong, "Basalt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        settings.Bots = bots.Select(d => new Settings.Bot { Name = d.Name.Trim(), Hotkey = d.Hotkey, Instructions = d.Instructions.Replace("\r\n", "\n").Trim(), Bank = d.Bank,
            Also = d.Also.Where(b => b != d.Bank).ToArray(), Remember = d.Remember, AtOnce = d.AtOnce, Web = d.Web }).ToList();
        Saved = settings.Save();
        if (Saved) Close();
    }
}
