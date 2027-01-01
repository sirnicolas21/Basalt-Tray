using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

// A screenshot while it is taken. The screen is read once, at the start, and stands still from then on: a part of it is
// picked, drawn on, and then copied, saved or shown to a bot. All places are pixels as Windows counts them across the monitors,
// so they can be less than zero, and one part can lie on several monitors. The windows that show it are Veil's.
sealed class Shot
{
    // A monitor: where it is, its Windows scaling, and what it showed.
    public sealed class Part
    {
        public Rectangle Area;
        public double Scale = 1;
        public BitmapSource Seen;
    }

    public enum Tool { None, Pen, Line, Arrow, Box, Marker, Text, Blur }
    public enum Job { Copy, Save, Explain }

    public const int Inside = 16;       // what Grip says of a place in the picked part
    public static readonly string[] Inks = { "#E84855", "#F5A623", "#FFD400", "#70D68A", "#3B9CFF", "#B37FEB", "#FFFFFF", "#101216" };

    // The monitors as they are now. The tests have their own.
    internal static Func<List<Part>> Desk = () => System.Windows.Forms.Screen.AllScreens.Select(s => new Part { Area = s.Bounds, Scale = Native.Scale(s.Bounds) }).ToList();

    // The one that is open. There is one at most.
    public static Shot Now { get; private set; }

    public readonly List<Part> Parts;
    public readonly List<Mark> Marks = new List<Mark>();
    public readonly Rectangle All;      // around all monitors
    public Rectangle Area { get; private set; }     // the picked part. Empty: none yet
    public Mark Drawn { get; private set; }         // the mark that the mouse draws now
    public Tool With { get; private set; }
    public Color Ink { get; private set; }

    public event Action Changed;        // something of it looks different now
    public event Action Settling;       // it is about to be made into a picture: what is still being typed on it goes in now
    public event Action Ended;
    public Action<Point> Typing = at => { };            // the text tool was clicked there
    public Action<Job, BitmapSource> Done = (job, picture) => { };

    enum Drag { None, Making, Moving, Sizing, Drawing }
    Drag drag;
    Point from;
    Rectangle before;
    List<Mark> drawn;       // what was drawn on the part before, while a new one is dragged
    int edges;
    bool moved;

    Shot(List<Part> parts, Color ink)
    {
        Parts = parts;
        Ink = ink;
        Rectangle all = parts[0].Area;
        foreach (Part p in parts) all = Rectangle.Union(all, p.Area);
        All = all;
    }

    // Reads the screen and opens on it. Null: one is open already, or Windows does not give the screen.
    public static Shot Take(string ink)
    {
        if (Now != null) return null;
        List<Part> parts = Desk();
        foreach (Part p in parts) if ((p.Seen = Grab.Of(p.Area)) == null) return null;
        if (parts.Count == 0) return null;
        Native.Still = true;
        return Now = new Shot(parts, Colour(ink));
    }

    public void Close()
    {
        if (Now != this) return;
        Now = null;
        Native.Still = false;
        drag = Drag.None;
        Drawn = null;
        Action ended = Ended;
        if (ended != null) ended();
        // Three monitors are a hundred megabytes of pixels.
        foreach (Part p in Parts) p.Seen = null;
        Marks.Clear();
    }

    public bool Over { get { return Now != this; } }

    // The bars with the tools stand by the picked part while that is not being made, moved or sized.
    public bool Settled { get { return Has && (drag == Drag.None || drag == Drag.Drawing); } }

    // Whether a part is picked. A rectangle of no width is not "empty" to Windows Forms: only one of four zeros is.
    public bool Has { get { return Area.Width > 0 && Area.Height > 0; } }

    void Tell() { Action changed = Changed; if (changed != null) changed(); }

    // The monitor that a place is on, or the nearest one.
    public Part At(Point p)
    {
        Part best = Parts[0];
        long least = long.MaxValue;
        foreach (Part one in Parts)
        {
            Rectangle a = one.Area;
            long x = Math.Max(0, Math.Max(a.Left - p.X, p.X - (a.Right - 1))), y = Math.Max(0, Math.Max(a.Top - p.Y, p.Y - (a.Bottom - 1))), far = x * x + y * y;
            if (far < least) { least = far; best = one; }
        }
        return best;
    }

    // The monitor that has the bars: the one with the picked part's lower right corner, or with the most of it.
    public Part Host
    {
        get
        {
            var corner = new Point(Area.Right - 1, Area.Bottom - 1);
            Part at = Parts.FirstOrDefault(p => p.Area.Contains(corner));
            return at ?? Parts.OrderByDescending(p => { Rectangle c = Rectangle.Intersect(p.Area, Area); return (long)c.Width * c.Height; }).First();
        }
    }

    // What the mouse has hold of there: the edges of the picked part that it moves (1 left, 2 top, 4 right, 8 bottom), Inside, or 0.
    public int Grip(Point p)
    {
        if (!Has) return 0;
        int near = (int)Math.Round(5 * At(p).Scale);
        Rectangle wide = Rectangle.Inflate(Area, near, near);
        if (!wide.Contains(p)) return 0;
        int g = (Math.Abs(p.X - Area.Left) <= near ? 1 : 0) | (Math.Abs(p.Y - Area.Top) <= near ? 2 : 0) | (Math.Abs(p.X - Area.Right) <= near ? 4 : 0) | (Math.Abs(p.Y - Area.Bottom) <= near ? 8 : 0);
        // A part as small as the reach has its far edges, which go on making it.
        if ((g & 5) == 5) g &= ~1;
        if ((g & 10) == 10) g &= ~2;
        return g != 0 ? g : Inside;
    }

    public void Down(Point p)
    {
        from = p;
        before = Area;
        moved = false;
        int g = Grip(p);
        if (g == 0) drag = Drag.Making;
        else if (g != Inside) { drag = Drag.Sizing; edges = g; }
        else if (With == Tool.None) drag = Drag.Moving;
        else if (With == Tool.Text) { drag = Drag.None; Typing(p); }
        else { drag = Drag.Drawing; Drawn = Mark.New(With, Ink, 3 * At(p).Scale, Spot(Within(p)), this); }
        Tell();
    }

    public void Move(Point p)
    {
        if (drag == Drag.None) return;
        if (drag == Drag.Making)
        {
            // A click beside the picked part is no new one: only a way of some pixels is. What was drawn belongs to the old one.
            if (!moved && Math.Abs(p.X - from.X) < 4 && Math.Abs(p.Y - from.Y) < 4) return;
            if (!moved) { moved = true; drawn = Marks.ToList(); Marks.Clear(); }
            Point a = Past(from), b = Past(p);
            Area = Rectangle.Intersect(Rectangle.FromLTRB(Math.Min(from.X, p.X), Math.Min(from.Y, p.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)), All);
        }
        else if (drag == Drag.Moving) Area = Kept(new Rectangle(before.X + p.X - from.X, before.Y + p.Y - from.Y, before.Width, before.Height));
        else if (drag == Drag.Sizing)
        {
            Point far = Past(p);
            int left = (edges & 1) != 0 ? p.X : before.Left, top = (edges & 2) != 0 ? p.Y : before.Top, right = (edges & 4) != 0 ? far.X : before.Right, bottom = (edges & 8) != 0 ? far.Y : before.Bottom;
            // Pulled past the other side, the edge is that side's from there on.
            Rectangle r = Rectangle.Intersect(Rectangle.FromLTRB(Math.Min(left, right), Math.Min(top, bottom), Math.Max(left, right), Math.Max(top, bottom)), All);
            if (r.Width >= 2 && r.Height >= 2) Area = r;
        }
        else Drawn.To(Spot(Within(p)));
        Tell();
    }

    public void Up(Point p)
    {
        Move(p);
        // A drag that is no part leaves the old one, with what was drawn on it.
        if (drag == Drag.Making && (!moved || Area.Width < 2 || Area.Height < 2))
        {
            Area = before;
            if (moved && drawn != null) { Marks.Clear(); Marks.AddRange(drawn); }
        }
        drawn = null;
        if (drag == Drag.Drawing && Drawn != null && Drawn.Any) { Drawn.End(); Marks.Add(Drawn); }
        Drawn = null;
        drag = Drag.None;
        Tell();
    }

    // The middle of a pixel: a line of three pixels along it covers three whole ones, and is sharp.
    static System.Windows.Point Spot(Point p) { return new System.Windows.Point(p.X + .5, p.Y + .5); }

    // What is still being typed on it becomes a part of it.
    public void Settle() { Action settling = Settling; if (settling != null) settling(); }

    // The far side of a part is the pixel before the mouse's. Where the monitors end, the mouse cannot go one further: its
    // own pixel counts there, or the last column and row of the screen would never be in a picture.
    Point Past(Point p)
    {
        return new Point(Parts.Any(m => m.Area.Contains(p.X + 1, p.Y)) ? p.X : p.X + 1, Parts.Any(m => m.Area.Contains(p.X, p.Y + 1)) ? p.Y : p.Y + 1);
    }

    // In the picked part: nothing is drawn beside it.
    Point Within(Point p) { return new Point(Math.Max(Area.Left, Math.Min(Area.Right - 1, p.X)), Math.Max(Area.Top, Math.Min(Area.Bottom - 1, p.Y))); }

    // Moved as far as the monitors go, in its own size.
    Rectangle Kept(Rectangle r)
    {
        r.X = Math.Max(All.Left, Math.Min(All.Right - r.Width, r.X));
        r.Y = Math.Max(All.Top, Math.Min(All.Bottom - r.Height, r.Y));
        return r;
    }

    // The picked part as it is set from outside: all of a monitor, or what a test picks.
    public void Pick(Rectangle r)
    {
        r = Rectangle.Intersect(r, All);
        if (r.Width < 2 || r.Height < 2) return;
        if (r != Area) Marks.Clear();
        Area = r;
        Tell();
    }

    // The arrow keys move it by a pixel.
    public void Nudge(int x, int y)
    {
        if (!Has || drag != Drag.None) return;
        Area = Kept(new Rectangle(Area.X + x, Area.Y + y, Area.Width, Area.Height));
        Tell();
    }

    // A tool that is picked a second time is put down.
    public void Use(Tool tool) { Settle(); With = With == tool ? Tool.None : tool; Tell(); }
    public void Paint(Color ink) { Ink = ink; Tell(); }
    public void Add(Mark m) { if (m.Any) { Marks.Add(m); Tell(); } }

    // Takes back what was drawn last.
    public void Undo()
    {
        if (Marks.Count == 0 || drag != Drag.None) return;
        Marks.RemoveAt(Marks.Count - 1);
        Tell();
    }

    // What the screen showed there, whichever monitors it lies on. Black where no monitor is.
    public BitmapSource Under(Rectangle r)
    {
        int stride = r.Width * 4;
        var all = new byte[stride * r.Height];
        foreach (Part p in Parts)
        {
            Rectangle c = Rectangle.Intersect(r, p.Area);
            if (c.Width <= 0 || c.Height <= 0 || p.Seen == null) continue;       // also where the two only touch
            BitmapSource seen = p.Seen.Format == PixelFormats.Bgr32 ? p.Seen : new FormatConvertedBitmap(p.Seen, PixelFormats.Bgr32, null, 0);
            seen.CopyPixels(new Int32Rect(c.X - p.Area.X, c.Y - p.Area.Y, c.Width, c.Height), all, stride, (c.Y - r.Y) * stride + (c.X - r.X) * 4);
        }
        BitmapSource made = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, all, stride);
        made.Freeze();
        return made;
    }

    // The picked part with what was drawn on it, a pixel for each of the screen's. Null: nothing is picked.
    public BitmapSource Flat()
    {
        if (!Has) return null;
        BitmapSource under = Under(Area);
        if (Marks.Count == 0) return under;
        var all = new DrawingVisual();
        using (DrawingContext d = all.RenderOpen())
        {
            d.DrawImage(under, new Rect(0, 0, Area.Width, Area.Height));
            d.PushClip(new RectangleGeometry(new Rect(0, 0, Area.Width, Area.Height)));
            d.PushTransform(new TranslateTransform(-Area.X, -Area.Y));
            foreach (Mark m in Marks) m.Draw(d);
        }
        var made = new RenderTargetBitmap(Area.Width, Area.Height, 96, 96, PixelFormats.Pbgra32);
        made.Render(all);
        var plain = new FormatConvertedBitmap(made, PixelFormats.Bgr32, null, 0);
        plain.Freeze();
        return plain;
    }

    // One of the three things that a screenshot is taken for. It is over with that.
    public void Act(Job job)
    {
        if (Over || !Has) return;
        Settle();
        BitmapSource picture = Flat();
        Action<Job, BitmapSource> done = Done;
        Close();
        done(job, picture);
    }

    // ---- what becomes of the picture ----

    public static byte[] Png(BitmapSource picture)
    {
        var with = new PngBitmapEncoder();
        with.Frames.Add(BitmapFrame.Create(picture));
        using (var s = new MemoryStream()) { with.Save(s); return s.ToArray(); }
    }

    // The clipboard. The tests have their own.
    internal static Action<IDataObject> Board = d => Clipboard.SetDataObject(d, true);

    // Puts it on the clipboard. Throws ExternalException when another program holds that.
    public static void Copy(BitmapSource picture)
    {
        DataObject d = Data(picture, Png(picture));
        for (int i = 0; ; i++)
        {
            try { Board(d); return; }
            catch (System.Runtime.InteropServices.ExternalException) when (i < 4) { System.Threading.Thread.Sleep(30); }
        }
    }

    // For the clipboard: as a PNG, which keeps it as it is, and as the plain picture that every program takes.
    public static DataObject Data(BitmapSource picture, byte[] png)
    {
        var d = new DataObject();
        d.SetData("PNG", new MemoryStream(png), false);
        d.SetImage(picture);
        return d;
    }

    // Writes it into that folder under a name of its own, with the day and the time in it. Returns the file.
    // called, ending: how the name begins and ends, for a picture that is no screenshot.
    public static string Keep(byte[] png, string folder, DateTime at, string called = "Screenshot", string ending = ".png")
    {
        Directory.CreateDirectory(folder);
        string name = called + " " + at.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        for (int n = 1; ; n++)
        {
            string file = Path.Combine(folder, name + (n == 1 ? "" : " (" + n + ")") + ending);
            FileStream s;
            // Not over a file that is there: two in one second are two files.
            try { s = new FileStream(file, FileMode.CreateNew, FileAccess.Write); }
            catch (IOException) when (File.Exists(file) && n < 1000) { continue; }
            // A disk without room leaves no half of a file, and is no name that is taken.
            try { using (s) s.Write(png, 0, png.Length); }
            catch (IOException) { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } throw; }
            return file;
        }
    }

    // A colour as the settings have it, #E84855. What is none is the first of the colours.
    public static Color Colour(string hex)
    {
        hex = (hex ?? "").Trim().TrimStart('#');
        int v;
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return Colour(Inks[0]);
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public static string Hex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }
}
