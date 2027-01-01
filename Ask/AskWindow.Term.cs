using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// Quick ask's terminal, which the Terminal bot has beside its conversation: a shell of the user's own, in a box that only the
// user types in.
//
// The model never writes to the shell. A command of its answer stands in a card, and a click puts it at the prompt without
// Enter: the user reads it there and presses the key. And the model sees nothing of what the terminal shows until the user gives
// it with the one button for that. What was given stands in the conversation, with this program's own notes in it in the user's
// language. Without that, only the shell's name and its folder go with a question.
partial class AskWindow
{
    const int Usual = 680, Narrow = 500;    // the left part's width, and what is left of it on a screen without room
    const int Gap = 12, LeastBox = 420;     // between it and the terminal, and the terminal's least width
    const int LastLines = 60;               // what is given when no command's output is marked
    const int MostGiven = 4;                // so many of the things that the user gave go along with a question
    const int Patience = 5000;              // ms in which a second wish closes a terminal whose command still runs
    const int Slip = 1200, Notch = 300;     // ms in which it does not yet, and between two that are one held key or one turn of the wheel
    const int Calm = 300;                   // ms that an empty prompt has stood before it counts
    const int Passing = 6000;               // ms that a note stays which only tells of something

    // For the tests: a screen that is no wider than this, and the clipboard, which they leave alone.
    internal static double Widest = double.MaxValue;
    internal static Action<string> Keep = t => Clipboard.SetText(t);

    // What the user gives the bot of the terminal with one question. Last: how the command went, as the model is told it.
    class Gift { public string Text = "", Last = "unknown", Says, Command = ""; }

    readonly DispatcherTimer due = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }, watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
    readonly List<Button> puts = new List<Button>();      // the links of the cards that put a command in the terminal
    TermSession shell;
    TermScreen screen;
    bool live;                      // the shell runs
    double leftWide = Usual;        // the window's width without the terminal and the gap
    int dueColumns, dueRows;        // the box's size when it was looked at last, before the shell is started
    long fed;                       // the pieces that the shell showed. Counted by the thread that reads them
    long fedWhen;                   // when the last one came
    long typedAt, typedWhen;        // how many of them there were when something was written to the shell last, and when that was
    long clean = -1;                // all that was ever written to the shell when its prompt was last seen empty. -1: not yet
    bool owed;                      // letters were written, and the shell has shown nothing since
    long entered = -1;              // how many prompts there were when an Enter went to the shell last. -1: none did
    long warned, wished;            // when the window said that a command still runs, and when it was last asked to close
    long noteUntil;                 // when the note goes by itself. 0: it stays
    string pending;                 // a paste of several lines, which the note asks about
    string picked = "";             // what is selected in the terminal
    string first;                   // the first command of the newest answer
    bool toCopy;                    // it is one that is only to copy
    string placeKept;               // the shell and the folder that the memory was told last

    bool Terminal { get { return bot.Kind == Settings.Terminal; } }

    static string Named(string shell) { return shell == "cmd" ? Lang.T("Command Prompt") : "Windows PowerShell"; }

    // The shell that runs, else the one that will.
    string Runs { get { return shell != null && shell.Shell != null ? shell.Shell : settings.TermShell; } }

    // Once, when the window is made.
    void Wire()
    {
        term.Typed = Write;
        term.Sized = Resize;
        term.Waits = Waits;
        term.Several = (t, n, some) =>
        {
            pending = t;
            Note((t.EndsWith('\r') ? Lang.T("Paste {0} lines? Each runs as it arrives.", n) : Lang.T("Paste {0} lines? Each runs as it arrives, but the last one waits for your Enter.", n))
                + (some ? " " + Lang.T("Hidden characters were removed.") : ""), 0, true);
        };
        term.Cleaned = () => Note(Lang.T("Hidden characters were removed."), Passing);
        term.Refused = () => Note(Lang.T("That is too much to paste at once: more than {0} characters.", Ui.TermView.MostPaste), Passing);
        term.Chosen = () => { picked = term.Selection; Glance(); };
        paste.Click += (s, e) => { string t = pending; Note(null); term.Focus(); if (t != null) term.Paste(t); };
        drop.Click += (s, e) => { Note(null); term.Focus(); };
        again.Click += (s, e) => { Begin(term.Columns, term.Rows); term.Focus(); };
        tell.Click += (s, e) => Pass();
        DataObject.AddCopyingHandler(answer, Copied);
        // As plain text alone: a program such as Word would take the room for the names and the grounds along, and leave the line breaks out.
        DataObject.AddSettingDataHandler(answer, (s, e) => { if (e.Format != DataFormats.UnicodeText && e.Format != DataFormats.Text) e.CancelCommand(); });
        due.Tick += (s, e) => Due();
        watch.Tick += (s, e) => Glance();
    }

    // ---- the window's width ----

    // With the Terminal bot the window is its left part, as wide as the window is at least for any bot, and the terminal beside
    // it, as wide as the user dragged it. On a screen without room for both, the left part gives way first, then the terminal.
    void Shape()
    {
        System.Drawing.Rectangle on = (IsLoaded ? System.Windows.Forms.Screen.FromHandle(Handle) : System.Windows.Forms.Screen.FromPoint(Mouse())).Bounds;
        double room = Math.Min(Widest, on.Width / Native.Scale(on) - 60);
        side.Visibility = Seen(Terminal);
        if (!Terminal)
        {
            MinWidth = Usual;
            Width = Math.Max(MinWidth, Math.Min(settings.AskWidth, room));
            return;
        }
        leftWide = Math.Max(Narrow, Math.Min(Usual, room - Gap - settings.TermWidth));
        side.Width = Math.Max(LeastBox, Math.Min(settings.TermWidth, room - Gap - leftWide));
        Room(leftWide + Gap + side.Width);
        MinWidth = leftWide + Gap + LeastBox;
        Width = leftWide + Gap + side.Width;
    }

    // For the other bots the window is a note over the program that the user works in. One with a shell in it is a place to work
    // in: other windows may lie over it, it can be put aside, and the taskbar has it.
    void Stand()
    {
        bool had = IsActive;
        Topmost = !Terminal;
        if (ShowInTaskbar != Terminal)
        {
            ShowInTaskbar = Terminal;       // for that, Windows has to hide the window, and it comes back without the keyboard
            if (had) Activate();
        }
        // Without a taskbar button it could not be found again once it is minimized. And no bot's needs a whole screen.
        if (Handle != IntPtr.Zero) Native.OnlyClose(Handle, Terminal);
    }

    // To the front, also when it was put aside. selected: a text that goes to the question, with room left for some words on it.
    public void Bring(string selected = "")
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Native.SetForegroundWindow(Handle);
        selected = selected.Trim();
        if (selected.Length == 0) return;
        string asked = input.Text.TrimEnd();
        input.Text = (asked + "\n" + Cut(selected, Math.Max(0, LongestText - 2000 - asked.Length))).Trim();
        input.CaretIndex = input.Text.Length;
        input.Focus();
    }

    // ---- the shell ----

    // The bot is another one, or the conversation begins: the shell of the bot before ends, and the Terminal bot gets a new one.
    void Beside()
    {
        Leave();
        if (!Terminal) return;
        // Until the shell is there, an empty screen: the box would go on showing the last one.
        term.Screen = screen = new TermScreen(80, 24);
        dueColumns = dueRows = 0;
        due.Start();
        watch.Start();
    }

    // The shell starts once the box has its size and has kept it for a moment. A shell that is told a new size right after its
    // first prompt writes its screen anew, and the marks of that prompt are lost until the next one.
    void Due()
    {
        if (!IsLoaded || !term.IsVisible || term.ActualWidth < 1) return;
        int columns = term.Columns, rows = term.Rows;
        if (columns != dueColumns || rows != dueRows) { dueColumns = columns; dueRows = rows; return; }
        Begin(columns, rows);
    }

    // Starts the shell that is set, on a new screen of the box's size, in place of the one before. It starts in the folder where
    // the last one was.
    void Begin(int columns, int rows)
    {
        due.Stop();
        if (shell == null) shell = new TermSession(ui) { Ended = Over };
        shell.End();
        TermScreen s = screen = new TermScreen(columns, rows);
        term.Screen = s;
        Interlocked.Exchange(ref fed, 0);
        Interlocked.Exchange(ref fedWhen, 0);
        typedAt = typedWhen = 0;
        clean = entered = -1;
        owed = false;
        picked = "";
        Note(null);
        TermSession session = shell;
        bool broken = false;        // of this shell alone, and only its reader looks at it
        TermStart how = session.Start(settings.TermShell, null, columns, rows, (bytes, length) =>
        {
            // On the thread that reads the shell. A mistake in here would end the tray, and Basalt with it: so every one is
            // caught, whatever it is, and told to the window, which writes it down and ends this shell.
            if (broken) return;
            try
            {
                s.Nonce = session.Nonce;
                s.Feed(bytes, length);
                Interlocked.Exchange(ref fedWhen, Environment.TickCount64);
                Interlocked.Increment(ref fed);
                term.Wake();
            }
            catch (Exception e)
            {
                broken = true;
                try { ui.Post(x => Broke(s, e), null); }
                catch (Exception) { }       // the program is closing. Nothing may get out of this thread
            }
        });
        live = how == TermStart.Started;
        if (how == TermStart.Raised) Note(Lang.T("BasaltTray runs as administrator, so the terminal stays off."));
        else if (how == TermStart.NoHost) Note(Lang.T("This Windows cannot host a terminal (it needs Windows 10 1809 or newer)."));
        else if (how == TermStart.Failed) Note(Lang.T("The shell did not start."));
        Glance();
    }

    // What the shell showed could not be read, by a mistake of this program. It goes to the log of the tray's errors, and the
    // shell is ended: its screen may be wrong from here on.
    void Broke(TermScreen s, Exception e)
    {
        Faults.Note(e);
        if (gone || screen != s) return;
        shell.End();
        Over();
    }

    // The shell has ended. What it showed stays to be read, and to be given.
    void Over()
    {
        if (gone) return;
        live = false;
        Note(Lang.T("The shell ended."));
        Glance();
    }

    // Ends the shell and what runs in it: when the window closes, and when another bot is picked.
    void Leave()
    {
        due.Stop();
        watch.Stop();
        if (shell != null) shell.End();
        live = false;
        screen = null;
        term.Screen = null;
        picked = "";
        warned = 0;
        Note(null);
    }

    // The one place that writes to the shell: the keys of the box, what is pasted there, and a command that is put.
    void Write(string text)
    {
        if (shell == null || !live || text.Length == 0) return;
        long before = Interlocked.Read(ref fed);
        if (text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0) entered = screen.Prompts;
        string keys = shell.Shell == "powershell" ? TermSession.Key(text, screen.AtPrompt) : text;
        screen.Sent(text);
        shell.Write(keys);
        typedAt = before;
        typedWhen = Environment.TickCount64;
        // A key such as an arrow or Backspace may change nothing on the screen. Letters do.
        owed |= text[0] != '\e' && text.Any(c => c >= ' ' && c != '\x7f');
    }

    // Whether a command runs. The screen says so by where its cursor stands. But it loses the marks of the prompt with a new size,
    // it is behind what was written just now, and what a program prints can move the cursor back to the prompt. So an Enter that
    // went to the shell counts too, until the next prompt with its marks.
    bool Busy(TermScreen s) { lock (s.Lock) return live && (s.Running || entered == s.Prompts); }
    public bool Working { get { return screen != null && Busy(screen); } }

    void Resize(int columns, int rows)
    {
        TermScreen s = screen;
        if (s == null || s.Columns == columns && s.Rows == rows) return;
        s.Resize(columns, rows);
        if (live) shell.Resize(columns, rows);
        term.Wake();
    }

    // Whether the shell waits at its prompt with nothing typed there, so that a line may be put.
    //
    // The screen says so by the marks around the prompt, but not after an Enter before the next prompt: see Busy. And:
    // - With a new size it loses the marks until the next prompt. But only this window writes to the shell: as long as no more
    //   was written than at a moment when the prompt was seen empty, the shell still waits at that empty prompt. Not so on the
    //   other screen, where a program draws. After more was written, the screen says it again once the line there reads as the
    //   prompt did, and has no more. As long as the marks are there, they alone count.
    // - It is behind what was written just now. A line that was put stands at the prompt only once the shell has shown it, and a
    //   second one must not be typed behind it before. So after something was written, the screen counts again only when the
    //   shell has shown something since. A key can be one that the shell shows nothing for, such as Backspace at an empty
    //   prompt: after a key, a second in which nothing was shown is enough. After letters, it is not.
    // - A prompt stands empty for a moment also when more is on its way: what was typed while a command ran, or the next line of
    //   a batch file. So it counts once nothing has come for a while.
    bool Waits()
    {
        TermScreen s = screen;
        if (s == null || !live) return false;
        long written = shell.Written, now = Environment.TickCount64;
        bool empty, lost;
        lock (s.Lock)
        {
            empty = (s.AtPrompt || s.Lost) && s.Empty && entered != s.Prompts;
            lost = s.Lost && !s.Alternate && entered != s.Prompts;
        }
        if (Interlocked.Read(ref fed) > typedAt) owed = false;
        if (empty && written != clean && (Interlocked.Read(ref fed) > typedAt || !owed && now - typedWhen >= 1000) && now - Interlocked.Read(ref fedWhen) >= Calm) clean = written;
        if (!empty && !lost) clean = -1;
        return written == clean;
    }

    // Whether the window may close, or go on to another bot, on a wish that can be a slip: Esc, a shortcut, a pick, the way to the
    // bots. While a command runs in the terminal, the first such wish only says so, and one more within five seconds counts: a
    // new one, and not the same key that is still held. The X of the window does not ask.
    public bool MayClose()
    {
        TermScreen s = screen;
        if (gone || s == null || !Busy(s)) return true;
        long at = Environment.TickCount64, since = at - wished;
        bool told = warned != 0 && at - warned < Patience;
        wished = at;
        if (told && at - warned >= Slip && since >= Notch) return true;
        if (!told) warned = at;
        Note(Lang.T("A command is still running. Once more closes the terminal and ends it."), Patience);
        return false;
    }

    // Ctrl+Shift+Enter asks with what the terminal shows, wherever the keyboard is: it is taken before the question makes a new
    // line of it, and before a button that has the keyboard takes the Enter for a click.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Terminal && e.Key == Key.Enter && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && !e.Handled)
        {
            e.Handled = true;
            if (!e.IsRepeat) Pass();
        }
        base.OnPreviewKeyDown(e);
    }

    // Esc closes the window, as every one of the tray's, but not at once while a command runs. F6 goes from the question to the
    // terminal and back: the terminal has every other key for its shell, also Tab and Esc.
    bool stilled;       // the last Esc ended the voice

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Terminal && e.Key == Key.F6 && !e.Handled)
        {
            e.Handled = true;
            if (term.IsKeyboardFocusWithin) input.Focus(); else term.Focus();
            return;
        }
        // While an answer is read aloud, Esc ends that and the window stays.
        // The key that is still held down after that closes nothing.
        if (e.Key == Key.Escape && !e.Handled && e.IsRepeat && stilled) { e.Handled = true; return; }
        if (e.Key == Key.Escape) stilled = false;
        if (e.Key == Key.Escape && !e.Handled && Speaking()) { e.Handled = true; stilled = true; if (now != null) now.Reads = false; Hush(); return; }
        if (e.Key == Key.Escape && !e.Handled && (Terminal && e.IsRepeat || !MayClose())) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    // ---- the lines around the box ----

    // What the terminal has to say, over its last rows: a question about a paste, or what went wrong. ms: after that long it goes
    // by itself. While no shell runs, the reason for that is what stays to be read.
    void Note(string words, int ms = 0, bool asks = false)
    {
        if (!live && (asks || ms > 0)) return;
        if (!asks) pending = null;
        noteUntil = ms == 0 ? 0 : Environment.TickCount64 + ms;
        note.Text = words ?? "";
        noteRow.Visibility = Seen(words != null);
        paste.Visibility = drop.Visibility = Seen(asks);
        Dodge();
    }

    // While the cursor stands in the rows that the note takes there, it lies over the first ones instead, so that the prompt is not
    // under it. That is looked at again as long as the note is there: more output moves the cursor, and so does a new size.
    void Dodge()
    {
        if (noteRow.Visibility != Visibility.Visible) return;
        noteRow.UpdateLayout();
        bool low = screen != null && Interlocked.Read(ref fed) > 0 && (screen.CursorY + 1) * term.ActualHeight / screen.Rows <= term.ActualHeight - noteRow.ActualHeight;
        noteRow.VerticalAlignment = low ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        noteRow.BorderThickness = low ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1);
    }

    // What stands around the box, and whether the cards may put, as the screen is now. A few times a second while the terminal
    // is there, and whenever the window knows of a change.
    void Glance()
    {
        if (gone || !Terminal || screen == null) return;
        // A program such as mode con gave the console another size. It gets the box's own back.
        if (screen.Strayed() && live) shell.Resize(screen.Columns, screen.Rows);
        string folder = screen.Folder, name = Named(Runs);
        if (folder != null) TermSession.Last = folder;
        string told = Lang.T("The bot is told this folder."), place = folder == null ? name : Short(where, folder, true, f => name + " · " + f);
        if (folder != null && !place.EndsWith(folder, StringComparison.Ordinal)) told = folder + "\n" + told;
        if (where.Text != place) where.Text = place;
        if ((string)where.ToolTip != told) where.ToolTip = told;
        Settings.Remote at = server.Far;
        far.Visibility = Seen(at != null);
        if (at != null) far.Text = Lang.T("What you give goes to Basalt on {0}", at.Name);
        bool may = Waits();
        foreach (Button b in puts) b.Visibility = Ready(may);
        Gift g = Offer();
        if (state.Text != g.Says) state.Text = g.Says;
        tell.Content = picked.Length > 0 ? Lang.T("Ask about the selection") : Lang.T("Ask about the output");
        tell.IsEnabled = g.Text.Length > 0 && now == null && coming == 0;
        if (shell != null && shell.Dropped) { shell.Dropped = false; Note(Lang.T("The terminal took no more input; some was dropped."), Passing); }
        if (noteUntil != 0 && Environment.TickCount64 > noteUntil) Note(null);
        Dodge();
    }

    static int Count(string t) { return t.Length == 0 ? 0 : t.Count(c => c == '\n') + 1; }
    static string Lines(int n) { return n == 1 ? Lang.T("1 line") : Lang.T("{0} lines", n); }

    // A line with a part that can be long, a folder or a command: the part is shortened until the line has its room, so that
    // the rest of it is never cut off. Of a folder the end says the most, of a command the beginning.
    string Short(TextBlock on, string part, bool end, Func<string, string> line)
    {
        string all = line(part);
        double room = on.ActualWidth - 1, dots = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (room <= 0) return all;
        var face = new Typeface(on.FontFamily, on.FontStyle, on.FontWeight, on.FontStretch);
        for (int keep = part.Length; ; keep -= Math.Max(1, keep / 8))
        {
            int from = part.Length - keep;
            if (keep < part.Length && char.IsLowSurrogate(part[end ? from : keep])) from++;
            string text = keep >= part.Length ? all : line(end ? "…" + part.Substring(from) : part.Substring(0, part.Length - from) + "…");
            if (keep <= 4 || new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, on.FontSize, Brushes.Black, dots).Width <= room) return text;
        }
    }

    // What the button gives now, and how the line beside it says that: the selection; else the command that runs, or the last one,
    // with all that it showed, from its prompt on; else, when it is not known where that begins, the last lines of the screen.
    Gift Offer()
    {
        TermScreen s = screen;
        var g = new Gift { Says = Lang.T("Nothing to give yet") };
        if (s == null) return g;
        // As it read when it was selected. A program can have written something else there since.
        if (picked.Trim().Length > 0) return new Gift { Text = picked, Says = Lang.T("Gives: the selection · {0}", Lines(Count(picked))) };
        bool running;
        TermBlock b;
        string end;
        bool? failed;
        lock (s.Lock) { running = Busy(s); b = running ? s.Going() : s.Block(); end = b == null ? s.Last(LastLines) : ""; failed = b == null ? s.Failed : b.Failed; }
        g.Last = running ? "running" : failed == null ? "unknown" : failed == true ? "failed" : "ok";
        if (b != null)
        {
            string asked = Cut(string.Join(" ", b.Command.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)), 40);
            g.Text = b.Text;
            g.Command = b.Command;
            string many = Lines(b.Lines);
            g.Says = Short(state, asked, false, a => running ? Lang.T("Gives: {0} · still running · {1}", a, many) : b.Failed == null ? Lang.T("Gives: {0} · {1}", a, many)
                : b.Failed == true ? Lang.T("Gives: {0} · failed · {1}", a, many) : Lang.T("Gives: {0} · ok · {1}", a, many));
            return g;
        }
        if (end.Trim().Length > 0) { g.Text = end; g.Says = Count(end) == 1 ? Lang.T("Gives: the last line") : Lang.T("Gives: the last {0} lines", Count(end)); }
        return g;
    }

    // ---- from the terminal to the bot ----

    // Asks with what the terminal shows: what is typed as the question, or a question that fits. The only way by which anything
    // that stands in the terminal gets to the model. It goes without its middle when it is long, and nothing in it can pass for
    // the end of its part of the question.
    void Pass()
    {
        if (!Terminal || screen == null || coming > 0) return;
        if (now != null) { Say(Lang.T("The answer is still being written.")); return; }
        Gift g = Offer();
        if (g.Text.Trim().Length == 0) { Say(g.Says); return; }
        string t = input.Text.Trim();
        if (t.Length > LongestText) { Say(Lang.T("That text is too long.")); return; }
        if (t.Length == 0) t = g.Last == "failed" ? Lang.T("What went wrong?") : Lang.T("Explain this output.");
        g.Text = Commands.Guard(Commands.Clip(g.Text.Trim('\r', '\n')));
        Send(t, t, false, null, false, g);
    }

    // ---- from the bot to the terminal ----

    // The answer has ended: each block of commands in it becomes a card, where the block stood. Once, and never while the answer
    // still comes. What a card puts or copies is what Commands.Split made of the block, cleaned, and not the answer's own text.
    void Cards(Round r, string got)
    {
        Turn from = turns.Last();
        first = null;
        toCopy = false;
        List<Commands.Card> cards = Commands.Split(got, Runs == "cmd", screen == null ? null : screen.Folder);
        if (cards.Count == 0 || r.Shown == null) return;
        Commands.Card lead = cards.FirstOrDefault(c => c.Lines.Length > 0 || c.Whole || c.Long);
        if (lead != null) { first = lead.Lines.FirstOrDefault(); toCopy = first == null; }
        var old = (Paragraph)r.Shown.Parent;
        bool end = AtEnd;
        // What was said before a search stands before the answer, in the same paragraph.
        string said;
        lock (r) said = r.Text.ToString(0, r.From);
        int at = 0;
        // own: what the bot says. Else it is what a command showed, with every mark in it.
        Action<string, bool> words = (t, own) =>
        {
            t = t.Trim('\r', '\n', ' ', '\t');
            if (t.Length == 0) return;
            var run = new Run();
            var p = new Paragraph(run);
            p.SetResourceReference(StyleProperty, "Answered");
            old.SiblingBlocks.InsertBefore(old, p);
            Print(run, t, new Marks(r.Marks.Exact || !own).Read(t, false));
        };
        foreach (Commands.Card c in cards)
        {
            words(said + got.Substring(at, c.At - at), true);
            said = "";
            old.SiblingBlocks.InsertBefore(old, new BlockUIContainer(Card(c, from)) { Margin = new Thickness(0, 4, 0, 8), Tag = c.Text });
            words(c.Came, false);
            at = c.End;
        }
        words(got.Substring(at), true);
        old.SiblingBlocks.Remove(old);
        r.Shown = null;
        if (end) answer.ScrollToEnd();
    }

    // What is selected in the conversation is copied. A card is no text for the box that shows it: it would leave the commands out
    // without a word.
    void Copied(object from, DataObjectCopyingEventArgs e)
    {
        TextPointer a = answer.Selection.Start, z = answer.Selection.End;
        List<Block> some = answer.Document.Blocks.OfType<Section>().SelectMany(m => m.Blocks).Where(b => b.ContentEnd.CompareTo(a) > 0 && b.ContentStart.CompareTo(z) < 0).ToList();
        if (e.IsDragDrop || !some.Any(b => b is BlockUIContainer)) return;
        e.CancelCommand();
        string all = string.Join("\r\n", some.Select(b => b is BlockUIContainer ? (string)b.Tag
            : new TextRange(b.ContentStart.CompareTo(a) < 0 ? a : b.ContentStart, b.ContentEnd.CompareTo(z) > 0 ? z : b.ContentEnd).Text));
        try { Keep(all); }
        catch (ExternalException) { Say(Lang.T("Another program holds the clipboard.")); }
    }

    // One block of commands: each line with its link to the terminal, and a link that copies them all. A block that is too long
    // for the prompt is only to copy, and so is one command over several lines. from: the answer that it stands in.
    FrameworkElement Card(Commands.Card c, Turn from)
    {
        var rows = new StackPanel();
        if (c.Risky) rows.Children.Add(Words(Lang.T("Read this first: it can delete, overwrite or change this PC."), "SystemFillColorCautionBrush"));
        if (c.Cleaned) rows.Children.Add(Words(Lang.T("Hidden characters were removed."), "TextFillColorSecondaryBrush"));
        if (c.Whole || c.Long) rows.Children.Add(Words(Lang.T("To run this, copy it and paste it in the terminal with Ctrl+V."), "TextFillColorSecondaryBrush"));
        Button copy = Link(Lang.T("Copy"), Lang.T("Copies the commands of this card."), () =>
        {
            try { Keep(c.Text); Say(Lang.T("Copied.")); }
            catch (ExternalException) { Say(Lang.T("Another program holds the clipboard.")); }
        });
        if (c.Lines.Length == 1) rows.Children.Add(Row(c.Lines[0], Putter(c.Lines[0], from), copy));
        else
        {
            foreach (string line in c.Lines) rows.Children.Add(Row(line, Putter(line, from)));
            // Of a long block the first lines show, and the rest is reached by scrolling.
            if (c.Lines.Length == 0) rows.Children.Add(new ScrollViewer { Content = Mono(c.Text), MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 2) });
            copy.HorizontalAlignment = HorizontalAlignment.Right;
            rows.Children.Add(copy);
        }
        var box = new Border { Child = rows, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 6) };
        box.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        box.SetResourceReference(Border.BorderBrushProperty, c.Risky ? "SystemFillColorCautionBrush" : "CardStrokeColorDefaultBrush");
        return box;
    }

    Button Putter(string line, Turn from)
    {
        Button b = Link(Lang.T("Put in terminal"), Lang.T("Types this line at the terminal's prompt, without Enter: you read it there and press Enter yourself. "
            + "Ctrl+Enter does it for the first command of the newest answer, and F6 goes back to the question."), () => Hand(line, from));
        b.Visibility = Ready(Waits());
        puts.Add(b);
        return b;
    }

    // Where it does not show, its room stays: with each command that runs, the lines of the conversation would move.
    static Visibility Ready(bool may) { return may ? Visibility.Visible : Visibility.Hidden; }

    // A line of a card with its links at the right.
    static FrameworkElement Row(string line, params Button[] links)
    {
        var all = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (Button b in links) all.Children.Add(b);
        var row = new Ui.Beside { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(Mono(line));
        row.Children.Add(all);
        return row;
    }

    static TextBlock Mono(string t)
    {
        return new TextBlock { Text = t, FontFamily = codeFont, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    }

    static TextBlock Words(string t, string colour)
    {
        var b = new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
        b.SetResourceReference(TextBlock.ForegroundProperty, colour);
        return b;
    }

    // It does not take the keyboard: that stays where the user types.
    static Button Link(string words, string tip, Action does)
    {
        var b = new Button { Content = words, ToolTip = tip, Margin = new Thickness(14, 0, 0, 0), Focusable = false };
        b.SetResourceReference(StyleProperty, "LinkButton");
        b.Click += (s, e) => does();
        return b;
    }

    // Puts a command at the terminal's prompt, without Enter, and the keyboard goes there with it. The box itself looks once
    // more whether the shell waits there, takes out of the line what is no letter, and keeps Enter back for a moment.
    // from: the answer that it is of, or null for the newest one.
    void Hand(string line, Turn from = null)
    {
        if (!Terminal || screen == null) return;
        if (line == null) Say(toCopy ? Lang.T("To run this, copy it and paste it in the terminal with Ctrl+V.") : Lang.T("The newest answer has no command for the terminal."));
        else if (term.Put(line))
        {
            // What the user took of an answer is worth to be remembered with it.
            from = from ?? turns.LastOrDefault(t => t.Role == "assistant");
            string took = "\n(The user put this into the terminal: " + line + ")";
            if (from != null && !from.Kept.Contains(took)) from.Kept += took;
        }
        else Say(Lang.T("The terminal does not wait at an empty prompt, so nothing was put there."));
        Glance();
    }
}
