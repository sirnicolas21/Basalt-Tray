using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

// Quick ask: a small window over the other programs that asks the Basalt which the tray follows, about the text that was
// selected or about anything else. With a SearXNG server the model can search the web for its answer.
// Its bots each have instructions and a memory of their own. One window is one conversation.
sealed partial class AskWindow : Ui.Pane
{
    const int LongestText = 100000;

    readonly Settings settings;
    readonly Server server;
    readonly string text;           // what was selected. Empty: nothing
    readonly IntPtr from;           // the window it was selected in
    readonly SynchronizationContext ui;
    readonly Button[] jobs = new Button[4];
    readonly DispatcherTimer flow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }, wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
    // The words that show all of a long text, which stands there with its first lines.
    readonly List<Hyperlink> folds = new List<Hyperlink>();
    bool touched, setting, gone;
    bool quoted;                    // the selected text stands in the conversation already
    Settings.Bot bot;

    public Action Setup = () => { };
    public Action<string> Failed = t => { };        // tells the user after the window is gone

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
        string[] names = { Lang.T("Translate"), Lang.T("Fix spelling"), Lang.T("Summarize"), Lang.T("Explain") };
        string other = Other(true), on = "\n" + Lang.T("It works on the selected text, or on what you typed here.");
        string[] does = {
            other == null ? Lang.T("Translates into English.") : Lang.T("Translates into English, and a text that is in English already into {0}.", other),
            Lang.T("Corrects spelling, grammar and punctuation. Language, meaning and tone stay as they are."),
            Lang.T("Says in a few short sentences what is in it, in its own language."),
            Lang.T("Says simply and briefly what it means.") };
        for (int i = 0; i < jobs.Length; i++)
        {
            int n = i;
            jobs[i] = new Button { Content = names[i], ToolTip = does[i] + on, Margin = new Thickness(4, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            jobs[i].Click += (s, e) => Job(n);
            jobRow.Children.Add(jobs[i]);
        }
        go.Click += (s, e) => { if (now != null) Halt(); else Typed(); };
        setup.Click += (s, e) => Setup();
        copy.Click += (s, e) => { try { Clipboard.SetText(last); Say(Lang.T("Copied.")); } catch (ExternalException) { Say(Lang.T("Another program holds the clipboard.")); } };
        replace.Click += (s, e) => Replace();
        remember.Checked += (s, e) => { if (!setting) touched = true; };
        remember.Unchecked += (s, e) => { if (!setting) touched = true; };
        facts.Click += (s, e) => MessageBox.Show(this, string.Join("\n\n", used.Select(f => "• " + f)), Lang.T("Memories used"));
        sites.Click += (s, e) => { pages.PlacementTarget = sites; pages.IsOpen = true; };
        input.PreviewKeyDown += (s, e) =>
        {
            if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            e.Handled = true;
            if (now == null) Typed();
        };
        flow.Tick += (s, e) => Pour();
        wait.Tick += (s, e) => LookAfter();

        List<Settings.Bot> mine = settings.Bots;        // the list that the box was filled from
        foreach (Settings.Bot b in mine) who.Items.Add(b.Name);
        this.bot = mine.Contains(bot) ? bot : mine[0];
        who.SelectedIndex = mine.IndexOf(this.bot);
        who.SelectionChanged += (s, e) => { if (who.SelectedIndex >= 0 && mine[who.SelectedIndex] != this.bot) { this.bot = mine[who.SelectedIndex]; Anew(); } };
        Blank();
        Loaded += (s, e) =>
        {
            Native.SetForegroundWindow(Handle);
            input.Focus();
            if (this.bot.AtOnce && this.text.Length > 0) Send("", "", true);
        };
        // Not at once: moved in the middle of its growing, the window is left without its new part drawn.
        SizeChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Inside));
        Closed += (s, e) => { Finish(); gone = true; };
    }

    public Settings.Bot Bot { get { return bot; } }

    static Visibility Seen(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }

    // By the mouse: that is where the text was selected.
    protected override void Place(System.Drawing.Rectangle screen, int width, int height)
    {
        System.Drawing.Point mouse = System.Windows.Forms.Cursor.Position;
        Put(mouse.X - width / 3, mouse.Y + 16);
        Inside();
    }

    // ---- the conversation ----

    bool Minds { get { return settings.Memory != null && bot.Bank.Length > 0; } }

    // Another bot was picked: what was said to the one before is done.
    void Anew()
    {
        Finish();
        Blank();
        if (bot.AtOnce && text.Length > 0) Send("", "", true);
    }

    void Blank()
    {
        turns = new List<Turn>();
        id = "quick-ask-" + Guid.NewGuid().ToString("N");
        last = "";
        used = new List<string>();
        read = new List<WebSearch.Page>();
        touched = false;
        Tick(false);
        remember.IsEnabled = Minds;
        web.Visibility = Seen(settings.Search.Length > 0);
        web.IsChecked = settings.Search.Length > 0 && bot.Web;
        jobRow.Visibility = Seen(!bot.AtOnce);
        Clear();
        answer.Visibility = Visibility.Collapsed;
        Say(settings.Memory == null ? Lang.T("No memory yet: set up Hindsight under Servers…") : bot.AtOnce ? Lang.T("Text for {0}", bot.Name) : text.Length > 0 ? Lang.T("Ask about the selected text, or anything else") : Lang.T("Ask anything"));
        Ready();
    }

    void Clear() { answer.Document.Blocks.Clear(); folds.Clear(); quoted = false; }

    void Tick(bool on) { setting = true; remember.IsChecked = on; setting = false; }

    void Say(string t) { status.Text = t; }

    void Ready()
    {
        go.Content = now != null ? Lang.T("Stop") : Lang.T("Ask");
        foreach (Button b in jobs) b.IsEnabled = now == null;
        copy.IsEnabled = now == null && last.Length > 0;
        replace.IsEnabled = copy.IsEnabled && text.Length > 0 && from != IntPtr.Zero;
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
        if (t.Length == 0 && !(bot.AtOnce && text.Length > 0 && turns.Count == 0)) return;
        if (t.Length > LongestText) { Say(Lang.T("That text is too long.")); return; }
        Send(t, t, false);
    }

    // One of the four buttons: on the selected text, or on what is typed when nothing is selected.
    void Job(int n)
    {
        string typed = input.Text.Trim(), about = text.Length > 0 ? text : typed;
        if (about.Length == 0) { Say(Lang.T("Select a text first, or type one here.")); input.Focus(); return; }
        if (about.Length > LongestText) { Say(Lang.T("That text is too long.")); return; }
        string other = Other(false);
        string order = new[] {
            other == null ? "Translate the text into English. Give the translation alone."
                : "Translate the text: if it is in " + other + ", into English, otherwise into " + other + ". Give the translation alone.",
            "Correct the spelling, grammar and punctuation of the text, in its own language. Keep its meaning, tone and layout. Give the corrected text alone.",
            "Summarize the text in a few short sentences, in its own language.",
            "Explain what the text means, simply and briefly." }[n];
        bool also = n == 1 && text.Length > 0 && typed.Length > 0;
        if (also) order += " Also: " + typed;
        Send((string)jobs[n].Content + (also ? ": " + typed : ""), order + "\n\n" + Mark(about), true, about);
    }

    // Shows what has come since the last time.
    void Pour()
    {
        Round r = now;
        if (r == null) { flow.Stop(); return; }
        string some;
        bool thinking;
        lock (r) { some = r.New.ToString(); r.New.Clear(); thinking = r.Thinking && !r.Began; }
        if (thinking) Say(Lang.T("Thinking"));
        if (some.Length == 0) return;
        if (!r.Told) { r.Told = true; wait.Stop(); Say(Lang.T("Writing")); }
        if (r.Shown == null) { r.Shown = Part("Answered", some); return; }
        bool end = AtEnd;
        r.Shown.ContentEnd.InsertTextInRun(some);
        if (end) answer.ScrollToEnd();
    }

    // Who scrolled back to read, or selects something, is left there.
    bool AtEnd { get { return answer.Selection.IsEmpty && answer.VerticalOffset + answer.ViewportHeight >= answer.ExtentHeight - 30; } }

    // A new paragraph of the conversation, in one of the theme's styles.
    Run Part(string style, string t)
    {
        var run = new Run(t);
        var p = new Paragraph(run);
        p.SetResourceReference(StyleProperty, style);
        answer.Document.Blocks.Add(p);
        if (answer.Selection.IsEmpty) answer.ScrollToEnd();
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

    void Halt() { if (now != null) now.Stop.Cancel(); }

    void Done(Round r, string wrong, string trouble)
    {
        if (now != r || gone) return;
        Pour();
        now = null;
        flow.Stop();
        wait.Stop();
        string got = r.Text.ToString(r.From, r.Text.Length - r.From).Trim();
        if (got.Length == 0)
        {
            // Nothing came: the question is taken back, and can be sent again.
            turns.RemoveAt(turns.Count - 1);
            if (input.Text.Length == 0) input.Text = r.Typed;
            if (turns.Count == 0) Clear();
            read = new List<WebSearch.Page>();
            Say(wrong ?? Lang.T("Basalt gave no answer."));
        }
        else
        {
            turns.Add(new Turn { Role = "assistant", Sent = got, Kept = Cut(got, 8000), Found = r.Found.Count > 0 ? r.Found : null });
            last = got;
            Say(wrong ?? trouble ?? "");
        }
        Ready();
        if (IsActive) input.Focus();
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
