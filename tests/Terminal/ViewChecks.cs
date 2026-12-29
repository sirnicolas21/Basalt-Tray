using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Text; using System.Threading;
using System.Windows; using System.Windows.Controls; using System.Windows.Input; using System.Windows.Media; using System.Windows.Threading;
// The terminal's box, in a bare window, fed from a screen. No shell runs here: what the box would hand to one is caught and compared.
// The keys are given to the box alone, as the events that WPF makes of them. The PC's own keyboard is not touched, and neither is its clipboard:
// the box reads and writes one that is made here.
static class ViewChecks
{
    const string N = "00112233445566778899aabbccddeeff", St = "\e\\";
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static readonly int[] Ctrl = { 0x11, 0xA2 }, Shift = { 0x10, 0xA0 }, Alt = { 0x12, 0xA4 }, Enter = { 0x0D };
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);

    static Ui.TermView view;
    static readonly List<string> sent = new List<string>();
    static string board = "";

    static TermScreen New(int columns = 80, int rows = 24) { return new TermScreen(columns, rows) { Nonce = N }; }
    static void Feed(TermScreen s, string text) { byte[] b = Encoding.UTF8.GetBytes(text); s.Feed(b, b.Length); view.Wake(); }
    // A shell's prompt with the marks that say it waits there.
    static string Prompt(string folder = @"C:\folder") { return "\e]133;D;0;" + N + St + "\e]9;9;" + folder + St + "\e]133;A;" + N + St + "PS " + folder + "> \e]133;B;" + N + St; }
    // What the box handed on since this was asked last.
    static string Sent() { string s = string.Concat(sent); sent.Clear(); return s; }
    static void Rest(int ms = 120) { T.Until(ms, () => false); }
    // Something done while keys are held, for this program alone.
    static void Hold(int[] held, Action what)
    {
        var keys = new byte[256]; foreach (int k in held) keys[k] = 0x80; SetKeyboardState(keys);
        try { what(); } finally { SetKeyboardState(new byte[256]); }
    }
    // A key on the box, with the ones that are held. With Alt, and for F10, WPF names the key in another place of the event. Says whether the box took it.
    static bool Press(Key key, int[] held = null, bool up = false, bool repeat = false, bool system = false)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view), 0, key) { RoutedEvent = up ? Keyboard.KeyUpEvent : Keyboard.KeyDownEvent };
        if (repeat) typeof(KeyEventArgs).GetField("_isRepeat", F).SetValue(e, true);
        if (system || held != null && held.Contains(0x12)) typeof(KeyEventArgs).GetMethod("MarkSystem", F).Invoke(e, null);
        Hold(held ?? new int[0], () => view.RaiseEvent(e)); return e.Handled;
    }
    // What a key gives as text, and what it gives while Alt is held.
    sealed class WithAlt : TextComposition { public WithAlt(string text) : base(InputManager.Current, view, "") { SystemText = text; } }
    static bool Text(string text, bool alt = false)
    {
        var e = new TextCompositionEventArgs(Keyboard.PrimaryDevice, alt ? new WithAlt(text) : new TextComposition(InputManager.Current, view, text)) { RoutedEvent = TextCompositionManager.TextInputEvent };
        view.RaiseEvent(e); return e.Handled;
    }
    static void Mouse_(MouseButton which) { view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, which) { RoutedEvent = Mouse.MouseDownEvent }); }
    static void Wheel(int notches) { Turn(notches * 120); }
    static void Turn(int by) { view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, by) { RoutedEvent = Mouse.MouseWheelEvent }); }
    static void Choose(long line, int place, long toLine, int toPlace) { T.Call(view, "Choose", line, place, toLine, toPlace); }
    static string Spot(double x, double y) { var a = new object[] { new Point(x, y), 0L, 0 }; typeof(Ui.TermView).GetMethod("Spot", F).Invoke(view, a); return a[1] + "," + a[2]; }
    static int[] Colours(TermCell c, bool selected = false) { var a = new object[] { c, selected, 0, 0 }; typeof(Ui.TermView).GetMethod("Colours", F).Invoke(view, a); return new[] { (int)a[2], (int)a[3] }; }
    // A row of the box as it was copied from the screen, without the blanks at its end.
    static string Row(int row)
    {
        var b = new StringBuilder(); foreach (TermCell c in T.Get<TermCell[][]>(view, "cells")[row]) b.Append(c.Rune == 0 ? " " : char.ConvertFromUtf32(c.Rune));
        return b.ToString().TrimEnd();
    }
    // The colour in the middle of a cell, as the box draws it, without the screen.
    static int Pixel(System.Drawing.Bitmap b, double column, double row)
    {
        Vector off = VisualTreeHelper.GetOffset(view);
        double dots = T.Get<double>(view, "dots"), wide = T.Get<double>(view, "wide"), high = T.Get<double>(view, "high"), edge = T.Get<double>(view, "edge");
        return b.GetPixel((int)((off.X + edge + (column + .5) * wide) * dots), (int)((off.Y + edge + (row + .5) * high) * dots)).ToArgb() & 0xFFFFFF;
    }
    static System.Drawing.Bitmap Picture() { Rest(150); return Wpf.Picture(view, T.Get<double>(view, "dots")); }
    static int Light(int rgb) { return (rgb >> 16 & 255) + (rgb >> 8 & 255) + (rgb & 255); }
    // A picture of the window, only when TKSHOT is set. For it the window draws itself without the graphics card, from its start on: of what that draws,
    // nothing is there to take while the display sleeps.
    static readonly bool shots = Environment.GetEnvironmentVariable("TKSHOT") != null;
    static void Soft(Ui.Pane w) { if (shots) System.Windows.Interop.HwndSource.FromHwnd(w.Handle).CompositionTarget.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; }
    static void Shot(Ui.Pane w, string name) { if (!shots) return; Rest(400); Directory.CreateDirectory(T.P(T.W, "pics")); Wpf.Save(w, T.P(T.W, "pics", name + ".png")); }
    static bool Idle() { return !T.Get<DispatcherTimer>(view, "frames").IsEnabled && T.Get<int>(view, "awake") == 0; }

    static void Others(Window w, TermScreen screen, int columns, int rows)
    {
        // A screen full of characters that the font does not have.
        var any = new Random(7); int turns = 0, range = 600; bool done = false; var clock = new System.Diagnostics.Stopwatch(); Func<string> chinese = () => "\e[H" + string.Join("\r\n", Enumerable.Range(0, rows).Select(i => string.Concat(Enumerable.Range(0, columns / 2).Select(k => (char)any.Next(0x4e00, 0x4e00 + range)))));
        for (int i = 0; i < 3; i++) { Feed(screen, chinese()); Rest(150); } var spent = new List<double>(); long slowest = 0, held = 0;
        for (int i = 0; i < 12; i++) { Feed(screen, chinese()); clock.Restart(); T.Call(view, "Picture"); spent.Add(clock.Elapsed.TotalMilliseconds); }
        T.Check("a screen full of Chinese is drawn in no time when its characters were there before", spent.OrderBy(x => x).ElementAt(6) < 7, string.Join(" ", spent.Select(x => x.ToString("0.0"))) + " ms for " + rows + " x " + columns / 2);
        // The same characters once as Windows draws a text, and once as the box does.
        var kinds = new[] { new[] { 0x4e00, 0x9f00 }, new[] { 0x3041, 0x30ff }, new[] { 0xac00, 0xd7a0 }, new[] { 0x3001, 0x3020 }, new[] { 0xff01, 0xff60 }, new[] { 0x1f600, 0x1f640 }, new[] { 0x2190, 0x21ff }, new[] { 0x20000, 0x20100 } };
        var runes = Enumerable.Range(0, 640).Select(i => kinds[i % kinds.Length]).Select(k => any.Next(k[0], k[1])).ToList(); double base0 = T.Get<double>(view, "foot"), dots0 = T.Get<double>(view, "dots"); int single = 0, w1 = (int)(768 * dots0), h1 = (int)(480 * dots0);
        Func<bool, int[]> drawn = asText =>
        {
            var v = new DrawingVisual(); using (DrawingContext g = v.RenderOpen()) for (int i = 0; i < runes.Count; i++)
            {
                double x = i % 32 * 24, y = i / 32 * 24; object run = asText ? null : T.Call(view, "Other", runes[i]);
                if (run is GlyphRun r) { single++; g.DrawGlyphRun(Brushes.Black, new GlyphRun(r.GlyphTypeface, r.BidiLevel, false, r.FontRenderingEmSize, r.PixelsPerDip, r.GlyphIndices, new Point(x + r.BaselineOrigin.X, y + base0), r.AdvanceWidths, r.GlyphOffsets, null, null, null, null, null)); }
                else { var t = (FormattedText)T.Call(view, "Alone", runes[i], Brushes.Black); g.DrawText(t, new Point(x, y + base0 - t.Baseline)); }
            }
            var b = new System.Windows.Media.Imaging.RenderTargetBitmap(w1, h1, 96 * dots0, 96 * dots0, PixelFormats.Pbgra32); b.Render(v); var p = new int[w1 * h1]; b.CopyPixels(p, w1 * 4, 0); return p;
        };
        int[] asWindows = drawn(true), asBox = drawn(false); int unlike = Enumerable.Range(0, asBox.Length).Count(i => asBox[i] != asWindows[i]), inked = asBox.Count(p => p != 0);
        T.Check("        and each character that the font does not have looks as Windows itself draws it", unlike == 0 && single > 500 && inked > 20000, unlike + " points differ, " + single + " of 640 are one picture, " + inked + " points");
        range = 0x9f00 - 0x4e00; clock.Restart(); var feeder = new Thread(() => { while (clock.ElapsedMilliseconds < 1500) { var b = Encoding.UTF8.GetBytes(chinese()); screen.Feed(b, b.Length); view.Wake(); Thread.Sleep(1); } done = true; }) { IsBackground = true }; feeder.Start();
        while (!done) { long asked0 = clock.ElapsedMilliseconds; bool came = false; w.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => came = true)); T.Until(3000, () => came); long wait = clock.ElapsedMilliseconds - asked0; slowest = Math.Max(slowest, wait); if (wait >= 5) held += wait; turns++; } long all = clock.ElapsedMilliseconds;
        T.Check("        and a flood of ever new ones leaves half of the time for keys, the mouse and the bar", held < all * .72, held + " ms of " + all + " were its own, " + slowest + " at most, " + turns + " turns"); Feed(screen, "\e[H\e[J"); Rest();
    }

    public static void Run()
    {
        Func<string> board0 = Ui.TermView.Board; Action<string> keep0 = Ui.TermView.Keep; var copied = new List<string>();
        Ui.TermView.Board = () => { if (board == null) throw new ExternalException("held"); return board; }; Ui.TermView.Keep = copied.Add;
        Ui.Pane w = null;
        try { w = Checks(copied); }
        finally { Ui.TermView.Board = board0; Ui.TermView.Keep = keep0; SetKeyboardState(new byte[256]); Shell.Look(T.Theme); if (w != null) w.Close(); Rest(100); }
    }

    static Ui.Pane Checks(List<string> copied)
    {
        // ---- the keys, each as the bytes that a shell reads ----
        Key a = Key.A; ModifierKeys none = ModifierKeys.None, c = ModifierKeys.Control, s = ModifierKeys.Shift, m = ModifierKeys.Alt;
        var table = new (Key key, ModifierKeys held, bool app, string bytes)[]
        {
            (Key.Enter, none, false, "\r"), (Key.Back, none, false, "\x7f"), (Key.Tab, none, false, "\t"), (Key.Tab, s, false, "\e[Z"), (Key.Escape, none, false, "\e"),
            (Key.Up, none, false, "\e[A"), (Key.Down, none, false, "\e[B"), (Key.Right, none, false, "\e[C"), (Key.Left, none, false, "\e[D"), (Key.Home, none, false, "\e[H"), (Key.End, none, false, "\e[F"),
            (Key.Insert, none, false, "\e[2~"), (Key.Delete, none, false, "\e[3~"), (Key.PageUp, none, false, "\e[5~"), (Key.PageDown, none, false, "\e[6~"),
            (Key.F1, none, false, "\eOP"), (Key.F2, none, false, "\eOQ"), (Key.F3, none, false, "\eOR"), (Key.F4, none, false, "\eOS"), (Key.F5, none, false, "\e[15~"), (Key.F7, none, false, "\e[18~"),
            (Key.F8, none, false, "\e[19~"), (Key.F9, none, false, "\e[20~"), (Key.F10, none, false, "\e[21~"), (Key.F11, none, false, "\e[23~"), (Key.F12, none, false, "\e[24~"),
            (Key.Left, c, false, "\e[1;5D"), (Key.Right, c, false, "\e[1;5C"), (Key.Up, s, false, "\e[1;2A"), (Key.Left, m, false, "\e[1;3D"), (Key.Home, c | s, false, "\e[1;6H"), (Key.Delete, c, false, "\e[3;5~"),
            (Key.F5, s, false, "\e[15;2~"), (Key.F1, s, false, "\e[1;2P"), (Key.PageUp, c, false, "\e[5;5~"),
            (a, c, false, "\x01"), (Key.D, c, false, "\x04"), (Key.L, c, false, "\x0c"), (Key.Z, c, false, "\x1a"), (Key.C, c | s, false, "\x03"), (Key.Space, c, false, "\0"),
            (Key.Back, c, false, "\b"), (Key.Enter, c, false, "\n"), (Key.Enter, s, false, "\r"),
            (a, none, false, null), (a, s, false, null), (Key.Space, none, false, null), (Key.D1, none, false, null), (Key.OemPeriod, s, false, null), (Key.LeftShift, s, false, null), (Key.LeftCtrl, c, false, null),
        };
        var wrong = table.Where(k => Ui.TermView.Keys(k.key, k.held, k.app) != k.bytes).Select(k => k.held + "+" + k.key + " gives " + T.Show(Ui.TermView.Keys(k.key, k.held, k.app) ?? "nothing")).ToList();
        T.Check("each key is the bytes that a shell reads for it, and a letter or a sign is left to come as text", wrong.Count == 0, string.Join(", ", wrong));
        string arrows = string.Concat(new[] { Key.Up, Key.Down, Key.Right, Key.Left, Key.Home, Key.End }.Select(k => Ui.TermView.Keys(k, none, true)));
        T.Check("for a program that asked for it, the arrows, Home and End come in their other form, and with Ctrl as ever", arrows == "\eOA\eOB\eOC\eOD\eOH\eOF" && Ui.TermView.Keys(Key.Left, c, true) == "\e[1;5D" && Ui.TermView.Keys(Key.Delete, none, true) == "\e[3~", T.Show(arrows));
        T.Check("Alt is an escape character before the key, and a number in the sequence of an arrow", Ui.TermView.Keys(Key.Back, m, false) == "\e\x7f" && Ui.TermView.Keys(Key.Enter, m, false) == "\e\r" && Ui.TermView.Keys(Key.Up, m, false) == "\e[1;3A" && Ui.TermView.Keys(Key.Right, m | c, false) == "\e[1;7C");

        // ---- the box in a window ----
        TermScreen screen = New(); var sizes = new List<string>(); int selections = 0, refused = 0, cleaned = 0, askedCleaned = 0; var asked = new List<KeyValuePair<string, int>>(); var chosen = new List<string>();
        view = new Ui.TermView { Width = 660, HorizontalAlignment = HorizontalAlignment.Left, Screen = screen };
        view.Typed = x => sent.Add(x); view.Chosen = () => { selections++; chosen.Add(view.Selection); }; view.Refused = () => refused++; view.Cleaned = () => cleaned++; view.Several = (x, n, some) => { asked.Add(new KeyValuePair<string, int>(x, n)); if (some) askedCleaned++; };
        view.Sized = (x, y) => { sizes.Add(x + "x" + y); view.Screen.Resize(x, y); view.Wake(); };
        var w = new Ui.Pane { Title = "Terminal", Width = 760, Height = 420, ShowActivated = false, ShowInTaskbar = false, Content = new Border { Padding = new Thickness(12), Child = view } };
        w.Show(); Soft(w); var clock = System.Diagnostics.Stopwatch.StartNew(); T.Until(3000, () => sizes.Count > 0); Rest(300);
        double dots = T.Get<double>(view, "dots"), wide = T.Get<double>(view, "wide"), high = T.Get<double>(view, "high"), edge = T.Get<double>(view, "edge"), foot = T.Get<double>(view, "foot");
        string font = T.Get<GlyphTypeface[]>(view, "face")[0].FamilyNames.Values.First();
        Func<double, bool> whole = x => Math.Abs(x * dots - Math.Round(x * dots)) < .001;
        T.Check("80 columns fit the box at its usual width of 660", view.Columns >= 80 && view.Columns * wide + 2 * edge <= 660, view.Columns + " columns of " + wide + " in " + font + " at " + dots);
        T.Check("a cell is whole pixels of the screen wide and high, and so is where the letters stand in it", whole(wide) && whole(high) && whole(foot) && whole(edge) && high >= 13 && wide >= 6 && foot < high, wide + " x " + high + ", " + foot);
        T.Check("the font has one width for all: Cascadia Mono, or Consolas where that is not there", font == "Cascadia Mono" || font == "Consolas", font);
        T.Check("the size that fits is told once, a moment after the box has it", sizes.Count == 1 && sizes[0] == view.Columns + "x" + view.Rows && screen.Columns == view.Columns && screen.Rows == view.Rows, string.Join(" ", sizes));
        int rows0 = view.Rows; for (int i = 1; i <= 6; i++) { w.Height = 420 + i * 12; view.Width = 660 - i * 20; Rest(20); }
        bool early = sizes.Count == 1; Rest(400);
        T.Check("while the size changes nothing is told, and after it the new one once", early && sizes.Count == 2 && sizes[1] == view.Columns + "x" + view.Rows && view.Rows > rows0 && view.Columns < 80, string.Join(" ", sizes));
        double spare = (view.ActualHeight - 2 * edge) % high; w.Height += spare < high / 2 ? 3 : -3; Rest(400);
        T.Check("a size in which the same cells fit is not told again", sizes.Count == 2 && sizes[1] == view.Columns + "x" + view.Rows, string.Join(" ", sizes));
        view.Width = 660; w.Height = 420; Rest(400); int columns = view.Columns, rows = view.Rows;

        // ---- keys ----
        Sent(); bool took = Press(Key.Up); string up1 = Sent(); Feed(screen, "\e[?1h"); Press(Key.Up); Press(Key.Home); string up2 = Sent(); Feed(screen, "\e[?1l"); Press(Key.Up); string up3 = Sent();
        T.Check("an arrow goes to the shell, in the form that the program on the screen asked for last", took && up1 == "\e[A" && up2 == "\eOA\eOH" && up3 == "\e[A", T.Show(up1 + " " + up2 + " " + up3));
        bool tab = Press(Key.Tab), esc = Press(Key.Escape); string te = Sent(); Rest(50);
        T.Check("Tab and Esc go to the shell too: the keyboard stays in the box, and the window stays open", tab && esc && te == "\t\e" && w.IsVisible, T.Show(te));
        bool f6 = Press(Key.F6), f6s = Press(Key.F6, Shift), f4 = Press(Key.F4, Alt), gr = Press(Key.Q, Ctrl.Concat(Alt).ToArray()), letter = Press(Key.Q), bare = Press(Key.LeftShift, Shift);
        T.Check("F6 and Alt+F4 are left to the window, and so is a key that comes as text: the box takes none of them and sends nothing", !f6 && !f6s && !f4 && !gr && !letter && !bare && Sent() == "");
        bool give = Press(Key.Enter, Ctrl.Concat(Shift).ToArray()), giveUp = Press(Key.Enter, Ctrl.Concat(Shift).ToArray(), repeat: true); T.Check("Ctrl+Shift+Enter is left to the window too, which asks the bot with it: the shell gets no Enter", !give && !giveUp && Sent() == ""); Press(Key.Enter, up: true);
        Press(Key.Back); Press(Key.D, Ctrl); Press(Key.Left, Ctrl); Press(Key.Left, Alt); Press(Key.Back, Alt); Press(Key.F10, system: true); Press(Key.Tab, Shift); Press(Key.Space, Ctrl); string keys = Sent();
        T.Check("Backspace is 7F, and the keys with Ctrl, Alt and Shift arrive as the table says", keys == "\x7f\x04\e[1;5D\e[1;3D\e\x7f\e[21~\e[Z\0", T.Show(keys));
        bool t1 = Text("a"), t2 = Text("λ"), t3 = Text("日本"); string typed = Sent();
        T.Check("what is typed goes as text, in any script", t1 && t2 && t3 && typed == "aλ日本", typed);
        bool t4 = Text("\r"), t5 = Text("\e"), t6 = Text("a\nb"), t7 = Text("\b"), t8 = Text(""); string none2 = Sent();
        T.Check("        but never a control character: those come from the keys alone", !t4 && !t5 && !t6 && !t7 && !t8 && none2 == "", T.Show(none2));
        bool t9 = Text("b", true), t10 = Text(" ", true); string alted = Sent();
        T.Check("a letter with Alt is an escape character and the letter, and Alt+Space is left to the window", t9 && !t10 && alted == "\eb", T.Show(alted));

        // ---- Enter ----
        Press(Key.Enter); string e1 = Sent(); bool e2 = Press(Key.Enter, repeat: true); Press(Key.Enter, repeat: true); string e3 = Sent(); Press(Key.Enter, up: true); Press(Key.Enter, Ctrl); Press(Key.Enter, Alt); string e4 = Sent(); Press(Key.Enter, up: true);
        T.Check("Enter is a CR, with Ctrl a LF, with Alt an escape character and a CR", e1 == "\r" && e4 == "\n\e\r", T.Show(e1 + " " + e4));
        T.Check("an Enter that only repeats because the key is held is none", e2 && e3 == "", T.Show(e3));
        bool notYet = view.Put("dir"); Feed(screen, Prompt());
        T.Check("nothing is put before the shell waits at a prompt of its own", !notYet && Sent() == "" && screen.Empty);
        bool put = false; Hold(Enter, () => put = view.Put("dir \u202e/s\r\n\e[31m\u200b C:\\folder\x07\t-Force")); string line = Sent();
        T.Check("Put types the line as it was cleaned, and nothing else: no line end, no control character, nothing unseen", put && line == "dir /s[31m C:\\folder -Force", T.Show(line));
        T.Check("        and gives the box the keyboard", view.IsFocused && FocusManager.GetFocusedElement(w) == view);
        Press(Key.Enter, repeat: true); Press(Key.Enter); Press(Key.Enter, repeat: true); Press(Key.Enter, Ctrl); Press(Key.M, Ctrl); Press(Key.J, Ctrl); string held1 = Sent(); Rest(650); Press(Key.Enter, repeat: true); Press(Key.Enter); string held2 = Sent();
        T.Check("the Enter that is held when a line is put adds no CR, however long it is held", held1 == "" && held2 == "", T.Show(held1 + held2));
        Press(Key.Enter, up: true); Press(Key.Enter); string soon = Sent(); Press(Key.Enter, up: true); Rest(100); Press(Key.Enter); soon += Sent();
        T.Check("        and none right after it was let go", soon == "", T.Show(soon));
        Press(Key.Enter, up: true); Rest(560); Press(Key.Enter); string late = Sent(); Press(Key.Enter, up: true); Press(Key.Enter); late += Sent(); Press(Key.Enter, up: true);
        T.Check("        half a second after it was let go, Enter counts again, and from then on at once", late == "\r\r", T.Show(late));
        view.Put("whoami"); Sent(); Press(Key.A, Ctrl); Text("x"); Press(Key.Back); string between = Sent(); Press(Key.Enter); string quick = Sent(); Press(Key.Enter, up: true); Rest(560); Press(Key.Enter); string slow = Sent(); Press(Key.Enter, up: true);
        T.Check("after a line was put with the mouse, the other keys count at once, and an Enter within half a second does not", between == "\x01x\x7f" && quick == "" && slow == "\r", T.Show(between + " " + quick + " " + slow));
        view.Put("whoami"); Sent(); Rest(560); Press(Key.Enter); string read = Sent(); Press(Key.Enter, up: true);
        T.Check("        and one after half a second does", read == "\r", T.Show(read));
        Feed(screen, "abc"); bool full = view.Put("dir"); Feed(screen, "\b\b\b\e[K"); bool again = screen.Empty && view.Put("dir"); Sent(); Rest(560);
        Feed(screen, "\r\nrunning"); bool busy = view.Put("dir"); Feed(screen, "\r\n" + Prompt() + "\e[?1049h"); bool away = view.Put("dir"); Feed(screen, "\e[?1049l"); bool blank = view.Put(" \u200b\r\n");
        T.Check("nothing is put where something is typed already, while a program runs, on the other screen, or of a line without a letter", !full && again && !busy && !away && !blank && Sent() == "");
        var plain = new TermScreen(80, 24); view.Screen = plain; Feed(plain, "C:\\folder>"); bool unmarked = view.Put("dir");
        T.Check("        or at a prompt that only looks like one", !unmarked && Sent() == "");

        // ---- paste ----
        view.Screen = screen = New(columns, rows); Feed(screen, Prompt());
        board = "a\eb\ac\td\x7f\u009b"; cleaned = 0; bool v = Press(Key.V, Ctrl); string p1 = Sent(); Press(Key.Insert, Shift); string p2 = Sent(); Mouse_(MouseButton.Right); string p3 = Sent();
        T.Check("Ctrl+V, Shift+Insert and the right mouse button paste, without the control characters, and the window is told that there were some", v && p1 == "abc d" && p2 == p1 && p3 == p1 && cleaned == 3, T.Show(p1 + " " + p2 + " " + p3) + " " + cleaned);
        cleaned = 0; board = "del report\t\r\n"; Press(Key.V, Ctrl); string p4a = Sent(); board = "\techo\u00a0one\n\t\necho two"; Press(Key.V, Ctrl); view.Paste(asked.Last().Key); string p4b = Sent(); asked.Clear();
        T.Check("        a tab is a space: as a key it would complete a name, and the line that runs would be another one", p4a == "del report " && p4b == " echo one\r \recho two" && cleaned == 0 && askedCleaned == 0, T.Show(p4a + "|" + p4b) + " " + cleaned);
        board = "pay\u202exe.txt a\u200bb x\u0338y"; Press(Key.V, Ctrl); string p4c = Sent(); int told1 = cleaned; board = "one\ntw\u200bo"; Press(Key.V, Ctrl); string p4d = Sent(), both = asked.Last().Key; asked.Clear();
        T.Check("        what the terminal does not show is taken out as well, and the window is told, also with several lines", p4c == "payxe.txt ab xy" && told1 == 1 && p4d == "" && both == "one\rtwo" && askedCleaned == 1, T.Show(p4c + " " + both) + " " + told1 + " " + askedCleaned);
        board = "dir /b\r\n"; Press(Key.V, Ctrl); string p4 = Sent();
        T.Check("one line is pasted without its end, so it is not run by that, and nothing is asked", p4 == "dir /b" && asked.Count == 0, T.Show(p4));
        board = "dir /b\r\n  \t"; Press(Key.V, Ctrl); string p4e = Sent(); int asked1 = asked.Count; asked.Clear(); board = "one\r\ntwo \r\n    "; Press(Key.V, Ctrl); string toldEnd = asked.Count == 1 ? asked[0].Value + " " + asked[0].Key : ""; asked.Clear();
        T.Check("        the blanks of the next line behind that end are no line, also not behind several: those are told with the end of the last one", p4e == "dir /b" && asked1 == 0 && Sent() == "" && toldEnd == "2 one\rtwo \r", T.Show(p4e + "|" + toldEnd) + " " + asked1);
        board = "one\r\ntwo\nthree\r"; Press(Key.V, Ctrl); string p5 = Sent(); bool once = asked.Count == 1 && asked[0].Key == "one\rtwo\rthree\r" && asked[0].Value == 3; Mouse_(MouseButton.Right); Press(Key.Insert, Shift); string p6 = Sent();
        T.Check("several lines are not sent: the window is told them and how many they are, to ask first", p5 == "" && p6 == "" && once && asked.Count == 3, T.Show(p5 + p6) + " " + asked.Count + (asked.Count > 0 ? " " + T.Show(asked[0].Key) + " " + asked[0].Value : ""));
        view.Paste(asked[0].Key); string p7 = Sent();
        T.Check("        and after a yes they go as they are, each with its Enter", p7 == "one\rtwo\rthree\r", T.Show(p7));
        board = "\r\ndir"; asked.Clear(); Press(Key.V, Ctrl);
        T.Check("        a line with an empty one before it is several lines too", Sent() == "" && asked.Count == 1 && asked[0].Value == 2);
        Feed(screen, "\e[?2004h"); board = "x\e[201~y"; Press(Key.V, Ctrl); string p8 = Sent(); view.Paste("one\ntwo"); string p9 = Sent(); Feed(screen, "\e[?2004l"); Press(Key.V, Ctrl); string p10 = Sent();
        T.Check("for a program that asked for it a paste stands in brackets, which nothing in it can close", p8 == "\e[200~x[201~y\e[201~" && p9 == "\e[200~one\rtwo\e[201~" && p10 == "x[201~y", T.Show(p8 + " " + p9 + " " + p10));
        board = new string('x', Ui.TermView.MostPaste + 1); Press(Key.V, Ctrl); int r1 = refused; view.Paste(board); int r2 = refused; board = new string('x', Ui.TermView.MostPaste); Press(Key.V, Ctrl); int most = Sent().Length;
        T.Check("a paste of more than 20,000 characters is refused, and said to be", r1 == 1 && r2 == 2 && most == Ui.TermView.MostPaste && refused == 2, r1 + " " + r2 + " " + most);
        board = null; bool heldBoard = Press(Key.V, Ctrl); board = ""; Press(Key.V, Ctrl);
        T.Check("a clipboard that another program holds, or an empty one, gives nothing", heldBoard && Sent() == "");

        // ---- selection ----
        view.Screen = screen = New(columns, rows); selections = 0; Feed(screen, "first line\r\nsecond line\r\nthird one\r\n" + new string('w', columns + 5) + "\r\n日本語 Γειά\r\n"); Rest();
        T.Check("the box shows what the screen has", Row(0) == "first line" && Row(2) == "third one" && Row(5) == "日本語 Γειά".Replace("日", "日 ").Replace("本", "本 ").Replace("語", "語 ") && screen.Dirty == false, Row(0) + "|" + Row(5));
        string s0 = view.Selection; Choose(0, 6, 2, 5); string s1 = view.Selection; int n1 = selections; Choose(2, 5, 0, 6); string s2 = view.Selection;
        T.Check("a selection over several lines is their text, each line with its end, in whichever direction it was made", s0 == "" && s1 == "line\r\nsecond line\r\nthird" && s2 == s1 && n1 == 1 && selections == 2, T.Show(s1));
        Choose(3, 0, 4, 5); string s3 = view.Selection; Choose(5, 0, 5, 8); string s4 = view.Selection;
        T.Check("a line that only went on in the next row is one line, and a character of two cells is one character", s3 == new string('w', columns + 5) && s4 == "日本語 Γ", T.Show(s3.Length + " " + s4));
        string at1 = Spot(edge + 6.4 * wide, edge + 2.5 * high), at2 = Spot(edge + 6.6 * wide, edge + 2.5 * high), at3 = Spot(-50, -50), at4 = Spot(9000, 9000);
        T.Check("the mouse selects from the gap between two cells that is nearest to it, and no further than the screen", at1 == "2,6" && at2 == "2,7" && at3 == "0,0" && at4 == (rows - 1) + "," + columns, at1 + " " + at2 + " " + at3 + " " + at4);
        Choose(0, 0, 0, 5); Sent(); bool cc = Press(Key.C, Ctrl); string c1 = Sent(), had = string.Join("|", copied), left = view.Selection; Press(Key.C, Ctrl); string c2 = Sent();
        T.Check("Ctrl+C copies a selection and sends nothing; without one it is the byte 03 for the shell", cc && c1 == "" && had == "first" && left == "" && c2 == "\x03" && copied.Count == 1, T.Show(c1 + " " + had + " " + c2));
        copied.Clear(); bool none0 = Press(Key.Insert, Ctrl); string ci = Sent(); Choose(1, 0, 1, 6); bool ins = Press(Key.Insert, Ctrl); string ci2 = Sent(), had2 = string.Join("|", copied);
        T.Check("        Ctrl+Insert copies a selection too, and never reaches the shell", none0 && ci == "" && ins && ci2 == "" && had2 == "second" && view.Selection == "", T.Show(ci + ci2) + " " + had2); copied.Clear(); copied.Add("first");
        Choose(1, 0, 1, 6); int n2 = selections; Text("x"); bool gone = view.Selection == "" && selections == n2 + 1; Choose(1, 0, 1, 6); chosen.Clear(); Mouse_(MouseButton.Left); view.ReleaseMouseCapture(); bool click = chosen.Count > 0 && chosen[0] == ""; Choose(0, 0, 0, 0);
        T.Check("typing ends a selection, and so does a click", gone && Sent() == "x" && click, chosen.Count);
        Mouse_(MouseButton.Left); bool drags = view.IsMouseCaptured; Choose(1, 0, 1, 6); Press(Key.C, Ctrl); bool ends = !view.IsMouseCaptured; Mouse_(MouseButton.Left); drags &= view.IsMouseCaptured; Text("y"); ends &= !view.IsMouseCaptured; Sent(); view.ReleaseMouseCapture(); copied.Clear();
        T.Check("        a key ends the drag too: else the next move of the mouse would select from the first line on", drags && ends, drags + " " + ends);

        // ---- the lines above ----
        view.Screen = screen = New(columns, rows); Feed(screen, string.Concat(Enumerable.Range(1, 200).Select(i => "line " + i + "\r\n"))); Rest();
        int kept = screen.Kept; string last = Row(rows - 2); Press(Key.PageUp, Shift); int b1 = T.Get<int>(view, "back"); string r0 = Row(0), want0 = "line " + (200 - 2 * (rows - 1) + 1);
        T.Check("Shift+PgUp shows the page above, and sends nothing", last == "line 200" && b1 == rows - 1 && r0 == want0 && Sent() == "", last + " " + b1 + " " + r0 + " for " + want0);
        Wheel(1); int b2 = T.Get<int>(view, "back"); Wheel(-2); int b3 = T.Get<int>(view, "back");
        for (int i = 0; i < 9; i++) Turn(15); int small = T.Get<int>(view, "back"); for (int i = 0; i < 9; i++) Turn(-15); T.Check("        also when it comes in small parts, as from a touchpad", small == b3 + 3 && T.Get<int>(view, "back") == b3, small + " " + T.Get<int>(view, "back"));
        T.Check("the wheel goes three lines for a notch", b2 == b1 + 3 && b3 == b1 - 3 && Row(0) == "line " + (200 - 2 * (rows - 1) + 4), b2 + " " + b3 + " " + Row(0));
        Choose(screen.Top - b3 + 1, 0, screen.Top - b3 + 2, 4); string sel = view.Selection, top0 = Row(0); Feed(screen, "more 1\r\nmore 2\r\nmore 3\r\n"); Rest();
        T.Check("what comes meanwhile goes on below: the lines above stay where they are, and the selection is theirs", Row(0) == top0 && T.Get<int>(view, "back") == b3 + 3 && view.Selection == sel && sel.StartsWith("line ") && sel.EndsWith("\r\nline"), Row(0) + " " + T.Show(view.Selection));
        Press(Key.PageUp, Shift, repeat: true); for (int i = 0; i < 30; i++) Wheel(5); int b4 = T.Get<int>(view, "back"); string first = Row(0);
        T.Check("no further up than the first line that is kept", b4 == screen.Kept && first == "line 1", b4 + " of " + screen.Kept + " " + first);
        Press(Key.PageDown, Shift); int b5 = T.Get<int>(view, "back"); Text("d"); int b6 = T.Get<int>(view, "back"); Rest();
        T.Check("Shift+PgDn goes down a page, and a key for the shell shows the end again", b5 == b4 - (rows - 1) && b6 == 0 && Sent() == "d" && Row(rows - 2) == "more 3", b5 + " " + b6 + " " + Row(rows - 2));
        Wheel(2); Feed(screen, "\e[?1049h\e[Hfull screen"); Rest(); int b7 = T.Get<int>(view, "back"); Wheel(3); Press(Key.PageUp, Shift); int b8 = T.Get<int>(view, "back"); string other = Row(0); Feed(screen, "\e[?1049l"); Rest();
        T.Check("the other screen, of a program that fills it, has no lines above", b7 == 0 && b8 == 0 && other == "full screen" && Row(rows - 2) == "more 3", b7 + " " + b8 + " " + other);

        // ---- drawing ----
        Rest(200); bool idle = Idle(); int d0 = view.Drawn; Rest(300); bool still = view.Drawn == d0;
        T.Check("with nothing new on the screen the box draws nothing and its clock stands", idle && still && !screen.Dirty, view.Drawn - d0);
        Feed(screen, "x"); Rest(200); int d1 = view.Drawn - d0;
        T.Check("one character more: one row is drawn anew, and the clock stands again", d1 == 1 && Idle() && !screen.Dirty, d1);
        Feed(screen, "\r\n"); Rest(200); int d2 = view.Drawn - d0 - d1;
        T.Check("when the lines move up, all rows are", d2 == rows, d2);
        d0 = view.Drawn; int frames0 = 0; clock.Restart(); bool done = false;
        var feeder = new Thread(() => { var b = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 40).Select(i => "a flood of lines, number " + i + "\r\n"))); for (int i = 0; i < 400 && clock.ElapsedMilliseconds < 1500; i++) { screen.Feed(b, b.Length); view.Wake(); Thread.Sleep(2); } done = true; }) { IsBackground = true };
        feeder.Start(); T.Until(4000, () => done); long took2 = clock.ElapsedMilliseconds; frames0 = (view.Drawn - d0) / rows; Rest(300);
        T.Check("fed from another thread without a pause, the box draws no more than every 33 ms, and what came last is on it in the end", frames0 >= 5 && frames0 <= took2 / 33 + 3 && Row(rows - 2) == "a flood of lines, number 39" && Idle() && !screen.Dirty, frames0 + " frames in " + took2 + " ms");
        var hidden = (Border)w.Content; hidden.Visibility = Visibility.Collapsed; Rest(100); d0 = view.Drawn; Feed(screen, "unseen\r\n"); Rest(200); bool dark0 = view.Drawn == d0 && Idle(); hidden.Visibility = Visibility.Visible; Rest(300);
        T.Check("a box that is not shown draws nothing, and has it all when it is shown again", dark0 && Row(rows - 2) == "unseen" && !screen.Dirty && Idle(), view.Drawn - d0);

        // When Windows changes its theme, WPF takes the content out of every window and puts it back in, also in the middle of a flood.
        int stood = 0, ran = 0; for (int i = 0; i < 12; i++)
        {
            Feed(screen, "before " + i + "\r\n"); if (i % 3 > 0) T.Until(500, () => !Idle()); if (!Idle()) ran++;
            w.Content = null; if (i % 2 == 0) Rest(5); Feed(screen, "out " + i + "\r\n"); w.Content = hidden; Rest(120); Feed(screen, "in " + i + "\r\n"); Rest(120); if (Row(rows - 2) != "in " + i || screen.Dirty) stood++;
        }
        T.Check("a box that is taken out of its window and put back in, as with a new theme of Windows, goes on drawing", stood == 0 && ran >= 6 && Idle(), stood + " of 12 stood still, " + ran + " were taken out while the clock ran");

        Others(w, screen, columns, rows);

        // ---- colours ----
        view.Screen = screen = New(columns, rows);
        Feed(screen, "\e[41m  \e[m \e[48;5;196m  \e[m \e[48;2;10;200;30m  \e[m \e[7m  \e[m \e[101m  \e[m \e[31mMMMM\e[m MMMM \e[?25l");
        var seen = new Dictionary<string, int[]>();
        foreach (string theme in new[] { "light", "dark" })
        {
            Shell.Look(theme); Rest(250);
            using (var b = Picture()) seen[theme] = new[] { Pixel(b, 60, 3), Pixel(b, .5, 0), Pixel(b, 3.5, 0), Pixel(b, 6.5, 0), Pixel(b, 9.5, 0), Pixel(b, 12.5, 0), Enumerable.Range(0, 40).Count(i => Pixel(b, 15 + i / 10.0, (i % 10) / 10.0 - .5 + .05) != Pixel(b, 60, 3)), Enumerable.Range(0, 40).Count(i => Pixel(b, 20 + i / 10.0, (i % 10) / 10.0 - .5 + .05) != Pixel(b, 60, 3)) };
        }
        int[] li = seen["light"], da = seen["dark"]; int[] lt = T.Get<int[]>(view, "Light"), dt = T.Get<int[]>(view, "Dark");
        T.Check("the box has its own ground in each theme, light in the light one and dark in the dark one", li[0] == lt[16] && da[0] == dt[16] && Light(li[0]) > 600 && Light(da[0]) < 150, li[0].ToString("X6") + " " + da[0].ToString("X6"));
        T.Check("a colour with a name is the theme's: the two lists differ, and each is drawn as its list has it", li[1] == lt[1] && da[1] == dt[1] && li[1] != da[1] && li[5] == lt[9] && da[5] == dt[9] && !lt.SequenceEqual(dt) && lt.Length == 19 && dt.Length == 19, li[1].ToString("X6") + " " + da[1].ToString("X6"));
        T.Check("one of the 256, and one that a program mixed itself, are the same in both", li[2] == 0xFF0000 && da[2] == 0xFF0000 && li[3] == 0x0AC81E && da[3] == 0x0AC81E, li[2].ToString("X6") + " " + li[3].ToString("X6"));
        T.Check("colours that are turned over put the writing's colour behind", li[4] == lt[17] && da[4] == dt[17], li[4].ToString("X6") + " " + da[4].ToString("X6"));
        T.Check("letters are drawn, in a colour and in the usual one", li[6] > 5 && da[6] > 5 && li[7] > 5 && da[7] > 5, li[6] + " " + da[6] + " " + li[7] + " " + da[7]);
        var names = Enumerable.Range(0, 17).ToArray(); Func<int[], int> near = t => { Set(view, t); return names.SelectMany(f => names.Where(k => k != f).SelectMany(k => new[] { Colours(new TermCell { Rune = 'M', Fore = f, Back = k }), Colours(new TermCell { Rune = 'M', Fore = f, Back = k, Look = TermScreen.Inverse }) })).Count(p => Contrast(p[0], p[1]) < 3); };
        int nearLight = near(lt), nearDark = near(dt); Set(view, lt); int[] same = Colours(new TermCell { Rune = 'M', Fore = 5, Back = 5 }), mixed = Colours(new TermCell { Rune = 'M', Fore = TermScreen.Own + 0x101010, Back = TermScreen.Own + 0x121212 }), usual = Colours(new TermCell { Rune = 'M' }), picked = Colours(new TermCell { Rune = 'M', Fore = 13 }, true);
        T.Check("no two colours with a name are too alike to read on each other, or on the box's ground, in either theme", nearLight == 0 && nearDark == 0, nearLight + " " + nearDark);
        T.Check("        but the same colour twice stays so, and colours that a program mixed are its own", same[0] == same[1] && mixed[0] == 0x101010 && mixed[1] == 0x121212 && usual[0] == lt[17] && usual[1] == lt[16] && picked[1] == lt[18] && Contrast(picked[0], picked[1]) >= 3, same[0].ToString("X6") + " " + mixed[0].ToString("X6") + " " + picked[0].ToString("X6"));
        Set(view, Shell.Dark ? dt : lt);
        foreach (int[] t in new[] { lt, dt }) { var dim = Enumerable.Range(1, 15).Where(i => Contrast(t[i], t[16]) < 3).ToList(); T.Check("as the " + (t == lt ? "light" : "dark") + " list has them, every colour with a name but black can be read on the ground, and the usual writing well", dim.Count == 0 && Contrast(t[17], t[16]) > 10 && Contrast(t[18], t[16]) > 1.2, string.Join(" ", dim)); }

        // ---- a picture, for the eye ----
        Shell.Look(T.Theme); view.Screen = screen = New(columns, rows);
        Feed(screen, Prompt() + "\e[93mGet-ChildItem\e[m \e[90m-Path\e[m \e[36m'C:\\folder'\e[m \e[90m|\e[m \e[93mWhere-Object\e[m \e[92m$_\e[m\e[90m.\e[mLength \e[90m-gt\e[m \e[97m100\e[m\r\n");
        Feed(screen, "\e[38;5;9mGet-Item : Cannot find path 'C:\\folder\\none' because it does not exist.\e[m\r\n");
        Feed(screen, "plain \e[1mbold\e[22m \e[4munderlined\e[24m \e[7mturned\e[27m \e[1;4;32mall of it\e[m Γειά σου κόσμε ├──┤ │ └─┘ 日本語 ✓ → €\r\n");
        Feed(screen, string.Concat(Enumerable.Range(0, 8).Select(i => "\e[" + (30 + i) + "m colour" + i)) + "\e[m\r\n" + string.Concat(Enumerable.Range(0, 8).Select(i => "\e[" + (90 + i) + "m bright" + i)) + "\e[m\r\n");
        Feed(screen, string.Concat(Enumerable.Range(0, 8).Select(i => "\e[" + (40 + i) + "m  " + i + "  ")) + string.Concat(Enumerable.Range(0, 8).Select(i => "\e[" + (100 + i) + "m  " + i + "  ")) + "\e[m\r\n");
        Feed(screen, "\e[93;46m Progress [oooooo    ] \e[m \e[37;40m white on black \e[m \e[30;47m black on white \e[m \e[97;44m bright on blue \e[m\r\n");
        Feed(screen, string.Concat(Enumerable.Range(0, 72).Select(i => "\e[48;5;" + (16 + i * 3) + "m ")) + "\e[m\r\n" + string.Concat(Enumerable.Range(0, 72).Select(i => "\e[48;2;" + (i * 3) + ";" + (255 - i * 3) + ";160m ")) + "\e[m\r\n");
        Feed(screen, "iiiiiiiiiiWWWWWWWWWWiiiiiiiiiiWWWWWWWWWWiiiiiiiiiiWWWWWWWWWWiiiiiiiiiiWWWWWWWWWW\r\n01234567890123456789012345678901234567890123456789012345678901234567890123456789\r\n");
        Feed(screen, "\e(0lqqqqqqqqwqqqqqqqqk\r\nx\e(B a text \e(0x\e(B and one\e(0x\r\nmqqqqqqqqvqqqqqqqqj\e(B\r\n" + Prompt() + "echo hello"); Rest(200);
        Choose(screen.Top + 9, 10, screen.Top + 10, 30); view.Focus(); Rest(200); Shot(w, "view-" + T.Theme);
        string all = string.Join("\n", Enumerable.Range(0, rows).Select(Row));
        T.Check("a screen with all of it is on the box as the screen has it", Row(2).Contains("Γειά σου κόσμε ├──┤ │ └─┘") && Row(11).StartsWith("┌────────┬────────┐") && all.Contains("echo hello") && !screen.Dirty && view.Selection.Length == 100 + 2, Row(2));
        Choose(0, 0, 0, 0);

        // ---- beside something else ----
        var tall = new StackPanel(); for (int i = 0; i < 30; i++) tall.Children.Add(new TextBlock { Text = "a line of a tall thing, number " + i });
        var flat = new Ui.Flat { Child = tall }; flat.Measure(new Size(300, double.PositiveInfinity)); Size asks = flat.DesiredSize; flat.Measure(new Size(300, 50)); Size asks2 = flat.DesiredSize;
        T.Check("Flat asks for no height, whatever is in it, and for the width of that", asks.Height == 0 && asks2.Height == 0 && asks.Width > 100 && asks.Width == tall.DesiredSize.Width, asks.ToString());
        var termB = new Ui.TermView { Screen = New() }; var label = new TextBlock { Text = "Windows PowerShell" }; var dock = new DockPanel(); DockPanel.SetDock(label, Dock.Top); dock.Children.Add(label); dock.Children.Add(termB);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        var leftSide = new Border { Height = 230 }; var right = new Ui.Flat { Child = dock }; Grid.SetColumn(right, 1); grid.Children.Add(leftSide); grid.Children.Add(right);
        var w2 = new Ui.Pane { Title = "Flat", Width = 640, SizeToContent = SizeToContent.Height, ShowActivated = false, ShowInTaskbar = false, Content = grid };
        w2.Show(); Soft(w2); Rest(300); double h1 = w2.ActualHeight, hr = right.ActualHeight, hl = label.ActualHeight, ht = termB.ActualHeight; int passes = 0; EventHandler count = (x, y) => passes++; w2.LayoutUpdated += count; Rest(300); w2.LayoutUpdated -= count;
        T.Check("beside something else it is as high as that, and what is in it shares the height: the window is no higher for it", hr == 230 && hl > 10 && Math.Abs(hl + ht - 230) < .01 && passes == 0, hr + " = " + hl + " + " + ht + ", " + passes + " more passes");
        Shot(w2, "flat-" + T.Theme); leftSide.Height = 330; Rest(300); double h2 = w2.ActualHeight; bool grew = right.ActualHeight == 330 && Math.Abs(label.ActualHeight + termB.ActualHeight - 330) < .01; leftSide.Height = 150; Rest(300);
        T.Check("        and it follows when that grows or shrinks", grew && Math.Abs(h2 - h1 - 100) < 1 && right.ActualHeight == 150 && Math.Abs(label.ActualHeight + termB.ActualHeight - 150) < .01 && Math.Abs(w2.ActualHeight - h1 + 80) < 1, h1 + " " + h2 + " " + w2.ActualHeight);
        w2.Close();
        return w;
    }

    static void Set(Ui.TermView v, int[] table) { T.Set(v, "table", table); }
    // How far two colours are apart for the eye, worked out here once more: from 1 to 21.
    static double Contrast(int a, int b)
    {
        Func<int, double> l = c => .2126 * Math.Pow((c >> 16 & 255) / 255.0, 2.2) + .7152 * Math.Pow((c >> 8 & 255) / 255.0, 2.2) + .0722 * Math.Pow((c & 255) / 255.0, 2.2);
        return (Math.Max(l(a), l(b)) + .05) / (Math.Min(l(a), l(b)) + .05);
    }
}
