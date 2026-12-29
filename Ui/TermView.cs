using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ui
{
    // The terminal's box. It draws what a TermScreen holds, in cells of one size, and makes of the keys what a shell reads.
    //
    // It does not know the shell. What is typed, pasted or put goes out through Typed and nowhere else, and the box only reads
    // the screen: nothing that stands there is ever handed on, but for a selection that the user copies.
    //
    // Whoever feeds the screen calls Wake after it, from any thread. The box then copies the rows that changed, under the
    // screen's lock, and draws them when the lock is free again: at most every 33 ms, and only as long as something changes.
    // It never reads what a shell wrote itself.
    //
    // All keys go to the shell, also Tab and Esc. Not: F6, which the window has for the way out of the box. Ctrl+C with a
    // selection, which copies it. Ctrl+V, Shift+Insert and the right mouse button, which paste. Shift+PgUp and Shift+PgDn,
    // which go through the lines above as the wheel does.
    public class TermView : FrameworkElement
    {
        public const int MostPaste = 20000;     // characters: more is not pasted
        const double Em = 13, Edge = 4;         // the size of the letters, and the room around the cells
        const int Calm = 500;                   // ms from when Enter was let go until it counts again
        const int Ground = 16, Ink = 17, Picked = 18;

        // The sixteen colours with a name, as TermCell counts them, then the box's ground, its writing, and the ground of
        // what is selected. In the light ones a name stands for what shells use it for, and not for how it looks: they write
        // their usual text in white, so white is dark there, and black is light.
        static readonly int[] Dark =
        {
            0x0C0C0C, 0xD13438, 0x2EA043, 0xC19C00, 0x3B78DD, 0xA347BA, 0x3A96DD, 0xCCCCCC,
            0x767676, 0xF1707B, 0x56D364, 0xF9F1A5, 0x79B8FF, 0xD69AE8, 0x61D6D6, 0xF2F2F2, 0x111111, 0xCCCCCC, 0x264F78
        };
        static readonly int[] Light =
        {
            0xF0F0F0, 0xB3261E, 0x0E6B0E, 0x7A5600, 0x0842A0, 0x7A1F8A, 0x0B5E70, 0x2B2B2B,
            0x767676, 0xD32F2F, 0x1A7F37, 0x9A6700, 0x0969DA, 0xB5179E, 0x0A7EA4, 0x0C0C0C, 0xFDFDFD, 0x1B1B1B, 0xB5D5FF
        };
        static readonly DependencyProperty LookProperty = DependencyProperty.Register("Look", typeof(Brush), typeof(TermView), new PropertyMetadata(null, (d, e) => ((TermView)d).Look()));

        // The clipboard, which the tests leave alone: what a paste reads, and where a copy goes.
        internal static Func<string> Board = () => Clipboard.GetText();
        internal static Action<string> Keep = text => Clipboard.SetText(text);

        public Action<string> Typed = s => { };                 // for the shell. The only way out of the box
        public Action<int, int> Sized = (c, r) => { };          // the columns and rows that fit, 80 ms after the size changed last
        public Action<string, int, bool> Several = (t, n, some) => { };     // a paste of so many lines. It was not sent: Paste does that, after a yes. some: as Cleaned
        public Action Cleaned = () => { };                      // something that cannot be seen was taken out of what was pasted
        public Action Refused = () => { };                      // a paste was too long, and was not sent
        public Action Chosen = () => { };                       // the selection came, went, or is another one
        // Whether the shell waits at its prompt with nothing typed there. The screen says so by the marks around the prompt. The
        // window can know it where the screen cannot, as after a new size: it sets this then, and Put asks it in the screen's place.
        public Func<bool> Waits;

        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(Pace) };
        readonly DispatcherTimer settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        readonly VisualCollection lines;        // a picture for each row, so that a row is drawn anew alone
        readonly GlyphTypeface[] face = new GlyphTypeface[2];       // the font, and its bold
        readonly Dictionary<int, ushort>[] glyphs = { new Dictionary<int, ushort>(), new Dictionary<int, ushort>() };
        readonly Dictionary<int, SolidColorBrush> brushes = new Dictionary<int, SolidColorBrush>();
        readonly List<ushort> run = new List<ushort>();
        Typeface other;                         // for what the font does not have: Windows finds another one
        readonly Dictionary<int, GlyphRun> others = new Dictionary<int, GlyphRun>();        // what it found, or null where that is no single picture
        double dots, wide, high, foot, edge;    // pixels to a unit; a cell's size, from its top to where the letters stand, and the room around
        int[] table;

        TermScreen screen;
        TermCell[][] cells = new TermCell[0][];     // the rows as they were copied last
        int[] fore = new int[0], behind = new int[0];
        int cols, rows, kept;                   // of the screen, when it was copied
        long top;
        int back;                               // so many lines above the screen's own the box shows
        int cursorX, cursorY = -1;              // the row is -1 when the cursor is not to be seen
        int markBack, markKept;
        bool stale;                             // every row is to be copied and drawn anew
        int awake;

        long fromLine, toLine;                  // the selection: from where the mouse went down to where it is, by the lines' numbers
        int fromAt, toAt;
        bool chosen;
        int toldCols, toldRows;
        bool shut, up;                          // Enter does not count; and it was let go since
        long at;
        internal int Drawn;                     // rows that were drawn, for the tests

        public TermView()
        {
            lines = new VisualCollection(this);
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            Cursor = Cursors.IBeam;
            TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);        // the ground under the letters is the box's own, without holes
            foreach (string names in new[] { "Cascadia Mono, Consolas", "Courier New" })
            {
                var family = new FontFamily(names);
                other = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                if (!other.TryGetGlyphTypeface(out face[0])) continue;
                if (!new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out face[1])) face[1] = face[0];
                break;
            }
            table = Shell.Dark ? Dark : Light;
            Fit(VisualTreeHelper.GetDpi(this).PixelsPerDip);
            SetResourceReference(LookProperty, "TextFillColorPrimaryBrush");        // it changes with the theme, and Look is called
            frames.Tick += (s, e) => Frame();
            settle.Tick += (s, e) => { settle.Stop(); Tell(); };
            IsVisibleChanged += (s, e) => { stale = true; Wake(); };
            // Not only at the end: when Windows changes its theme, WPF takes every window's content out and puts it back in.
            Unloaded += (s, e) => { frames.Stop(); settle.Stop(); Interlocked.Exchange(ref awake, 0); };
            Loaded += (s, e) => { stale = true; Wake(); settle.Start(); };
        }

        // What is shown. Another one begins at its end, with nothing selected.
        internal TermScreen Screen
        {
            get { return screen; }
            set
            {
                screen = value;
                top = back = 0;
                Choose(0, 0, 0, 0);
                stale = true;
                Wake();
            }
        }

        // The columns and rows that fit now, within what a screen can have.
        public int Columns { get { return Math.Max(20, Math.Min(300, (int)((ActualWidth - 2 * edge) / wide + .001))); } }
        public int Rows { get { return Math.Max(5, Math.Min(120, (int)((ActualHeight - 2 * edge) / high + .001))); } }

        // The text that is selected, or none.
        public string Selection
        {
            get
            {
                if (!chosen || screen == null) return "";
                bool turned = toLine < fromLine || toLine == fromLine && toAt < fromAt;
                return turned ? screen.Text(toLine, toAt, fromLine, fromAt) : screen.Text(fromLine, fromAt, toLine, toAt);
            }
        }

        // Something came to the screen. From any thread, and it never waits.
        public void Wake()
        {
            if (Interlocked.Exchange(ref awake, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { frames.Start(); Frame(); }));
        }

        // Types a line at the prompt, without Enter, and takes the keyboard. Only while the shell waits at its prompt with nothing
        // typed there, as Waits or else the screen says: at any other time the line would go to a program, or into the middle of
        // another line, and so nothing is typed, and this says false. What Commands.Clean removes is not typed: no line end and
        // no other control character.
        // After it Enter does not count until it was let go and half a second has passed. The Enter that was held when the line
        // was put, or that comes right after, was not meant for a command that the user has not read yet.
        public bool Put(string line)
        {
            bool some;
            line = Commands.Clean(line, out some);
            if (screen == null || !(Waits != null ? Waits() : screen.Empty) || line.Trim().Length == 0) return false;
            Send(line);
            Focus();
            shut = true;
            up = !Keyboard.IsKeyDown(Key.Enter);
            at = Environment.TickCount64;
            return true;
        }

        // Types a text as the clipboard gave it, every line of it with its Enter. For the paste of several lines that Several told,
        // once the user said yes to it.
        public void Paste(string text)
        {
            bool some;
            text = Plain(text, out some);
            if (text.Length > MostPaste) Refused();
            else if (text.Length > 0) Send(screen != null && screen.Bracketed ? "\e[200~" + text + "\e[201~" : text);
        }

        // ---- keys ----

        // What a key is for the shell, as xterm writes it. Null for a key that is none of these: a letter or a sign comes as text.
        // app: a program asked for the arrows in their other form. Shift, Alt and Ctrl with an arrow or a function key are a
        // number in its sequence. Alt with another key is an escape character before it.
        internal static string Keys(Key key, ModifierKeys held, bool app)
        {
            bool shift = (held & ModifierKeys.Shift) != 0, alt = (held & ModifierKeys.Alt) != 0, ctrl = (held & ModifierKeys.Control) != 0;
            string with = shift || alt || ctrl ? ";" + (1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0)) : null, esc = alt ? "\e" : "";
            switch (key)
            {
                case Key.Enter: return esc + (ctrl ? "\n" : "\r");
                case Key.Back: return esc + (ctrl ? "\b" : "\x7f");
                case Key.Tab: return shift ? "\e[Z" : "\t";
                case Key.Escape: return "\e";
                case Key.Space: return ctrl ? "\0" : null;
            }
            if (ctrl && key >= Key.A && key <= Key.Z) return esc + (char)(key - Key.A + 1);
            if (key >= Key.End && key <= Key.Down)
            {
                char c = "FHDACB"[key - Key.End];       // End, Home, Left, Up, Right, Down
                return with != null ? "\e[1" + with + c : (app ? "\eO" : "\e[") + c;
            }
            if (key >= Key.F1 && key <= Key.F4) return (with != null ? "\e[1" + with : "\eO") + (char)('P' + (key - Key.F1));
            int n = key == Key.Insert ? 2 : key == Key.Delete ? 3 : key == Key.PageUp ? 5 : key == Key.PageDown ? 6
                : key >= Key.F5 && key <= Key.F12 ? new[] { 15, 17, 18, 19, 20, 21, 23, 24 }[key - Key.F5] : 0;
            return n == 0 ? null : "\e[" + n + with + "~";
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            ModifierKeys held = Keyboard.Modifiers;
            bool shift = (held & ModifierKeys.Shift) != 0, alt = (held & ModifierKeys.Alt) != 0, ctrl = (held & ModifierKeys.Control) != 0;
            // F6, Ctrl+Shift+Enter and Alt+F4 are the window's. Ctrl and Alt together are the key AltGr: its character comes as text.
            if (key == Key.F6 || ctrl && shift && key == Key.Enter || ctrl && alt || alt && key == Key.F4) return;
            e.Handled = true;
            if (shift && !ctrl && !alt && (key == Key.PageUp || key == Key.PageDown)) Roll(key == Key.PageUp ? rows - 1 : 1 - rows);
            else if (ctrl && key == Key.V || shift && !ctrl && !alt && key == Key.Insert) Pasted();
            else if (ctrl && key == Key.C && chosen) Copy();
            // The tray's own way to take what is selected in the program in front, too. The shell is never given it.
            else if (ctrl && !shift && !alt && key == Key.Insert) { if (chosen) Copy(); }
            else
            {
                string s = Keys(key, held, screen != null && screen.AppKeys);
                if (s == null) { e.Handled = false; return; }
                // An Enter that only repeats because the key is held is none, and neither is one that comes too soon after Put.
                bool enter = s.IndexOf('\r') >= 0 || s.IndexOf('\n') >= 0;
                if (!enter || !e.IsRepeat && Open()) Send(s);
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if ((e.Key == Key.System ? e.SystemKey : e.Key) != Key.Enter) return;
            up = true;
            at = Environment.TickCount64;
        }

        // Whether an Enter that was pressed just now counts. One that does not must be let go before the next can.
        bool Open()
        {
            if (shut && up && Environment.TickCount64 - at >= Calm) shut = false;
            if (shut) up = false;
            return !shut;
        }

        // Letters and signs, as the keyboard's layout makes them. With Alt held they come apart from the rest, and go after an
        // escape character. A control character is never taken from here: the keys for those are made in OnKeyDown, where Enter
        // can be held back.
        protected override void OnTextInput(TextCompositionEventArgs e)
        {
            bool alt = e.Text.Length == 0;
            string text = alt ? e.SystemText : e.Text;
            if (text.Length == 0 || alt && text == " ") return;         // Alt+Space opens the window's menu
            foreach (char c in text) if (char.IsControl(c)) return;
            e.Handled = true;
            Send(alt ? "\e" + text : text);
        }

        // The one place where the box hands something on for the shell. The box then shows the end again, with nothing selected.
        void Send(string s)
        {
            if (s.Length == 0) return;
            Unchoose();
            if (back != 0) { back = 0; stale = true; Frame(); }
            Typed(s);
        }

        // ---- clipboard ----

        // A text as it may be pasted: each line ends with one CR, and is cleaned like a line that is put. So nothing in it is a key
        // that the user did not see, and what runs is what the box shows. A tab is a space: for the shell it would be the key that
        // completes a name, and the line that runs another one. removed: something that cannot be seen was in it.
        static string Plain(string text, out bool removed)
        {
            string[] all = (text ?? "").Replace("\r\n", "\r").Replace('\n', '\r').Split('\r');
            removed = false;
            for (int i = 0; i < all.Length; i++) { bool some; all[i] = Commands.Clean(all[i], out some); removed |= some; }
            return string.Join("\r", all);
        }

        // The clipboard's text goes to the shell as if it were typed, when it is one line: without the line's end, so it is not
        // run by that. Several lines are not sent, since each would run as it arrives. They are told, for the window to ask first.
        void Pasted()
        {
            string text;
            bool some;
            try { text = Board() ?? ""; }
            catch (ExternalException) { return; }       // another program holds the clipboard
            if (text.Replace("\r\n", "\n").Length > MostPaste) { Refused(); return; }
            text = Plain(text, out some);
            // Blanks alone behind the last line's end are no line. They are the indent of the next one, which was selected with it.
            if (text.TrimEnd(' ').EndsWith('\r')) text = text.TrimEnd(' ');
            string one = text.TrimEnd('\r');
            int n = one.Split('\r').Length;
            if (n > 1) { Several(text, n, some); return; }
            Paste(one);
            if (some) Cleaned();
        }

        void Copy()
        {
            string text = Selection;
            Unchoose();
            try { if (text.Length > 0) Keep(text); }
            catch (ExternalException) { }       // another program holds the clipboard
        }

        // ---- mouse ----

        // The line and the place between two cells that are nearest to a point of the box.
        void Spot(Point p, out long line, out int place)
        {
            line = top - back + Math.Max(0, Math.Min(rows - 1, (int)Math.Floor((p.Y - edge) / high)));
            place = Math.Max(0, Math.Min(cols, (int)Math.Round((p.X - edge) / wide)));
        }

        // Selects from a place to another one, in either order. The same place twice: nothing is selected.
        void Choose(long line, int place, long toLine, int toPlace)
        {
            bool before = chosen;
            if (line == fromLine && place == fromAt && toLine == this.toLine && toPlace == toAt) return;
            fromLine = line; fromAt = place; this.toLine = toLine; toAt = toPlace;
            chosen = line != toLine || place != toPlace;
            if (!chosen && !before) return;
            stale = true;
            Frame();
            Chosen();
        }

        // Nothing is selected any more, also when the mouse still drags: its next move would begin at the first line that is kept.
        void Unchoose()
        {
            ReleaseMouseCapture();
            Choose(0, 0, 0, 0);
        }

        bool Selected(long line, int place)
        {
            bool turned = toLine < fromLine || toLine == fromLine && toAt < fromAt;
            long a = turned ? toLine : fromLine, b = turned ? fromLine : toLine;
            int first = turned ? toAt : fromAt, last = turned ? fromAt : toAt;
            return (line > a || line == a && place >= first) && (line < b || line == b && place < last);
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            Focus();
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Right) Pasted();
            if (e.ChangedButton != MouseButton.Left) return;
            long line;
            int place;
            Spot(e.GetPosition(this), out line, out place);
            Choose(line, place, line, place);
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured) return;
            long line;
            int place;
            Spot(e.GetPosition(this), out line, out place);
            Choose(fromLine, fromAt, line, place);
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left) ReleaseMouseCapture();
        }

        // Three lines for each notch of the wheel. A touchpad sends small parts of one.
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            turned += e.Delta;
            Roll(turned / 40);
            turned %= 40;
            e.Handled = true;
        }
        int turned;

        // Shows what is so many lines further up, or down for a number below 0. The other screen has no lines above it.
        void Roll(int by)
        {
            int to = Math.Max(0, Math.Min(back + by, screen == null || screen.Alternate ? 0 : screen.Kept));
            if (to == back) return;
            back = to;
            stale = true;
            Frame();
        }

        // ---- size ----

        // The size of a cell in whole pixels of the screen, so that every letter lies on them in the same way.
        void Fit(double pixels)
        {
            dots = pixels;
            wide = Math.Round(face[0].AdvanceWidths[face[0].CharacterToGlyphMap['M']] * Em * dots) / dots;
            high = Math.Ceiling(face[0].Height * Em * dots) / dots;
            foot = Math.Round((face[0].Baseline * Em + (high - face[0].Height * Em) / 2) * dots) / dots;
            edge = Math.Round(Edge * dots) / dots;
            others.Clear();
        }

        protected override Size ArrangeOverride(Size size)
        {
            double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (pixels != dots)
            {
                Fit(pixels);
                stale = true;
                Wake();
                settle.Stop();
                settle.Start();
            }
            return size;
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); InvalidateArrange(); }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            settle.Stop();
            settle.Start();
        }

        // The size has been the same for 80 ms. It is told when other columns or rows fit than were told last.
        void Tell()
        {
            if (ActualWidth < 1 || ActualHeight < 1) return;
            int c = Columns, r = Rows;
            if (c == toldCols && r == toldRows) return;
            toldCols = c;
            toldRows = r;
            Sized(c, r);
        }

        // ---- drawing ----

        // The theme is another one.
        void Look()
        {
            table = Shell.Dark ? Dark : Light;
            brushes.Clear();
            InvalidateVisual();
            stale = true;
            Wake();
        }

        // Nothing is new: no more frames until the next Wake. A change that came just now is not lost by that.
        void Rest()
        {
            frames.Stop();
            Interlocked.Exchange(ref awake, 0);
            if (IsVisible && screen != null && screen.Dirty) Wake();
        }

        // The picture of what came. One that takes long is followed by a pause as long as that, for the keys, the mouse and the rest
        // of the tray, which have the same thread.
        void Frame()
        {
            long from = Stopwatch.GetTimestamp();
            Picture();
            double took = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            TimeSpan next = TimeSpan.FromMilliseconds(Math.Max(Pace, Math.Min(1000, 2 * took)));
            if (frames.Interval != next) frames.Interval = next;
        }
        const int Pace = 33;        // ms from one to the next

        // Copies the rows that changed, under the screen's lock, and draws them after it.
        void Picture()
        {
            TermScreen s = screen;
            if (s == null || !IsVisible) { Rest(); return; }
            var again = new List<int>();
            lock (s.Lock)
            {
                if (!stale && !s.Dirty) { Rest(); return; }
                bool all = stale;
                long first = s.Top;
                if (s.Columns != cols || s.Rows != rows)
                {
                    cols = s.Columns;
                    rows = s.Rows;
                    cells = new TermCell[rows][];
                    for (int i = 0; i < rows; i++) cells[i] = new TermCell[cols];
                    fore = new int[cols];
                    behind = new int[cols];
                    all = true;
                }
                // While lines above are shown they stay where they are, and what comes goes on below them.
                if (back > 0) back += (int)Math.Min(first - top, TermScreen.Most);
                back = s.Alternate ? 0 : Math.Max(0, Math.Min(back, s.Kept));
                all |= first != top;
                top = first;
                kept = s.Kept;
                int x = s.CursorX, y = s.CursorShown && s.CursorY + back < rows ? s.CursorY + back : -1;
                bool moved = x != cursorX || y != cursorY;
                for (int i = 0; i < rows; i++)
                {
                    long line = first - back + i;
                    if (!all && !(line >= first && s.Changed((int)(line - first))) && !(moved && (i == y || i == cursorY))) continue;
                    s.Read(line, cells[i]);
                    again.Add(i);
                }
                cursorX = x;
                cursorY = y;
                s.Seen();
            }
            stale = false;
            // A selection whose lines are no longer kept is none.
            if (chosen && Math.Min(fromLine, toLine) < top - kept) { chosen = false; fromLine = toLine; fromAt = toAt; Chosen(); }
            while (lines.Count > rows) lines.RemoveAt(lines.Count - 1);
            while (lines.Count < rows) lines.Add(new DrawingVisual());
            foreach (int i in again) Draw(i);
            if (back != markBack || back > 0 && kept != markKept) InvalidateVisual();
        }

        // The ground, and at the right a mark for where the box is among the lines, while it does not show their end.
        protected override void OnRender(DrawingContext g)
        {
            g.DrawRectangle(Brush(table[Ground]), null, new Rect(RenderSize));
            markBack = back;
            markKept = kept;
            if (back == 0 || kept == 0) return;
            double h = Math.Max(12, ActualHeight * rows / (kept + rows));
            g.DrawRectangle(Brush(table[8]), null, new Rect(ActualWidth - 3, (ActualHeight - h) * (kept - back) / kept, 3, h));
        }

        // One row: what is behind the cells, the letters, the lines under them, and the cursor.
        void Draw(int row)
        {
            Drawn++;
            var picture = (DrawingVisual)lines[row];
            picture.Offset = new Vector(edge, edge + row * high);
            TermCell[] c = cells[row];
            long line = top - back + row;
            using (DrawingContext g = picture.RenderOpen())
            {
                for (int i = 0; i < cols; i++) Colours(c[i], chosen && Selected(line, i), out fore[i], out behind[i]);
                // Each stretch of one colour is one piece, so that no seam shows between two cells.
                for (int i = 0, j; i < cols; i = j)
                {
                    for (j = i + 1; j < cols && behind[j] == behind[i]; j++) { }
                    if (behind[i] != table[Ground]) g.DrawRectangle(Brush(behind[i]), null, new Rect(i * wide, 0, (j - i) * wide, high));
                }
                for (int i = 0; i < cols; )
                {
                    TermCell k = c[i];
                    int bold = (k.Look & TermScreen.Bold) != 0 ? 1 : 0;
                    ushort glyph;
                    if (k.Rune == 0 || (k.Look & TermScreen.Tail) != 0) { i++; continue; }
                    if ((k.Look & TermScreen.Wide) != 0 || !Glyph(bold, k.Rune, out glyph))
                    {
                        // What the font does not have, and what takes two cells, is written alone, in a font that Windows finds for it.
                        GlyphRun its = Other(k.Rune);
                        if (its != null) g.DrawGlyphRun(Brush(fore[i]), new GlyphRun(its.GlyphTypeface, its.BidiLevel, false, its.FontRenderingEmSize, (float)dots, its.GlyphIndices, new Point(i * wide + its.BaselineOrigin.X, foot), its.AdvanceWidths, its.GlyphOffsets, null, null, null, null, null));
                        else
                        {
                            FormattedText t = Alone(k.Rune, Brush(fore[i]));
                            g.DrawText(t, new Point(i * wide, foot - t.Baseline));
                        }
                        i++;
                        continue;
                    }
                    // The letters of one colour and weight that follow each other are one run, each on its cell.
                    int from = i;
                    run.Clear();
                    for (; i < cols && c[i].Rune != 0 && fore[i] == fore[from] && (c[i].Look & (TermScreen.Bold | TermScreen.Wide | TermScreen.Tail)) == (k.Look & TermScreen.Bold) && Glyph(bold, c[i].Rune, out glyph); i++) run.Add(glyph);
                    var steps = new double[run.Count];
                    Array.Fill(steps, wide);
                    g.DrawGlyphRun(Brush(fore[from]), new GlyphRun(face[bold], 0, false, Em, (float)dots, run.ToArray(), new Point(from * wide, foot), steps, null, null, null, null, null, null));
                }
                double thin = Math.Max(1, Math.Round(dots)) / dots;
                for (int i = 0; i < cols; i++)
                    if ((c[i].Look & TermScreen.Underline) != 0) g.DrawRectangle(Brush(fore[i]), null, new Rect(i * wide, foot + thin, wide, thin));
                if (row != cursorY || cursorX >= cols) return;
                // A bar while the keys come here, and only the cell's outline while they do not.
                if (IsKeyboardFocused) g.DrawRectangle(Brush(table[Ink]), null, new Rect(cursorX * wide, 0, 2 * thin, high));
                else g.DrawRectangle(null, new Pen(Brush(table[Ink]), thin), new Rect(cursorX * wide + thin / 2, thin / 2, wide - thin, high - thin));
            }
        }

        // The colours of a cell as numbers of red, green and blue: of its letter, and of what is behind it.
        void Colours(TermCell c, bool selected, out int letter, out int ground)
        {
            letter = Rgb(c.Fore, Ink);
            ground = Rgb(c.Back, Ground);
            if ((c.Look & TermScreen.Inverse) != 0) { int was = letter; letter = ground; ground = was; }
            bool named = c.Fore <= 16 && c.Back <= 16 && c.Fore != c.Back;
            if (selected) ground = table[Picked];
            // Two colours with a name can come too near to each other to be read, as the theme has them, and so can a letter and
            // the selection. Then the letter is written in the box's usual colour, or in its ground's, whichever is further off.
            // Colours that a program mixed itself are left as they are, and so is the same colour twice.
            if ((named || selected) && Apart(letter, ground) < 3)
                letter = Apart(table[Ink], ground) > Apart(table[Ground], ground) ? table[Ink] : table[Ground];
        }

        int Rgb(int colour, int usual)
        {
            return colour == 0 ? table[usual] : colour >= TermScreen.Own ? colour - TermScreen.Own : colour <= 16 ? table[colour - 1] : TermScreen.Mixed(colour - 1);
        }

        // How far two colours are apart for the eye: from 1 for the same to 21 for black and white.
        static double Apart(int a, int b)
        {
            double x = Bright(a), y = Bright(b);
            return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
        }

        static double Bright(int c)
        {
            return .2126 * Math.Pow((c >> 16 & 255) / 255.0, 2.2) + .7152 * Math.Pow((c >> 8 & 255) / 255.0, 2.2) + .0722 * Math.Pow((c & 255) / 255.0, 2.2);
        }

        SolidColorBrush Brush(int rgb)
        {
            SolidColorBrush b;
            if (brushes.TryGetValue(rgb, out b)) return b;
            if (brushes.Count > 4000) brushes.Clear();      // a picture in all colours went by
            b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            return brushes[rgb] = b;
        }

        FormattedText Alone(int rune, Brush ink) { return new FormattedText(char.ConvertFromUtf32(rune), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, other, Em, ink, dots); }

        // The picture that Windows finds for a character in another font. To look for it can take a fifth of a millisecond, and a
        // screen full of Chinese has thousands of them: so it is done once for each. Null when it is not one picture alone.
        GlyphRun Other(int rune)
        {
            GlyphRun its;
            if (others.TryGetValue(rune, out its)) return its;
            if (others.Count > 30000) others.Clear();
            var all = new DrawingGroup();
            using (DrawingContext g = all.Open()) g.DrawText(Alone(rune, Brushes.Black), new Point(0, 0));
            Drawing one = all;
            while (one is DrawingGroup x && x.Children.Count == 1 && x.Transform == null && x.ClipGeometry == null) one = x.Children[0];
            its = one is GlyphRunDrawing found ? found.GlyphRun : null;
            return others[rune] = its;
        }

        // The font's picture for a character. False when it has none.
        bool Glyph(int bold, int rune, out ushort glyph)
        {
            if (glyphs[bold].TryGetValue(rune, out glyph)) return glyph != 0;
            if (glyphs[bold].Count > 20000) glyphs[bold].Clear();
            face[bold].CharacterToGlyphMap.TryGetValue(rune, out glyph);
            glyphs[bold][rune] = glyph;
            return glyph != 0;
        }

        protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusedChanged(e);
            stale = true;
            Frame();
        }

        protected override int VisualChildrenCount { get { return lines.Count; } }
        protected override Visual GetVisualChild(int i) { return lines[i]; }
    }
}
