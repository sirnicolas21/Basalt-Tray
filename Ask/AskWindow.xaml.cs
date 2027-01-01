using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// Quick ask: a small window over the other programs that asks the Basalt which the tray follows, about the text that was
// selected, about pictures or about anything else. With a SearXNG server the model can search the web for its answer.
// Its bots each have instructions and a memory of their own. One window is one conversation.
sealed partial class AskWindow : Ui.Pane
{
    const int LongestText = 100000;

    readonly Settings settings;
    readonly Server server;
    readonly string text;           // what was selected. Empty: nothing
    readonly IntPtr from;           // the window it was selected in
    readonly SynchronizationContext ui;
    readonly Button[] jobs = new Button[5];
    const int Extract = 4;          // the job that is only there with a picture
    readonly ObservableCollection<Picture> pictures = new ObservableCollection<Picture>();      // for the next question
    int coming;                     // pictures that are being read
    string shotAsk;                 // the question that a screenshot came with, until its picture is read
    readonly DispatcherTimer flow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }, wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
    // The words that show all of a long text, which stands there with its first lines.
    readonly List<Hyperlink> folds = new List<Hyperlink>();
    bool setting, gone;
    bool quoted;                    // the selected text stands in the conversation already
    Settings.Bot bot;

    public Action Setup = () => { };
    public Action<string> Failed = t => { };        // tells the user after the window is gone
    public Func<Settings.Bot, bool> May = b => true;        // whether the window may go on to that bot
    public string Spoken = "";      // what was said into the microphone for it: its first question
    // The voice. Aloud: a sentence of an answer is to be read aloud. Hush: it is to be silent at once.
    public Action<string> Aloud = t => { };
    public Action Hush = () => { };
    public Func<bool> Speaking = () => false;
    public bool Voiced;             // the question that is sent next was spoken
    // For the conversation that stays, which is the Voice bot's. Told: what the window says of itself in its line, such as that the
    // model loads. Unheard: an answer, or why there is none, cannot be heard, so it has to be seen.
    public Action<string> Told = t => { };
    public Action Unheard = () => { };
    bool kept, ending;
    string next;                    // what was said while an answer was still written: asked as soon as that has ended

    // The conversation stays while the tray runs. Closed, the window is only put away, and what is said to the bot meanwhile is
    // asked and answered in it unseen. Clear starts it anew.
    public bool Kept { get { return kept; } set { kept = value; clear.Visibility = Seen(value); } }

    // Whether an answer is on its way.
    public bool Answering { get { return now != null; } }

    public AskWindow(Settings settings, Server server, Settings.Bot bot, string text, IntPtr from)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.settings = settings;
        this.server = server;
        this.text = text.Trim().Length == 0 ? "" : text.Length > LongestText ? text.Substring(0, LongestText) : text;
        this.from = from;
        string shown = string.Join(" ", this.text.Substring(0, Math.Min(400, this.text.Length)).Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        quote.Text = "“" + shown + (this.text.Length > 400 ? "…" : "") + "”";
        quote.Visibility = Seen(this.text.Length > 0);
        string[] names = { Lang.T("Translate"), Lang.T("Fix spelling"), Lang.T("Summarize"), Lang.T("Explain"), Lang.T("Extract text") };
        string other = Other(true), on = "\n" + Lang.T("It works on the pictures you added. Without one, on the selected text or on what you typed here.");
        string[] does = {
            other == null ? Lang.T("Translates into English.") : Lang.T("Translates into English, and a text that is in English already into {0}.", other),
            Lang.T("Corrects spelling, grammar and punctuation. Language, meaning and tone stay as they are."),
            Lang.T("Says in a few short sentences what is in it, in its own language."),
            Lang.T("Says simply and briefly what it means."),
            Lang.T("Writes out the text in the picture, word for word.") };
        for (int i = 0; i < jobs.Length; i++)
        {
            int n = i;
            jobs[i] = new Button { Content = names[i], ToolTip = does[i] + (i == Extract ? "" : on), Padding = new Thickness(4, 5, 4, 6), Margin = new Thickness(4, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Stretch, TabIndex = 5 };
            jobs[i].Click += (s, e) => Job(n);
            jobRow.Children.Insert(i == Extract ? 0 : i, jobs[i]);
        }
        speakers.Over(answer);
        answer.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
        {
            if (((FrameworkElement)e.OriginalSource).TemplatedParent != answer) return;
            bool end = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 30, other = e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0;
            // Moved up, and not because there is less of it or more room for it: someone reads further up, and is left there.
            if (e.VerticalChange < 0 && e.ExtentHeightChange >= 0 && e.ViewportHeightChange >= 0) follows = end;
            // Back at its end: it is followed again.
            else if (e.VerticalChange > 0 && end) follows = true;
            // It grew, or its box got less high, as with a longer question beside the terminal. Here, where Windows has measured
            // it anew: a move to the end from before that can stop short of it.
            if (other) Follow();
        }));
        strip.ItemsSource = pictures;
        pictures.CollectionChanged += (s, e) => { Lay(); if (e.NewItems != null) shelf.ScrollToEnd(); };
        Lay();
        pick.Click += (s, e) => Pick();
        // A picture on the clipboard is pasted wherever the keyboard is in this window. A text goes its usual way.
        // The binding is for the keys, when the keyboard is on a button. What it does is up to the two handlers, which come before a box's own.
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste));
        // The Terminal bot takes no pictures: there a paste is the terminal's, or the question's.
        CommandManager.AddPreviewCanExecuteHandler(this, (s, e) => { if (e.Command == ApplicationCommands.Paste && !Terminal && Held() != null) e.CanExecute = e.Handled = true; });
        CommandManager.AddPreviewExecutedHandler(this, (s, e) =>
        {
            IDataObject d = e.Command == ApplicationCommands.Paste && !Terminal ? Held() : null;
            if (d == null) return;
            e.Handled = true;
            Add(() => Picture.From(d));
        });
        AllowDrop = true;
        DragEventHandler over = (s, e) => { if (!Terminal && Picture.In(e.Data)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        PreviewDragEnter += over;
        PreviewDragOver += over;
        PreviewDrop += (s, e) => { if (Terminal || !Picture.In(e.Data)) return; e.Handled = true; Add(() => Picture.From(e.Data)); Activate(); };
        go.Click += (s, e) => { if (now != null) Halt(); else Typed(); };
        setup.Click += (s, e) => Setup();
        clear.Click += (s, e) => { next = null; Finish(); Hush(); Blank(); input.Focus(); };
        copy.Click += (s, e) => { try { Clipboard.SetText(last); Say(Lang.T("Copied.")); } catch (ExternalException) { Say(Lang.T("Another program holds the clipboard.")); } };
        replace.Click += (s, e) => Replace();
        remember.Checked += (s, e) => Ticked(true);
        remember.Unchecked += (s, e) => Ticked(false);
        facts.Click += (s, e) => Remembered();
        sites.Click += (s, e) => { pages.PlacementTarget = sites; pages.IsOpen = true; };
        input.PreviewKeyDown += (s, e) =>
        {
            if (e.Key != Key.Enter) return;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            // With the terminal beside it, Ctrl+Enter puts the first command of the newest answer there. What it does with Shift as
            // well is the same in the whole window: see OnPreviewKeyDown.
            if (Terminal && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                if (e.IsRepeat || shift) return;
                // The newest answer is the one that is being written, and its commands are not known before it has ended.
                if (now != null) Say(Lang.T("The answer is still being written.")); else Hand(first);
                return;
            }
            if (shift) return;
            e.Handled = true;
            if (now == null) Typed();
        };
        flow.Tick += (s, e) => Pour();
        wait.Tick += (s, e) => LookAfter();
        Wire();

        List<Settings.Bot> mine = settings.Bots;        // the list that the box was filled from
        foreach (Settings.Bot b in mine) who.Items.Add(b.Name);
        this.bot = mine.Contains(bot) ? bot : mine[0];
        who.SelectedIndex = mine.IndexOf(this.bot);
        who.SelectionChanged += (s, e) =>
        {
            if (who.SelectedIndex < 0 || mine[who.SelectedIndex] == this.bot) return;
            // Another bot has no terminal: a command that runs there would end with the pick. And the terminal can be open in
            // another window already.
            if (!MayClose() || !May(mine[who.SelectedIndex])) { who.SelectedIndex = mine.IndexOf(this.bot); return; }
            Finish();
            Hush();
            this.bot = mine[who.SelectedIndex];
            Anew();
        };
        Blank();
        Loaded += (s, e) =>
        {
            if (ShowActivated) Native.SetForegroundWindow(Handle);
            // One that came by itself, to show an answer, leaves the keyboard where it is: in another window of the tray too.
            if (ShowActivated || IsActive) input.Focus();
            if (kept) Caught();
            if (this.bot.AtOnce && this.text.Length > 0) Send("", "", true);
            else if (Spoken.Length > 0) Hear(Spoken, false);
            Voiced = false;     // only that first question was spoken
        };
        // It stepped down for the window with the terminal, when that one was brought to the front: see Tray.Room.
        Activated += (s, e) => { if (!Terminal) Topmost = true; };
        // Not at once: moved in the middle of its growing, the window is left without its new part drawn. The part with the question
        // counts too: once the window is as high as Windows lets it be, only that one still changes.
        SizeChangedEventHandler settle = (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (sizing || gone || WindowState == WindowState.Minimized) return; Fit(); Inside(); }));
        SizeChanged += settle;
        talk.SizeChanged += settle;
        Closed += (s, e) => { Finish(); gone = true; Leave(); Hush(); };
        IsVisibleChanged += (s, e) => { if (IsVisible && IsLoaded) Caught(); };
    }

    // Shown, also again, after answers came unseen: as high as they need, and at their end. After the window is laid out.
    void Caught()
    {
        Avail();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (gone || !IsVisible) return; Fit(); Inside(); answer.ScrollToEnd(); if (IsActive) input.Focus(); }));
    }

    // A window that stays sees the servers for memory and web search come and go: another one is made anew for each conversation.
    void Avail()
    {
        bool minds = Minds, search = settings.Search.Length > 0;
        if (remember.IsEnabled != minds) { remember.IsEnabled = minds; Tick(minds && bot.Remember); }
        if ((web.Visibility == Visibility.Visible) != search) { web.Visibility = Seen(search); web.IsChecked = search && bot.Web; }
    }

    // What is typed in its box and not sent.
    public string Draft { get { return input.Text; } set { input.Text = value ?? ""; input.CaretIndex = input.Text.Length; } }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (kept && !ending && !e.Cancel)
        {
            e.Cancel = true;
            if (memories != null) memories.Close();
            Hide();
            Unplaced();
        }
        base.OnClosing(e);
    }

    // Closes it for good, the one that stays too.
    public void End() { ending = true; Close(); }

    public Settings.Bot Bot { get { return bot; } }

    // What was said into the microphone is the question, and is asked at once. Behind something that is typed in the box
    // already, or while an answer is being written, it waits there for the user to send.
    public void Hear(string words, bool bring = true)
    {
        if (gone) return;
        // In the conversation that stays, what is said in the middle of an answer ends that one and is asked, seen or not.
        if (kept && now != null) { next = words; Halt(); return; }
        if (kept && !IsVisible && coming > 0) Unheard();        // a picture is still being read: it waits in the box, which is shown
        else if (kept && !IsVisible)
        {
            // Nobody sees its box: what was said is asked at once.
            Avail();
            string typed = input.Text;
            input.Text = words;
            Voiced = true;
            Typed();
            Voiced = false;
            if (input.Text.Length == 0) input.Text = typed;
            return;
        }
        if (bring) Bring();
        string draft = input.Text.TrimEnd();
        input.Text = draft.Length == 0 ? words : draft + " " + words;
        input.CaretIndex = input.Text.Length;
        input.Focus();
        if (draft.Length == 0 && now == null && coming == 0) { Voiced = true; Typed(); Voiced = false; }
    }

    static Visibility Seen(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }

    // By the mouse: that is where the text was selected. All of it on the mouse's screen, in the size that it will have there: with
    // most of it on the screen beside that one, it would be given to that.
    protected override void Place(System.Drawing.Rectangle screen, int width, int height)
    {
        System.Drawing.Point mouse = Mouse();
        System.Windows.Forms.Screen on = System.Windows.Forms.Screen.FromPoint(mouse);
        double by = Native.Scale(on.Bounds) / VisualTreeHelper.GetDpi(this).DpiScaleX;
        width = (int)Math.Ceiling(width * by);
        height = (int)Math.Ceiling(height * by);
        System.Drawing.Rectangle a = on.WorkingArea;
        // With the terminal beside it, by the left part: that is where the question is typed.
        int x = mouse.X - (int)(Terminal ? width * leftWide / Width : width) / 3, y = mouse.Y + 16;
        Put(Math.Max(a.Left, Math.Min(x, a.Right - width)), Math.Max(a.Top, Math.Min(y, a.Bottom - height)));
        Inside();
    }

    // ---- its size ----

    // The window is as high as what is in it, and the answer's part of that is up to the user: an edge that is dragged up or
    // down changes the answer alone. Before there is one, only the width can be changed. Both are kept for the next time.
    // With the terminal beside it, the answer is there from the start and higher at least, so that the terminal has its rows, and
    // an edge that is dragged left or right changes the terminal alone. Both are kept apart then, and those of the other bots stay.
    const int Sizing = 0x0214, SizeDone = 0x0232;
    double Lowest { get { return Terminal ? 260 : 120; } }
    const double Least = 40, Longest = 160;     // the answer on a screen without room for more, and the question at most
    double tall;            // the answer's height that the user chose
    bool sizing;            // an edge is being dragged
    bool widened;           // and it changed the terminal's width

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Stand();
        HwndSource.FromHwnd(Handle).AddHook(Drag);
    }

    // The height of all but the answer, by what the parts of the window ask for. What it asks for itself ends where Windows lets it grow no more.
    double Rest
    {
        get
        {
            var all = (FrameworkElement)Content;
            double needs = all.Margin.Top + all.Margin.Bottom + column.Children.Cast<UIElement>().Sum(c => c.DesiredSize.Height);
            return ActualHeight - System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(all).Height + needs - (Terminal ? talk.ActualHeight - Asking : answer.IsVisible ? answer.ActualHeight : 0);
        }
    }

    // The answer's height. Beside the terminal, the one that it has under a short question.
    double High
    {
        get { return Terminal ? talk.Height - Asking : answer.Height; }
        set { talk.Height = Terminal ? value + Asking : double.NaN; answer.Height = Terminal ? double.NaN : value; }
    }
    // What a short question takes and the line above it, with the room around them.
    double Asking { get { return askRow.Margin.Top + input.MinHeight + statusRow.Margin.Top + statusRow.MinHeight + answer.Margin.Top; } }

    // As high as the user chose, or as its screen has room for. The question stands below the answer and must not leave the screen:
    // on a low one the answer gives way first, then the question has fewer lines, and the pictures take a quarter of it at most.
    void Fit()
    {
        double room = Area(Handle).Height / VisualTreeHelper.GetDpi(this).DpiScaleY, free = Math.Floor(room - Rest);
        shelf.MaxHeight = Math.Max(90, Math.Floor(room / 4));
        input.MaxHeight = Near(input.MaxHeight, Terminal ? Longest : Math.Max(input.MinHeight, Math.Min(Longest, free + input.ActualHeight - Least)), Longest);
        High = Near(High, Math.Max(Terminal ? Lowest : Least, Math.Min(tall, free)), tall);
    }

    // What is near enough stays, unless it can have its full size. Each part is as high as a whole number of pixels, so at a scale such as
    // 125 % what is left for the answer can be a pixel more after one layout and one less after the next, without an end.
    static double Near(double now, double next, double full) { return next != full && Math.Abs(next - now) < 3 ? now : next; }

    IntPtr Drag(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == Sizing)
        {
            sizing = true;
            int edge = (int)w;          // 1 left, 2 right, 3 to 5 the upper ones, 6 to 8 the lower ones
            var r = Marshal.PtrToStructure<Edges>(l);
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleY, rest = Rest;
            if (Terminal && edge != 3 && edge != 6) { widened = true; side.Width = Math.Max(LeastBox, (r.Right - r.Left) / scale - leftWide - Gap); }
            if (answer.IsVisible)
            {
                if (edge > 2) High = tall = Math.Max(Lowest, (r.Bottom - r.Top) / scale - rest);
                rest += High;
            }
            int high = (int)Math.Round(rest * scale);
            if (edge >= 3 && edge <= 5) r.Top = r.Bottom - high; else r.Bottom = r.Top + high;
            Marshal.StructureToPtr(r, l, false);
        }
        // Also comes after the window was moved, perhaps to a screen with more room or less, or an edge was only clicked.
        if (message == SizeDone && !sizing && SizeToContent == SizeToContent.Height) Fit();
        else if (message == SizeDone)
        {
            sizing = false;
            // Windows gives the window its old size when the drag is called off, as with Esc.
            if (Terminal && widened) side.Width = Math.Max(LeastBox, ActualWidth - leftWide - Gap);
            SizeToContent = SizeToContent.Height;
            Fit();
            int wide = (int)Math.Round(Terminal ? side.Width : ActualWidth), high = (int)Math.Round(tall);
            if (Terminal)
            {
                if (widened && wide != settings.TermWidth || high != settings.TermHeight) { if (widened) settings.TermWidth = wide; settings.TermHeight = high; settings.Save(true); }
            }
            else if (wide != settings.AskWidth || high != settings.AskHeight) { settings.AskWidth = wide; settings.AskHeight = high; settings.Save(true); }
            widened = false;
            Dispatcher.BeginInvoke(new Action(Inside));
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }

    // ---- the conversation ----

    bool Minds { get { return settings.Memory != null && bot.Bank.Length > 0; } }

    // Another bot was picked. What was said to the one before is done, and in that one's memory.
    void Anew()
    {
        if (memories != null) memories.Close();
        Blank();
        if (bot.AtOnce && text.Length > 0) Send("", "", true);
    }

    void Blank()
    {
        turns = new List<Turn>();
        id = "quick-ask-" + Guid.NewGuid().ToString("N");
        placeKept = null;
        last = "";
        used = new List<Memory.Fact>();
        read = new List<WebSearch.Page>();
        Tick(Minds && bot.Remember);
        remember.IsEnabled = Minds;
        web.Visibility = Seen(settings.Search.Length > 0);
        web.IsChecked = settings.Search.Length > 0 && bot.Web;
        pick.Visibility = replace.Visibility = Seen(!Terminal);
        jobRow.Visibility = Seen(!bot.AtOnce && !Terminal);
        // Those that were added for the bot before.
        if (Terminal) pictures.Clear();
        tall = Terminal ? settings.TermHeight : settings.AskHeight;
        Clear();
        // Beside the terminal the conversation has its place from the start: the terminal is as high as the window.
        answer.Visibility = Seen(Terminal);
        High = Math.Max(Lowest, tall);
        Shape();
        Stand();
        Beside();
        Say(settings.Memory == null ? Lang.T("No memory yet: set up Hindsight under Servers…") : bot.AtOnce ? Lang.T("Text for {0}", bot.Name) : text.Length > 0 ? Lang.T("Ask about the selected text, or anything else") : Lang.T("Ask anything"));
        Ready();
    }

    void Clear() { answer.Document.Blocks.Clear(); speakers.Clear(); message = null; folds.Clear(); puts.Clear(); first = null; toCopy = quoted = marked = false; }

    void Tick(bool on) { setting = true; remember.IsChecked = on; setting = false; }

    // The memories of this bot, to look at and to delete. The window closes with this one.
    void Remembered()
    {
        if (memories != null) { memories.Activate(); return; }
        if (!Minds) return;
        memories = new MemoriesWindow(new Memory(settings.Memory, bot), bot, used) { Owner = this };
        memories.Closed += (s, e) => memories = null;
        memories.Show();
    }
    MemoriesWindow memories;

    // The user's tick is the bot's own setting, and stays for the next time.
    void Ticked(bool on)
    {
        if (setting || !Minds) return;
        bot.Remember = on;
        // The list may have been read or saved anew since this window opened.
        Settings.Bot same = settings.Bots.FirstOrDefault(b => b.Name == bot.Name);
        if (same != null) same.Remember = on;
        settings.Save(true);
    }

    void Say(string t) { status.Text = t; Told(t); }

    void Ready()
    {
        go.Content = now != null ? Lang.T("Stop") : Lang.T("Ask");
        go.IsEnabled = now != null || coming == 0;
        foreach (Button b in jobs) b.IsEnabled = now == null && coming == 0;
        copy.IsEnabled = now == null && last.Length > 0;
        replace.IsEnabled = copy.IsEnabled && text.Length > 0 && from != IntPtr.Zero;
        Glance();
        facts.Visibility = Seen(used.Count > 0);
        facts.Content = used.Count == 1 ? Lang.T("1 memory used") : Lang.T("{0} memories used", used.Count);
        sites.Visibility = Seen(read.Count > 0);
        sites.Content = read.Count == 1 ? Lang.T("1 page found") : Lang.T("{0} pages found", read.Count);
        // The pages of the newest answer, in a menu under their link.
        pages.Items.Clear();
        foreach (WebSearch.Page p in read)
        {
            string address = p.Address;
            var one = new MenuItem { Header = new TextBlock { Text = Cut(p.Title, 70) + "  (" + new Uri(address).Host + ")" }, ToolTip = address };
            one.Click += (s, e) =>
            {
                try { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
                catch (System.ComponentModel.Win32Exception x) { Say(x.Message); }
            };
            pages.Items.Add(one);
        }
    }

    void Typed()
    {
        string t = input.Text.Trim();
        if (coming > 0) return;
        if (t.Length == 0 && pictures.Count > 0)
        {
            // Pictures that begin a conversation need a question. Later ones belong to what is talked about: they go as they are,
            // and the model makes of them what the conversation asks for.
            string ask = turns.Count > 0 ? "" : pictures.Count == 1 ? Lang.T("What is in the picture?") : Lang.T("What is in the pictures?");
            Send(bot.AtOnce ? "" : ask, bot.AtOnce ? "The text is in " + Those + "." : ask.Length > 0 ? ask : pictures.Count == 1 ? "Here is the picture." : "Here are the pictures.", false, null, true);
            return;
        }
        if (t.Length == 0 && !(bot.AtOnce && text.Length > 0 && turns.Count == 0)) return;
        if (t.Length > LongestText) { Say(Lang.T("That text is too long.")); return; }
        Send(t, t, false);
    }

    // ---- pictures ----

    string Those { get { return pictures.Count == 1 ? "the picture" : "the pictures"; } }

    static Func<IDataObject> Board = Clipboard.GetDataObject;

    // What the clipboard holds when that is a picture, else null.
    IDataObject Held()
    {
        try { IDataObject d = Board(); return d != null && Picture.In(d) ? d : null; }
        catch (ExternalException) { return null; }      // another program holds it
    }

    void Pick()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Lang.T("Pictures") + "|" + Picture.Pattern + "|" + Lang.T("All files") + "|*.*" };
        if (d.ShowDialog(this) == true) Add(() => Picture.From(d.FileNames));
    }

    // A screenshot comes with its question, which is asked as soon as the picture is read. png: makes the picture's file,
    // beside the window.
    public void Take(Func<byte[]> png, string ask)
    {
        if (gone || Terminal) return;
        shotAsk = ask;
        Add(() => new List<Func<Picture>> { () => Picture.From(png(), "") });
    }

    // They are read beside the window, as a large one takes a moment. No question goes out before that is done.
    void Add(Func<List<Func<Picture>>> bring)
    {
        List<Func<Picture>> all;
        try { all = bring(); }
        catch (Exception e) { Say(Unread(e)); return; }
        coming++;
        Ready();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var made = new List<Picture>();
            string wrong = null;
            foreach (Func<Picture> one in all.Take(Picture.Most + 1))
            {
                try { made.Add(one()); }
                catch (Exception e) { wrong = Unread(e); }
            }
            try { ui.Post(x => Added(made, wrong), null); }
            catch (InvalidOperationException) { }       // the program is closing
        });
    }

    static string Unread(Exception e) { return Lang.T("The picture could not be read:") + " " + Cut(e.Message, 200); }

    void Added(List<Picture> made, string wrong)
    {
        if (gone) return;
        coming--;
        // Another bot was picked meanwhile, and this one takes none.
        if (Terminal) { Ready(); return; }
        int room = Math.Max(0, Picture.Most - pictures.Count);
        if (made.Count > room) wrong = Lang.T("At most {0} pictures go with one question.", Picture.Most);
        foreach (Picture p in made.Take(room)) pictures.Add(p);
        Ready();
        if (now == null || wrong != null) Say(wrong ?? (bot.AtOnce ? Lang.T("Text for {0}", bot.Name) : Lang.T("Ask about the picture, or extract its text")));
        input.Focus();
        // The question that it came with. What could not be read is not asked about.
        string ask = shotAsk;
        shotAsk = null;
        // A bot that does its one job at once does it on the picture: the question would be a text to work on.
        if (ask != null && wrong == null && pictures.Count > 0 && now == null && coming == 0) Send(bot.AtOnce ? "" : ask, bot.AtOnce ? "The text is in " + Those + "." : ask, false, null, true);
    }

    void Without(object of, RoutedEventArgs e) { pictures.Remove((Picture)((FrameworkElement)of).DataContext); input.Focus(); }

    void Lay()
    {
        strip.Visibility = Seen(pictures.Count > 0);
        jobs[Extract].Visibility = Seen(pictures.Count > 0);
    }

    // A job on the pictures. What is typed is one more wish.
    void Look(int n, string typed)
    {
        string other = Other(false), it = Those;
        string order = new[] {
            "Translate the text in " + it + (other == null ? " into English" : ": if it is in " + other + ", into English, otherwise into " + other) + ". Give the translation alone.",
            "Give the text in " + it + " with its spelling, grammar and punctuation corrected, in its own language. Give the corrected text alone.",
            "Summarize what is in " + it + " in a few short sentences, in the language of the text in it.",
            "Explain what " + it + " show" + (pictures.Count == 1 ? "s" : "") + ", and what the text in it means, simply and briefly. Answer in " + (Lang.IsGreek ? "Greek" : "English") + ".",
            "Write out all the text in " + it + ", word for word, in its own language and in the order that one reads it. Keep its line breaks and paragraphs. Write a row of a table on one line, with a tab between its cells. "
                + "Do not translate, correct, describe or add anything. Write [?] for what cannot be read. If there is no text, say only that." }[n];
        if (typed.Length > 0) order += " Also: " + typed;
        Send((string)jobs[n].Content + (typed.Length > 0 ? ": " + typed : ""), order, true, null, true, null, n < 2 || n == Extract);
    }

    // One of the buttons: on the pictures, else on the selected text, else on what is typed.
    void Job(int n)
    {
        if (pictures.Count > 0)
        {
            string wish = input.Text.Trim();
            if (wish.Length > LongestText) Say(Lang.T("That text is too long.")); else Look(n, wish);
            return;
        }
        string typed = input.Text.Trim(), about = text.Length > 0 ? text : typed;
        if (about.Length == 0) { Say(Lang.T("Select a text first, type one here, or add a picture.")); input.Focus(); return; }
        if (about.Length > LongestText) { Say(Lang.T("That text is too long.")); return; }
        string other = Other(false);
        string order = new[] {
            other == null ? "Translate the text into English. Give the translation alone."
                : "Translate the text: if it is in " + other + ", into English, otherwise into " + other + ". Give the translation alone.",
            "Correct the spelling, grammar and punctuation of the text, in its own language. Keep its meaning, tone and layout. Give the corrected text alone.",
            "Summarize the text in a few short sentences, in its own language.",
            "Explain what the text means, simply and briefly." }[n];
        // What is typed beside a selected text is one more wish for the spelling. The other jobs have no use for it and leave it there.
        // The same text again is neither: it would be shown and sent twice.
        bool more = text.Length > 0 && typed.Length > 0 && !Same(typed, text), also = more && n == 1;
        string stays = more && !also ? input.Text : null;
        if (also) order += " Also: " + typed;
        Send((string)jobs[n].Content + (also ? ": " + typed : ""), order + "\n\n" + Mark(about), true, about, false, null, n < 2);
        if (stays != null) { input.Text = stays; input.CaretIndex = stays.Length; }
    }

    // Whether two texts have the same words. A copied one can have other line ends and spaces.
    static bool Same(string a, string b)
    {
        Func<string, string[]> words = t => t.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return words(a).SequenceEqual(words(b));
    }

    // Shows what has come since the last time. more: the answer goes on, and a mark waits until it is known what it is.
    void Pour(bool more = true)
    {
        Round r = now;
        if (r == null) { flow.Stop(); return; }
        string all = null;
        bool thinking;
        lock (r) { if (r.Text.Length > r.Seen || !more) all = r.Text.ToString(); thinking = r.Thinking && !r.Began; }
        if (thinking) Say(Lang.T("Thinking"));
        if (string.IsNullOrEmpty(all)) return;
        if (!r.Told && all.Length > r.Seen) { r.Told = true; wait.Stop(); Say(Lang.T("Writing")); }
        r.Seen = all.Length;
        List<Marks.Part> parts = r.Marks.Read(all, more);
        // The line ends before the first word are no part of what is kept, see Done, and the name would stand beside an empty line.
        // Code that begins the answer keeps the spaces of its first line.
        while (r.Shown == null && parts.Count > 0)
        {
            Marks.Part p = parts[0];
            while (p.From < p.To && char.IsWhiteSpace(all[p.From])) p.From++;
            if (p.From == p.To) { parts.RemoveAt(0); continue; }
            while (p.Code && p.From > 0 && (all[p.From - 1] == ' ' || all[p.From - 1] == '\t')) p.From--;
            parts[0] = p;
            break;
        }
        if (parts.Count == 0) return;
        // Read aloud as it comes, in sentences. A block of code is not: a voice makes nothing of it. A name or a word of code
        // within a sentence is, and that stands between two marks in its line; a long one is only a pause in the sentence.
        if (r.Reads)
            foreach (Marks.Part p in parts)
            {
                string some = all.Substring(p.From, p.To - p.From);
                bool within = p.Code && some.IndexOf('\n') < 0 && p.From > 0 && all[p.From - 1] == '`';
                if (!p.Code) foreach (char c in some) { if (c < 128 && char.IsLetter(c)) r.Latin++; else if (c >= 0x370 && char.IsLetter(c)) r.Other++; }
                // An answer in another script is not this voice's: it would read the names and figures in it, and no sense.
                if (r.Other > 15 && r.Other * 3 > r.Latin) { r.Reads = false; Unheard(); break; }
                foreach (string sentence in r.Heard.Add(!p.Code ? some : !within ? "\n" : some.Length <= 40 ? some : ", ")) Read(r, sentence);
            }
        if (r.Shown == null) Speaks(r.Model.Length > 0 ? r.Model : Lang.T("Model"));
        r.Shown = Print(r.Shown ?? Part("Answered", ""), all, parts);
        Follow();
    }

    // Puts parts of a text behind the run, what is code in the terminal's font. Returns the last run.
    static Run Print(Run at, string all, List<Marks.Part> parts)
    {
        foreach (Marks.Part p in parts)
        {
            string some = all.Substring(p.From, p.To - p.From);
            if ((at.FontFamily == codeFont) == p.Code) { at.ContentEnd.InsertTextInRun(some); continue; }
            var next = new Run(some);
            if (p.Code) next.FontFamily = codeFont;
            ((Paragraph)at.Parent).Inlines.InsertAfter(at, next);
            at = next;
        }
        return at;
    }

    static readonly FontFamily codeFont = new FontFamily("Cascadia Mono, Consolas");

    // Whether the conversation is followed to its end as it grows. Who scrolled back to read is left there, until its end is in
    // sight again or something is asked.
    bool follows = true;

    // The end of the conversation comes in sight, unless it is read further up. Not under a mouse that selects in it: the text
    // would run away from it. What is selected stays so.
    void Follow()
    {
        if (follows && !(System.Windows.Input.Mouse.LeftButton == MouseButtonState.Pressed && answer.IsMouseCaptureWithin)) answer.ScrollToEnd();
    }

    Section message;                // what one of the two says, as it stands in the conversation. Null: the next part begins it
    string whose;                   // the one that says it: the model's name, or null for the user

    // The next parts are a message of their own.
    void Speaks(string model) { message = null; whose = model; }

    void Append(Paragraph p)
    {
        if (message == null)
        {
            message = new Section();
            message.SetResourceReference(StyleProperty, whose == null ? "Question" : "Answer");
            answer.Document.Blocks.Add(message);
            speakers.Add(message, whose ?? Lang.T("User"), whose == null);
        }
        message.Blocks.Add(p);
        Follow();
    }

    // A new paragraph of the message, in one of the theme's styles.
    Run Part(string style, string t)
    {
        var run = new Run(t);
        var p = new Paragraph(run);
        p.SetResourceReference(StyleProperty, style);
        Append(p);
        return run;
    }

    // Puts the text that a job is about under the job's name, a long one with its first lines and a link to the rest.
    void Give(string t)
    {
        t = t.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
        int end = Math.Min(400, t.Length), at = -1;
        for (int lines = 0; lines < 5 && (at = t.IndexOf('\n', at + 1)) >= 0; ) if (++lines == 5) end = Math.Min(end, at);
        if (end > 0 && end < t.Length && char.IsHighSurrogate(t[end - 1])) end--;
        if (end == t.Length) { Part("Given", t); return; }
        Run run = Part("Given", t.Substring(0, end) + "… ");
        var more = new Hyperlink(new Run(Lang.T("Show all")));
        more.SetResourceReference(StyleProperty, "Link");
        more.Click += (s, e) => { folds.Remove(more); ((Paragraph)more.Parent).Inlines.Remove(more); run.Text = t; };
        ((Paragraph)run.Parent).Inlines.Add(more);
        folds.Add(more);
    }

    // Puts the pictures of a question under it.
    void Give(List<Picture> seen)
    {
        var p = new Paragraph();
        p.SetResourceReference(StyleProperty, "Given");
        foreach (Picture x in seen)
        {
            var shown = new Image { Source = x.Small, Height = 72, MaxWidth = 300, Margin = new Thickness(0, 2, 8, 2), Cursor = Cursors.Hand,
                ToolTip = (x.Name.Length > 0 ? x.Name + "\n" : "") + Lang.T("Click to copy it, save it or ask about it again."), ContextMenu = Out(x) };
            // A click opens the menu of the right button: nobody looks for it there. The press is taken too, or the box would
            // begin to select text with it and keep the mouse.
            shown.MouseLeftButtonDown += (s, e) => e.Handled = true;
            shown.MouseLeftButtonUp += (s, e) => { shown.ContextMenu.PlacementTarget = shown; shown.ContextMenu.IsOpen = true; e.Handled = true; };
            p.Inlines.Add(new InlineUIContainer(shown));
        }
        Append(p);
    }

    // What can be done with a picture of the conversation. A screenshot that was sent to be explained is nowhere else.
    ContextMenu Out(Picture x)
    {
        var menu = new ContextMenu();
        Action<string, Action> add = (name, does) => { var one = new MenuItem { Header = name }; one.Click += (s, e) => does(); menu.Items.Add(one); };
        add(Lang.T("Copy the picture"), () =>
        {
            try { Shot.Copy(x.Whole()); Say(Lang.T("Copied.")); }
            catch (ExternalException) { Say(Lang.T("Another program holds the clipboard.")); }
            catch (Exception e) when (e is NotSupportedException || e is System.IO.IOException || e is ArgumentException || e is InvalidOperationException) { Say(Unread(e)); }
        });
        // Into the folder of the screenshots, as the file that the model was given.
        add(Lang.T("Save the picture"), () =>
        {
            try { Say(Lang.T("Saved {0} in {1}", System.IO.Path.GetFileName(Shot.Keep(x.Raw, settings.Shots, DateTime.Now, "Picture", x.Ending)), settings.Shots)); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException) { Say(Lang.T("The picture could not be saved:") + " " + Cut(e.Message, 200)); }
        });
        // Back by the question, where the buttons work on it: its text can be extracted then.
        add(Lang.T("Ask about it again"), () =>
        {
            if (gone || Terminal) return;
            if (pictures.Count >= Picture.Most) Say(Lang.T("At most {0} pictures go with one question.", Picture.Most));
            else if (!pictures.Contains(x)) { pictures.Add(x); Ready(); }
            input.Focus();
        });
        return menu;
    }

    // A sentence of an answer goes to the voice. Where the answer is shown as it was written, its code comes too, between
    // two lines that begin with three marks: that is left out.
    void Read(Round r, string sentence)
    {
        if (sentence.Length == 0) return;
        int marks = System.Text.RegularExpressions.Regex.Matches(sentence, "```").Count;
        if (marks > 0) { if (marks % 2 == 1) r.Fenced = !r.Fenced; return; }
        if (r.Fenced) return;
        // What the voice has no word for, as a short answer in another script, does not count as said.
        if (Wording.Plain(sentence).Trim().Length > 0) r.Said++;
        Aloud(sentence);
    }

    // Nothing more of the answer that is being written is read aloud. mic: the microphone opens, which is the user's doing.
    // Else another window speaks or closes.
    public void Quiet(bool mic) { if (now == null) return; now.Reads = false; if (mic) now.Hushed = true; else now.Cut = true; }

    // The answer is stopped, and the voice with it: what it had not said yet is not said after all.
    void Halt() { if (now != null) { now.Reads = false; now.Stop.Cancel(); } Hush(); }

    void Done(Round r, string wrong, string trouble)
    {
        if (now != r || gone) return;
        Pour(false);
        if (r.Reads) foreach (string rest in r.Heard.End().Split('\n')) Read(r, rest);
        now = null;
        flow.Stop();
        wait.Stop();
        string got = r.Text.ToString(r.From, r.Text.Length - r.From).Trim();
        if (got.Length == 0)
        {
            // Nothing came: the question is taken back, and can be sent again.
            turns.RemoveAt(turns.Count - 1);
            // Not what was said to a window that was away: said once more, it would stand behind that and wait.
            if (input.Text.Length == 0 && next == null && !(kept && r.Spoken)) input.Text = r.Typed;
            placeKept = r.Place;
            for (int i = 0; i < r.Pictures.Count; i++) pictures.Insert(i, r.Pictures[i]);
            if (turns.Count == 0) Clear();
            read = new List<WebSearch.Page>();
            // What the terminal showed is not sent again without a word: that takes the button once more.
            Say((wrong ?? Lang.T("Basalt gave no answer.")) + (r.Beside != null && r.Typed.Trim().Length > 0 ? " " + Lang.T("The output goes along only with its button.") : ""));
        }
        else
        {
            turns.Add(new Turn { Role = "assistant", Sent = got, Kept = Cut(got, 8000), Found = r.Found.Count > 0 ? r.Found : null });
            last = got;
            if (Terminal) Cards(r, got);
            Say(wrong ?? trouble ?? "");
        }
        Ready();
        // Who is typing in the terminal goes on there.
        if (IsActive && !term.IsKeyboardFocusWithin) input.Focus();
        if (next != null)
        {
            // What was said meanwhile. In a window that is seen by now, it waits in the box like any other.
            string said = next;
            next = null;
            Hear(said, false);
        }
        // Nothing of an answer to what was said was heard, or not all of it, or it broke off: the window shows it. Not when the
        // user cut it off with the microphone.
        else if (r.Spoken && !r.Hushed && (r.Said == 0 || r.Cut || r.Other > 0 && r.Other * 3 > r.Latin || wrong != null && !r.Stop.IsCancellationRequested)) Unheard();
    }

    async void Replace()
    {
        replace.IsEnabled = false;      // a second click meanwhile would put the answer there twice
        try
        {
            string t = last;
            Topmost = false;
            bool done = await Selection.Replace(from, t);
            if (gone) return;
            if (done) { Close(); return; }
            Topmost = true;
            Say(Lang.T("That window did not come back. The answer is on the clipboard."));
        }
        catch (ExternalException) { if (!gone) { Topmost = true; Say(Lang.T("Another program holds the clipboard.")); } }
        if (!gone) Ready();
    }
}
