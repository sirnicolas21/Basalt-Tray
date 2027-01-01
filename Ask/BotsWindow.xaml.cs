using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

// The bots of Quick ask: what each is told, its shortcut and its memory banks. The servers that they use, for
// memory and for web search, are named in the servers window. The Terminal bot has its shell here too.
sealed partial class BotsWindow : Ui.Pane
{
    // A bot while it is edited.
    class Draft
    {
        public string Name = "", Hotkey = "", Instructions = "", Bank = "", Kind = "";
        public List<string> Also = new List<string>();
        public bool Remember, AtOnce, Web, New;         // new: its bank is named after it, until another one is given
        public override string ToString() { return Name.Trim().Length > 0 ? Name.Trim() : "…"; }
    }

    readonly Settings settings;
    readonly SynchronizationContext ui;
    readonly List<Draft> bots;
    List<Memory.Bank> known = new List<Memory.Bank>();      // the banks on the server, once it was asked
    Draft shown;
    bool filling, gone;
    int asked;              // counts the times that the server was asked for its banks: only the last answer is taken

    public bool Saved;
    public Action Servers = () => { };      // opens the page with the servers for memory and web search

    public BotsWindow(Settings settings, Settings.Bot first)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.settings = settings;
        foreach (string t in new[] { "Windows PowerShell", Lang.T("Command Prompt") }) shell.Items.Add(t);
        shell.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.Shells, settings.TermShell));
        bots = settings.Bots.Select(b => new Draft { Kind = b.Kind, Name = b.Name, Hotkey = b.Hotkey, Instructions = b.Instructions.Replace("\r\n", "\n").Replace("\n", "\r\n"), Bank = b.Bank, Also = b.Also.ToList(), Remember = b.Remember, AtOnce = b.AtOnce, Web = b.Web }).ToList();
        servers.Click += (s, e) => Servers();
        none.Click += (s, e) => hotkey.Text = "";
        hotkey.PreviewKeyDown += (s, e) =>
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab || key == Key.Escape) return;
            e.Handled = true;
            string keys = Hotkey.From(new System.Windows.Forms.KeyEventArgs(Held() | (System.Windows.Forms.Keys)KeyInterop.VirtualKeyFromKey(key)));
            if (keys != null) hotkey.Text = keys;
        };
        name.TextChanged += (s, e) =>
        {
            if (filling || shown == null) return;
            if (shown.New && bank.Text == Settings.BankFor(shown.Name)) bank.Text = Settings.BankFor(name.Text);
            shown.Name = name.Text; filling = true; list.Items.Refresh(); filling = false;
        };
        list.SelectionChanged += (s, e) => { if (!filling && list.SelectedIndex >= 0) Show(bots[list.SelectedIndex]); };
        add.Click += (s, e) => { Take(); var d = new Draft { New = true, Name = Lang.T("New bot"), Bank = Settings.BankFor(Lang.T("New bot")), Remember = true, Web = true }; bots.Add(d); Fill(d); name.Focus(); name.SelectAll(); };
        remove.Click += (s, e) => { int i = bots.IndexOf(shown); if (bots.Count < 2 || shown.Kind.Length > 0) return; bots.RemoveAt(i); shown = null; Fill(bots[Math.Min(i, bots.Count - 1)]); };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Fill(bots[Math.Max(0, settings.Bots.IndexOf(first))]);
        Loaded += (s, e) => { Native.SetForegroundWindow(Handle); list.Focus(); Ask(); };
        Closed += (s, e) => gone = true;
    }

    static System.Windows.Forms.Keys Held()
    {
        ModifierKeys m = Keyboard.Modifiers;
        return ((m & ModifierKeys.Control) != 0 ? System.Windows.Forms.Keys.Control : 0) | ((m & ModifierKeys.Alt) != 0 ? System.Windows.Forms.Keys.Alt : 0) | ((m & ModifierKeys.Shift) != 0 ? System.Windows.Forms.Keys.Shift : 0);
    }

    // ---- the bots ----

    void Fill(Draft select)
    {
        filling = true;
        list.Items.Clear();
        foreach (Draft d in bots) list.Items.Add(d);
        list.SelectedIndex = bots.IndexOf(select);
        filling = false;
        Show(select);
    }

    // What is in the fields goes into the bot that they show.
    void Take()
    {
        if (shown == null) return;
        shown.Name = name.Text; shown.Hotkey = hotkey.Text; shown.Instructions = told.Text; shown.Bank = bank.Text.Trim();
        shown.Remember = remember.IsChecked == true; shown.AtOnce = atOnce.IsChecked == true; shown.Web = web.IsChecked == true;
        shown.Also = also.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
    }

    void Show(Draft d)
    {
        Take();
        shown = d;
        // The bots that BasaltTray comes with stay: Quick ask's window is made for them. They can be changed.
        remove.IsEnabled = bots.Count > 1 && d.Kind.Length == 0;
        remove.ToolTip = d.Kind.Length > 0 ? Lang.T("This bot comes with BasaltTray and stays. It can be changed.") : Lang.T("Removes the selected bot. Its memory bank stays on the server.");
        // The Terminal bot has memory and web search like the others, but no job that it does at once. In the place of that tick it
        // has its shell. Hidden and not away, so that the window does not jump.
        bool term = d.Kind == Settings.Terminal;
        // Nor has the Voice bot: what is said to it is a question.
        atOnce.Visibility = term || d.Kind == Settings.Voice ? Visibility.Hidden : Visibility.Visible;
        shellLabel.Visibility = shell.Visibility = term ? Visibility.Visible : Visibility.Hidden;
        filling = true;
        name.Text = d.Name; hotkey.Text = d.Hotkey; told.Text = d.Instructions; remember.IsChecked = d.Remember; atOnce.IsChecked = d.AtOnce; web.IsChecked = d.Web;
        // The banks that the server has, and those that the bots name: they stay to pick also while it does not answer.
        string[] every = known.Select(b => b.Id).Concat(bots.SelectMany(b => b.Also)).Concat(bots.Select(b => b.Bank)).Where(b => b.Length > 0).Distinct().OrderBy(b => b, StringComparer.OrdinalIgnoreCase).ToArray();
        bank.Items.Clear();
        foreach (string b in every) bank.Items.Add(b);
        bank.Text = d.Bank;
        also.Children.Clear();
        // In a text block: in a plain caption an underscore would mark a key.
        foreach (string b in every) if (b != d.Bank) also.Children.Add(new CheckBox { Content = new TextBlock { Text = b }, Tag = b, IsChecked = d.Also.Contains(b) });
        filling = false;
    }

    void Say(string t, bool bad)
    {
        result.SetResourceReference(TextBlock.ForegroundProperty, bad ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");
        result.Text = t;
    }

    // Asks the Hindsight server that is set up for its banks. Again after another one was set up while this window is open.
    public void Ask()
    {
        Settings.Remote at = settings.Memory;
        int mine = ++asked;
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
                    if (gone || mine != asked) return;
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
            if (d.Hotkey.Length > 0 && d.Hotkey == settings.ShotKey) return Lang.T("The shortcut {0} takes a screenshot already.", d.Hotkey);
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
            trouble.Text = wrong;
            return;
        }
        settings.Bots = bots.Select(d => new Settings.Bot { Kind = d.Kind, Name = d.Name.Trim(), Hotkey = d.Hotkey, Instructions = d.Instructions.Replace("\r\n", "\n").Trim(), Bank = d.Bank,
            Also = d.Also.Where(b => b != d.Bank).ToArray(), Remember = d.Remember, AtOnce = d.AtOnce, Web = d.Web }).ToList();
        settings.TermShell = Settings.Shells[Math.Max(0, shell.SelectedIndex)];
        Saved = settings.Save();
        if (Saved) Close();
    }
}
