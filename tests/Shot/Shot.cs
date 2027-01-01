using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection; using System.Text;
using System.Windows; using System.Windows.Controls; using System.Windows.Input; using System.Windows.Media; using System.Windows.Media.Imaging;
using Point = System.Drawing.Point; using Rectangle = System.Drawing.Rectangle;
// Screenshots, on a screen of the test's own: two monitors of which one lies left of zero and has twice the scale, showing a
// pattern that says of every pixel where it is. No key is taken, and the clipboard is the test's. test <folder>
static class T
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static int bad;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null || "".Equals(seen) ? "" : "  [" + seen.ToString().Replace("\n", " ") + "]")); }
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static void Pump(int ms)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    // What the test's screen shows at a pixel: blue, green, red.
    static int Blue(int x, int y) { return x & 255; } static int Green(int x, int y) { return y & 255; } static int Red(int x, int y) { return (x * 7 + y * 13) & 255; }
    static BitmapSource Screen(Rectangle a)
    {
        var all = new byte[a.Width * 4 * a.Height];
        for (int y = 0; y < a.Height; y++) for (int x = 0; x < a.Width; x++) { int at = (y * a.Width + x) * 4, X = a.X + x, Y = a.Y + y; all[at] = (byte)Blue(X, Y); all[at + 1] = (byte)Green(X, Y); all[at + 2] = (byte)Red(X, Y); }
        BitmapSource b = BitmapSource.Create(a.Width, a.Height, 96, 96, PixelFormats.Bgr32, null, all, a.Width * 4); b.Freeze(); return b;
    }
    static byte[] Pixels(BitmapSource b) { var c = b.Format == PixelFormats.Bgr32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); var all = new byte[c.PixelWidth * 4 * c.PixelHeight]; c.CopyPixels(all, c.PixelWidth * 4, 0); return all; }
    // How many pixels of a picture of that part are not what the screen showed there. but: those in it are not counted.
    static int Other(BitmapSource b, Rectangle of, Rectangle? but = null)
    {
        byte[] p = Pixels(b); int n = 0;
        for (int y = 0; y < of.Height; y++) for (int x = 0; x < of.Width; x++)
        {
            int at = (y * of.Width + x) * 4, X = of.X + x, Y = of.Y + y;
            if (but != null && but.Value.Contains(X, Y)) continue;
            if (p[at] != Blue(X, Y) || p[at + 1] != Green(X, Y) || p[at + 2] != Red(X, Y)) n++;
        }
        return n;
    }
    static Color At(BitmapSource b, int x, int y) { byte[] p = Pixels(b); int at = (y * b.PixelWidth + x) * 4; return Color.FromRgb(p[at + 2], p[at + 1], p[at]); }
    static void Drag(Shot s, int x1, int y1, int x2, int y2) { s.Down(new Point(x1, y1)); s.Move(new Point((x1 + x2) / 2, (y1 + y2) / 2)); s.Move(new Point(x2, y2)); s.Up(new Point(x2, y2)); }

    [STAThread] static int Main(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string folder = Path.Combine(a[0], "data") + "\\"; Directory.CreateDirectory(folder);
        Lang.Use("en"); Shell.Ready();
        Func<Rectangle, BitmapSource> real = Grab.From; Func<List<Shot.Part>> desk = Shot.Desk; Func<Point> mouse = Ui.Pane.Mouse;
        var left = new Rectangle(-1000, 100, 1000, 800); var main = new Rectangle(0, 0, 800, 600);
        Grab.From = Screen; Shot.Desk = () => new List<Shot.Part> { new Shot.Part { Area = main, Scale = 1 }, new Shot.Part { Area = left, Scale = 2 } };

        // ---- the shortcut ----
        Check("PrintScreen is a shortcut by itself and with other keys, in one spelling", Hotkey.Normal("printscreen") == "PrintScreen" && Hotkey.Normal("ctrl + PrintScreen") == "Ctrl+PrintScreen" && Hotkey.Normal("Shift+PrintScreen") == "Shift+PrintScreen"
            && Hotkey.From(new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.PrintScreen)) == "PrintScreen" && Hotkey.From(new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.Snapshot)) == "Alt+PrintScreen",
            Hotkey.Normal("printscreen") + " " + Hotkey.From(new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.PrintScreen)));
        Check("        no other key is one without Ctrl, Alt or Win", Hotkey.Normal("F5") == null && Hotkey.Normal("A") == null && Hotkey.Normal("Shift+Q") == null && Hotkey.Normal("PrintScreen+A") == null);

        // ---- settings ----
        Settings.FirstShot = "PrintScreen";
        var set = new Settings(folder);
        Check("a new settings file has PrintScreen, no folder of its own and the first bot that takes pictures", set.ShotKey == "PrintScreen" && set.ShotFolder == "" && set.Shots == Settings.FirstShots && set.Explainer.Kind == Settings.Assistant && set.ShotColour == "#E84855", set.ShotKey + " " + set.Shots + " " + set.Explainer.Name);
        set.ShotKey = ""; set.ShotFolder = folder + "shots"; set.ShotBot = "Translator"; set.ShotAsk = "What is wrong here?"; set.ShotColour = "#3B9CFF"; set.Save(); var again = new Settings(folder);
        Check("        what is set is kept, also that there is no shortcut", again.ShotKey == "" && again.ShotFolder == folder + "shots" && again.Shots == folder + "shots" && again.Explainer.Name == "Translator" && again.ShotAsk == "What is wrong here?" && again.ShotColour == "#3B9CFF", again.ShotKey + "|" + again.ShotFolder + "|" + again.Explainer.Name);
        set.ShotBot = "Terminal"; set.ShotFolder = "pictures"; set.Save(); again = new Settings(folder);
        Check("        the bot with the terminal explains none, and a folder without its whole path is none", again.Explainer.Kind == Settings.Assistant && again.ShotFolder == "" && Settings.Sees(again.Bots[0]) && !Settings.Sees(again.Spoken), again.Explainer.Name + "|" + again.ShotFolder);
        Settings.FirstShot = "";

        // ---- picking a part ----
        Shot s = Shot.Take("#E84855"); int told = 0; s.Changed += () => told++;
        Check("a screenshot reads every monitor, and there is one at a time", s != null && Shot.Now == s && Native.Still && Shot.Take("") == null && s.Parts.Count == 2 && s.All == Rectangle.FromLTRB(-1000, 0, 800, 900) && s.Area.IsEmpty && !s.Settled && s.Ink == Color.FromRgb(0xE8, 0x48, 0x55));
        Drag(s, 100, 100, 300, 250);
        Check("dragging picks a part", s.Area == new Rectangle(100, 100, 200, 150) && s.Settled && told > 0 && s.Host == s.Parts[0], s.Area);
        Check("        the mouse has hold of its edges, its corners and its inside", s.Grip(new Point(100, 100)) == 3 && s.Grip(new Point(300, 250)) == 12 && s.Grip(new Point(300, 100)) == 6 && s.Grip(new Point(100, 250)) == 9 && s.Grip(new Point(200, 100)) == 2
            && s.Grip(new Point(300, 180)) == 4 && s.Grip(new Point(200, 180)) == Shot.Inside && s.Grip(new Point(400, 400)) == 0, s.Grip(new Point(100, 100)) + " " + s.Grip(new Point(300, 250)) + " " + s.Grip(new Point(200, 180)));
        BitmapSource flat = s.Flat();
        Check("the picture of it is what the screen showed there, a pixel for a pixel", flat.PixelWidth == 200 && flat.PixelHeight == 150 && Other(flat, s.Area) == 0, flat.PixelWidth + "x" + flat.PixelHeight + " " + Other(flat, s.Area));
        s.Down(new Point(500, 500)); s.Up(new Point(501, 501));
        Check("a click beside it leaves it", s.Area == new Rectangle(100, 100, 200, 150), s.Area);
        Drag(s, 200, 180, 250, 200);
        Check("dragging in it moves it", s.Area == new Rectangle(150, 120, 200, 150), s.Area);
        Drag(s, 250, 200, 2000, 2000);
        Check("        as far as the monitors go", s.Area == new Rectangle(600, 750, 200, 150), s.Area);
        Drag(s, 700, 800, 250, 170); Drag(s, 350, 170, 400, 170);
        Check("dragging an edge sizes it", s.Area == new Rectangle(150, 120, 250, 150), s.Area);
        Drag(s, 150, 120, 450, 300);
        Check("        and a corner that is pulled past the other side goes on from there", s.Area == new Rectangle(400, 270, 50, 30), s.Area);
        s.Nudge(-1, 0); s.Nudge(0, 10); Check("the arrow keys move it by pixels", s.Area == new Rectangle(399, 280, 50, 30), s.Area);
        Drag(s, -300, 300, 200, 500); flat = s.Flat();
        Check("a part can lie on two monitors, one of them left of zero, and the picture has both", s.Area == new Rectangle(-300, 300, 500, 200) && flat.PixelWidth == 500 && Other(flat, s.Area) == 0 && s.Host == s.Parts[0] && s.At(new Point(-5, 300)) == s.Parts[1], s.Area + " " + Other(flat, s.Area));
        s.Pick(new Rectangle(0, 50, 300, 200)); flat = s.Flat();
        Check("a part whose edge lies on the next monitor's is of its own monitor alone", flat.PixelWidth == 300 && Other(flat, s.Area) == 0, Other(flat, s.Area));
        Drag(s, 799, 599, 0, 0); Rectangle whole = s.Area; Drag(s, -1000, 100, -1, 899);
        Check("where the monitors end the mouse's own pixel counts: a whole monitor can be picked, to its last column and row", whole == new Rectangle(0, 0, 800, 600) && s.Area == new Rectangle(-1000, 100, 1000, 800), whole + " " + s.Area);
        s.Pick(new Rectangle(100, 100, 50, 50)); Drag(s, -600, 300, -1, 400); Check("        and not where the next monitor goes on", s.Area == new Rectangle(-600, 300, 599, 100), s.Area);
        s.Pick(new Rectangle(700, -50, 200, 100)); flat = s.Flat();
        Check("what is picked ends where the monitors end", s.Area == new Rectangle(700, 0, 100, 50) && Other(flat, s.Area) == 0, s.Area);

        // ---- drawing on it ----
        s.Pick(new Rectangle(100, 100, 300, 200)); Color red = s.Ink;
        s.Use(Shot.Tool.Line); Drag(s, 120, 150, 380, 150); flat = s.Flat();
        Check("a line is drawn in the colour, three pixels wide on a monitor of 100 %, and nowhere else", s.Marks.Count == 1 && At(flat, 150, 50) == red && At(flat, 150, 49) == red && At(flat, 150, 51) == red && Other(flat, s.Area, new Rectangle(115, 146, 270, 8)) == 0 && Other(flat, s.Area) > 700, At(flat, 150, 50) + " " + Other(flat, s.Area));
        s.Use(Shot.Tool.Box); Drag(s, 150, 180, 250, 260); flat = s.Flat();
        Check("a rectangle is its edge only", At(flat, 50, 100) == red && At(flat, 150, 100) == red && At(flat, 100, 80) == red && At(flat, 100, 120) != red, At(flat, 100, 120));
        s.Use(Shot.Tool.Arrow); Drag(s, 300, 200, 360, 200); flat = s.Flat();
        Check("an arrow has a head where the mouse let go", At(flat, 252, 100) == red && At(flat, 249, 103) == red && At(flat, 205, 100) == red && At(flat, 205, 103) != red, At(flat, 249, 103) + " " + At(flat, 205, 103));
        s.Paint(Shot.Colour("#FFD400")); s.Use(Shot.Tool.Marker); Drag(s, 120, 280, 380, 280); flat = s.Flat(); Color lit = At(flat, 150, 180);
        Check("a marker is wide, and what is under it shows through", lit != s.Ink && lit != Color.FromRgb((byte)Red(250, 280), (byte)Green(250, 280), (byte)Blue(250, 280)) && At(flat, 150, 186) != Color.FromRgb((byte)Red(250, 286), (byte)Green(250, 286), (byte)Blue(250, 286))
            && At(flat, 150, 192) == Color.FromRgb((byte)Red(250, 292), (byte)Green(250, 292), (byte)Blue(250, 292)), lit);
        s.Use(Shot.Tool.Pen); Drag(s, 130, 110, 140, 130);
        s.Use(Shot.Tool.Blur); Drag(s, 200, 110, 260, 146); flat = s.Flat(); byte[] px = Pixels(flat);
        Func<int, int, int, int, bool> one = (x, y, w, h) => { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) for (int c = 0; c < 3; c++) if (px[(j * 300 + i) * 4 + c] != px[(y * 300 + x) * 4 + c]) return false; return true; };
        Check("a blur turns what is under it into squares of one colour each, twelve pixels wide at 100 %", one(100, 10, 12, 12) && one(112, 22, 12, 12) && one(148, 34, 12, 2) && !one(100, 10, 24, 12) && Other(flat, s.Area, new Rectangle(200, 110, 60, 36)) == Other(s.Flat(), s.Area, new Rectangle(200, 110, 60, 36)) && At(flat, 95, 10) == Color.FromRgb((byte)Red(195, 110), (byte)Green(195, 110), (byte)Blue(195, 110)));
        s.Use(Shot.Tool.Blur); Check("a tool that is picked again is put down", s.With == Shot.Tool.None);
        s.Add(new Mark.Words("Here", red, 18, new System.Windows.Point(300, 120))); int with = Other(s.Flat(), s.Area, null);
        Check("words are drawn where they were typed, and empty ones are nothing", s.Marks.Count == 7 && Other(s.Flat(), s.Area, new Rectangle(300, 120, 60, 30)) < with && !new Mark.Words("  ", red, 18, new System.Windows.Point(1, 1)).Any);
        s.Use(Shot.Tool.Pen); s.Down(new Point(120, 120)); s.Up(new Point(120, 120)); Check("a click without a way draws nothing", s.Marks.Count == 7, s.Marks.Count);
        Rectangle stood = s.Area; s.Down(new Point(500, 500)); s.Move(new Point(540, 500)); int meanwhile = s.Marks.Count; s.Up(new Point(540, 500));
        Check("a drag beside the part that is no part leaves it, with what was drawn on it", s.Area == stood && s.Marks.Count == 7 && meanwhile == 0, s.Area + " " + s.Marks.Count);
        s.Use(Shot.Tool.Line); Drag(s, 390, 290, 900, 900); s.Use(Shot.Tool.None == s.With ? Shot.Tool.Pen : s.With);
        for (int i = 0; i < 20; i++) s.Undo();
        Check("Undo takes back one after the other, until the picture is the screen's again", s.Marks.Count == 0 && Other(s.Flat(), s.Area) == 0);
        s.Use(Shot.Tool.Line); Drag(s, 110, 110, 150, 110); Drag(s, 600, 400, 700, 500);
        Check("a new part begins without what was drawn on the old one", s.Area == new Rectangle(600, 400, 100, 100) && s.Marks.Count == 0, s.Area + " " + s.Marks.Count);
        // On the monitor with twice the scale a line is twice as wide, and so is a blur's square.
        s.Use(Shot.Tool.Line); s.Pick(new Rectangle(-600, 300, 300, 200)); s.Use(Shot.Tool.Line); Drag(s, -580, 400, -320, 400); flat = s.Flat();
        Check("on a monitor of 200 % a line is six pixels wide", At(flat, 100, 98) == s.Ink && At(flat, 100, 102) == s.Ink && At(flat, 100, 95) != s.Ink && At(flat, 100, 105) != s.Ink, At(flat, 100, 98) + " " + At(flat, 100, 105));

        // ---- what becomes of it ----
        byte[] png = Shot.Png(flat); DataObject data = Shot.Data(flat, png);
        var back = BitmapDecoder.Create(new MemoryStream(((MemoryStream)data.GetData("PNG")).ToArray()), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check("for the clipboard it is a PNG and a plain picture, both all of it", back.PixelWidth == 300 && back.PixelHeight == 200 && Pixels(back).SequenceEqual(Pixels(flat)) && data.GetDataPresent(DataFormats.Bitmap) && Picture.In(data) && Picture.From(data).Count == 1);
        var board = Shot.Board; int tries = 0; IDataObject put = null;
        Shot.Board = d => { if (++tries < 3) throw new System.Runtime.InteropServices.COMException("held", unchecked((int)0x800401D0)); put = d; }; Shot.Copy(flat);
        Check("a clipboard that another program holds for a moment is tried again", tries == 3 && put != null && put.GetDataPresent("PNG"));
        tries = 0; Shot.Board = d => { tries++; throw new System.Runtime.InteropServices.COMException("held", unchecked((int)0x800401D0)); }; bool threw = false;
        try { Shot.Copy(flat); } catch (System.Runtime.InteropServices.ExternalException) { threw = true; }
        Check("        and one that is held for good is said", threw && tries == 5, tries); Shot.Board = board;
        var when = new DateTime(2027, 1, 1, 17, 1, 2); string into = folder + "kept\\new", file1 = Shot.Keep(png, into, when), file2 = Shot.Keep(png, into, when);
        var read = BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(file1)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check("Save writes a PNG named after the day and the time into its folder, which it makes", file1 == into + "\\Screenshot 2027-01-01 17.01.02.png" && read.PixelWidth == 300 && Pixels(read).SequenceEqual(Pixels(flat)), file1);
        Check("        and a second one in the same second is a second file", file2 == into + "\\Screenshot 2027-01-01 17.01.02 (2).png" && File.Exists(file2), file2);
        File.WriteAllText(folder + "nofolder", "x"); threw = false; try { Shot.Keep(png, folder + "nofolder", when); } catch (IOException) { threw = true; }
        Check("        where the folder cannot be, that is an error to tell", threw);
        Shot.Job did = Shot.Job.Save; BitmapSource got = null; int settled = 0, ended = 0; s.Done = (job, picture) => { did = job; got = picture; }; s.Settling += () => settled++; s.Ended += () => ended++;
        s.Act(Shot.Job.Copy);
        Check("one of the three things ends the screenshot, and gets its picture", did == Shot.Job.Copy && got != null && got.PixelWidth == 300 && settled == 1 && ended == 1 && s.Over && Shot.Now == null && !Native.Still && s.Parts.All(p => p.Seen == null));
        s.Act(Shot.Job.Save); s.Close(); Check("        once", did == Shot.Job.Copy && ended == 1);
        Check("a colour is kept as it is written, and what is none is the first one", Shot.Hex(Shot.Colour("#3b9cff")) == "#3B9CFF" && Shot.Colour("blue") == Shot.Colour(Shot.Inks[0]) && Shot.Colour(null) == Shot.Colour(Shot.Inks[0]));
        Grab.From = r => null; Check("when Windows does not give the screen, there is no screenshot", Shot.Take("") == null && Shot.Now == null && !Native.Still); Grab.From = Screen;

        // ---- the windows ----
        // On the real monitor that has the mouse, so that they can be seen and have the keyboard: a part of it is the test's screen.
        var on = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position); float scale = Native.Scale(on.Bounds);
        var half = new Rectangle(on.Bounds.X + 40, on.Bounds.Y + 40, 1300, 940); var other = new Rectangle(half.Right, half.Y, 500, 940);
        Shot.Desk = () => new List<Shot.Part> { new Shot.Part { Area = half, Scale = scale }, new Shot.Part { Area = other, Scale = scale } };
        Ui.Pane.Mouse = () => new Point(half.X + 300, half.Y + 300);
        s = Shot.Take("#E84855"); List<Veil> veils = Veil.Open(s); Pump(500);
        Check("each monitor has a window that covers it, and the one under the mouse has the keyboard", veils.Count == 2 && Native.Area(veils[0].Handle) == half && Native.Area(veils[1].Handle) == other && veils.All(v => v.Topmost && !v.ShowInTaskbar),
            Native.Area(veils[0].Handle) + " " + Native.Area(veils[1].Handle) + " active " + veils[0].IsActive);
        Func<Veil, string, Border> bar = (v, name) => Get<Border>(Get<object>(v, "bars"), name);
        Check("before a part is picked there are no bars", veils.All(v => !bar(v, "tools").IsVisible && !bar(v, "acts").IsVisible));
        Drag(s, half.X + 300, half.Y + 500, half.X + 800, half.Y + 800); Pump(200);
        Func<Veil, Border, Rect> place = (v, b) => new Rect(Canvas.GetLeft(b), Canvas.GetTop(b), b.ActualWidth, b.ActualHeight);
        double dip = VisualTreeHelper.GetDpi(veils[0]).DpiScaleX; var picked = new Rect(300 / dip, 500 / dip, 500 / dip, 300 / dip); Rect tools = place(veils[0], bar(veils[0], "tools")), acts = place(veils[0], bar(veils[0], "acts"));
        Check("the bars stand by the picked part on its monitor: the tools at its side, what to do with it under it", bar(veils[0], "tools").IsVisible && bar(veils[0], "acts").IsVisible && !bar(veils[1], "tools").IsVisible && tools.Left >= picked.Right && Math.Abs(tools.Bottom - picked.Bottom) < 2
            && acts.Top >= picked.Bottom && Math.Abs(acts.Right - picked.Right) < 2 && !tools.IntersectsWith(acts), tools + " | " + acts + " | " + picked);
        Shoot(veils[0], "veil-picked");
        s.Use(Shot.Tool.Arrow); Drag(s, half.X + 330, half.Y + 770, half.X + 430, half.Y + 670); s.Use(Shot.Tool.Box); Drag(s, half.X + 450, half.Y + 520, half.X + 600, half.Y + 600); s.Use(Shot.Tool.Blur); Drag(s, half.X + 460, half.Y + 650, half.X + 700, half.Y + 720);
        s.Use(Shot.Tool.Pen); Drag(s, half.X + 620, half.Y + 540, half.X + 760, half.Y + 610);
        s.Use(Shot.Tool.Marker); s.Paint(Shot.Colour("#FFD400")); Drag(s, half.X + 320, half.Y + 560, half.X + 430, half.Y + 560); s.Use(Shot.Tool.Text); s.Down(new Point(half.X + 520, half.Y + 760)); Pump(200);
        var typing = Get<TextBox>(veils[0], "typing"); bool box = typing != null; if (box) typing.Text = "Look here"; Shoot(veils[0], "veil-drawn");
        s.Settle(); Pump(100);
        Check("the text tool opens a box where it was clicked, and what is typed there is drawn when anything else is done", box && Get<TextBox>(veils[0], "typing") == null && s.Marks.Count == 6 && s.Marks.Last() is Mark.Words w5 && w5.Text == "Look here", s.Marks.Count);
        Drag(s, half.X + 1100, half.Y + 800, half.X + 1295, half.Y + 936); Pump(200); tools = place(veils[0], bar(veils[0], "tools")); acts = place(veils[0], bar(veils[0], "acts")); var room = new Rect(0, 0, 1300 / dip, 940 / dip);
        Check("in a corner of the monitor the bars stay on it, and not on each other", room.Contains(tools) && room.Contains(acts) && !tools.IntersectsWith(acts), tools + " | " + acts);
        Shoot(veils[0], "veil-corner");
        Drag(s, half.X + 1200, half.Y + 100, other.X + 200, other.Y + 300); Pump(200);
        Check("a part that ends on the next monitor has its bars there", bar(veils[1], "tools").IsVisible && bar(veils[1], "acts").IsVisible && !bar(veils[0], "tools").IsVisible);
        bool front = veils[0].IsActive;
        veils[0].RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(veils[0]), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Pump(300);
        Check("Esc closes all of them", s.Over && Shot.Now == null && !Application.Current.Windows.OfType<Veil>().Any(), Application.Current.Windows.OfType<Veil>().Count());
        s = Shot.Take(""); veils = Veil.Open(s); Pump(400);
        if (!veils[0].IsActive) Console.WriteLine("skip  another program in front ends it: the test's window did not get the keyboard");
        else
        {
            var away = new Window { Width = 200, Height = 100, Left = 10, Top = 10, Title = "elsewhere", Topmost = true }; away.Show(); away.Activate(); Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(away).Handle); Pump(600);
            Check("another window that comes to the front ends it: the screen does not stand still for nothing", s.Over && !Application.Current.Windows.OfType<Veil>().Any(), away.IsActive); away.Close();
        }
        if (!s.Over) s.Close(); Pump(200);
        veils = null;

        // ---- the real screen ----
        if (Environment.GetEnvironmentVariable("BASALT_TEST_ASLEEP") == "1") Console.WriteLine("skip  the real screen is read: the monitors are asleep");
        else
        {
            var patch = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Background = new SolidColorBrush(Color.FromRgb(12, 200, 77)), Width = 50, Height = 50, Left = 0, Top = 0 };
            patch.Show(); IntPtr h = new System.Windows.Interop.WindowInteropHelper(patch).Handle; var spot = new Rectangle(on.Bounds.X + 300, on.Bounds.Y + 200, 160, 120);
            for (int i = 0; i < 2; i++) Native.Put(h, spot); Native.Still = false; Native.KeepOnTop(h); Pump(700);
            BitmapSource seen = real(spot); Color mid = seen == null ? Colors.Black : At(seen, 80, 60), corner = seen == null ? Colors.Black : At(seen, 5, 5);
            Check("the real screen is read as it is, a pixel for a pixel", seen != null && seen.PixelWidth == 160 && seen.PixelHeight == 120 && mid == Color.FromRgb(12, 200, 77) && corner == mid, mid + " " + corner);
            patch.Close();
        }

        // ---- the page ----
        bool held = true; int rekeyed = 0, rested = 0;
        set = new Settings(folder); set.ShotKey = "PrintScreen"; set.ShotFolder = ""; set.ShotBot = ""; set.Save();
        var page = new ShotPage(set); page.Use(new ShotPage.Links { Held = () => held, Rekey = () => rekeyed++, Rest = r => rested++ });
        var ground = new Border { Child = page, Padding = new Thickness(12) }; ground.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        var host = new Window { Content = ground, Width = 1100, Height = 640, Left = 40, Top = 40, ShowActivated = false }; host.Show(); Pump(300);
        Check("the page says that the shortcut takes one", page.Card.State == Lang.T("Ready") && page.Card.Facts.Contains("PrintScreen") && !Get<Button>(page, "windows").IsVisible && Wpf.Text(Get<TextBox>(page, "folder")) == Settings.FirstShots, page.Card.State + " " + page.Card.Facts);
        held = false; page.Look(); Check("        that another program has it", page.Card.State == Lang.T("Shortcut taken") && page.Card.Facts.StartsWith("Another program has PrintScreen"), page.Card.Facts);
        held = true; ShotPage.Snips = () => true; page.Look(); Check("        and that Windows gives the key to its own tool, with the way to its settings", page.Card.State == Lang.T("Windows has the key") && Get<Button>(page, "windows").IsVisible, page.Card.State);
        ShotPage.Snips = () => false; Call(page, "Key", "Ctrl+Alt+Q"); Check("a shortcut that a bot has is not taken", set.ShotKey == "PrintScreen" && Get<TextBlock>(page, "says").Text == Lang.T("A bot has the shortcut {0} already.", "Ctrl+Alt+Q"), Get<TextBlock>(page, "says").Text);
        Call(page, "Key", "Ctrl+PrintScreen"); Check("another one is kept at once, and the tray takes it", set.ShotKey == "Ctrl+PrintScreen" && new Settings(folder).ShotKey == "Ctrl+PrintScreen" && rekeyed == 1, set.ShotKey + " " + rekeyed);
        Call(page, "Key", ""); page.Look(); Check("        and none is none", new Settings(folder).ShotKey == "" && page.Card.State == Lang.T("No shortcut"), page.Card.State);
        Wpf.Click(Get<Button>(page, "usual")); Check("        with a button for PrintScreen, which a program that has it does not let through", set.ShotKey == "PrintScreen");
        Wpf.Type(Get<TextBox>(page, "folder"), "screens"); page.Keep(); Check("a folder without its whole path is said and not kept", set.ShotFolder == "" && Get<TextBlock>(page, "says").Text.StartsWith("Give the folder"), Get<TextBlock>(page, "says").Text);
        Wpf.Type(Get<TextBox>(page, "folder"), folder + "mine"); Wpf.Type(Get<TextBox>(page, "ask"), "  What is this?  "); page.Keep(); again = new Settings(folder);
        Check("a folder and a question are kept when their boxes are left", again.ShotFolder == folder + "mine" && again.ShotAsk == "What is this?", again.ShotFolder + "|" + again.ShotAsk);
        Wpf.Type(Get<TextBox>(page, "folder"), Settings.FirstShots + "\\"); page.Keep(); Check("        and the folder that it is without one is not written down", new Settings(folder).ShotFolder == "");
        var bots = Get<ComboBox>(page, "bot"); Check("the bots that take pictures are listed, without the one with the terminal and the one that is spoken with", bots.Items.Count == 2 && bots.Items.Contains("Assistant") && bots.Items.Contains("Translator") && Wpf.Text(bots) == "Assistant", string.Join(",", bots.Items.Cast<string>()));
        bots.SelectedItem = "Translator"; Check("        and the one that is chosen explains", new Settings(folder).Explainer.Name == "Translator");
        string tight = Wpf.Tight(host); Check("every text of the page has room", tight == "", tight);
        Shoot(host, "page"); Lang.Use("el"); var greek = new ShotPage(set); ground.Child = greek; Pump(300); tight = Wpf.Tight(host); Check("        in Greek too", tight == "", tight); Shoot(host, "page-el"); Lang.Use("en");
        host.Close();

        Grab.From = real; Shot.Desk = desk; Ui.Pane.Mouse = mouse;
        Console.WriteLine(bad == 0 ? "all fine" : bad + " failed");
        return bad == 0 ? 0 : 1;
    }

    // A picture of a window's inside, for whoever looks at how it is laid out: only when TKSHOT names a folder.
    static void Shoot(Window of, string name)
    {
        string to = Environment.GetEnvironmentVariable("TKSHOT"); if (string.IsNullOrEmpty(to)) return;
        Pump(200); Directory.CreateDirectory(to);
        using (var b = Wpf.Picture(of.Content as FrameworkElement, 1)) b.Save(Path.Combine(to, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }
}
