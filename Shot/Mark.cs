using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Something drawn on a screenshot. Its places are in the screen's pixels, as the screenshot's own are, and it draws itself in
// those: the picture that is kept has them one to one, and a monitor's window shows them through its own scale.
abstract class Mark
{
    public Color Ink;
    public double Wide;             // of its line, in pixels
    protected Point from, to;

    // Draws it, in the screen's pixels.
    public abstract void Draw(DrawingContext d);

    // The mouse went on to there.
    public virtual void To(Point p) { to = p; }

    // Whether there is anything of it: a click without a way is none.
    public virtual bool Any { get { return Math.Abs(to.X - from.X) >= 2 || Math.Abs(to.Y - from.Y) >= 2; } }

    // The mouse let go.
    public virtual void End() { }

    protected Pen Line(double wide, byte seen = 255, bool sharp = false)
    {
        var brush = new SolidColorBrush(Color.FromArgb(seen, Ink.R, Ink.G, Ink.B));
        var p = new Pen(brush, wide) { StartLineCap = sharp ? PenLineCap.Flat : PenLineCap.Round, EndLineCap = sharp ? PenLineCap.Flat : PenLineCap.Round,
            LineJoin = sharp ? PenLineJoin.Miter : PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    protected Rect Box { get { return new Rect(from, to); } }

    // wide: of a line on the monitor where it begins, which is three of that monitor's own points.
    public static Mark New(Shot.Tool tool, Color ink, double wide, Point at, Shot on)
    {
        Mark m = tool == Shot.Tool.Pen ? new Free() : tool == Shot.Tool.Marker ? new Free { Broad = true } : tool == Shot.Tool.Line ? new Straight()
            : tool == Shot.Tool.Arrow ? new Straight { Head = true } : tool == Shot.Tool.Box ? (Mark)new Frame() : new Haze { On = on };
        m.Ink = ink;
        m.Wide = wide;
        m.from = m.to = at;
        m.To(at);
        return m;
    }

    // A line as the hand draws it. Broad: a marker's, wide and seen through.
    public sealed class Free : Mark
    {
        public bool Broad;
        readonly List<Point> way = new List<Point>();

        public override void To(Point p) { if (way.Count == 0 || way[way.Count - 1] != p) way.Add(p); to = p; }
        public override bool Any { get { return way.Count > 1; } }

        public override void Draw(DrawingContext d)
        {
            if (way.Count == 0) return;
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(way[0], false, false);
                for (int i = 1; i < way.Count; i++) c.LineTo(way[i], true, true);
            }
            g.Freeze();
            // One line for all of it: where a marker's way crosses itself, it is no darker.
            d.DrawGeometry(null, Broad ? Line(Wide * 5, 110) : Line(Wide), g);
        }
    }

    // A straight line. Head: an arrow, which points to where the mouse let go.
    public sealed class Straight : Mark
    {
        public bool Head;

        public override void Draw(DrawingContext d)
        {
            double far = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
            if (!Head || far < 1) { d.DrawLine(Line(Wide), from, to); return; }
            double x = (to.X - from.X) / far, y = (to.Y - from.Y) / far, head = Math.Min(far, Math.Max(12, Wide * 4.5)), half = head * .42;
            var foot = new Point(to.X - x * head, to.Y - y * head);
            // The line ends in the head, so that its round end does not look out of the point.
            d.DrawLine(Line(Wide), from, new Point(to.X - x * head * .8, to.Y - y * head * .8));
            var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(to, true, true);
                c.LineTo(new Point(foot.X - y * half, foot.Y + x * half), true, false);
                c.LineTo(new Point(foot.X + y * half, foot.Y - x * half), true, false);
            }
            g.Freeze();
            d.DrawGeometry(Line(Wide).Brush, null, g);
        }
    }

    // A rectangle around something.
    public sealed class Frame : Mark
    {
        public override void Draw(DrawingContext d) { d.DrawRectangle(null, Line(Wide, 255, true), Box); }
    }

    // Some words.
    public sealed class Words : Mark
    {
        public string Text = "";
        public double Size;         // of the letters, in pixels

        public Words(string text, Color ink, double size, Point at) { Text = text; Ink = ink; Size = size; from = to = at; }

        public override bool Any { get { return Text.Trim().Length > 0; } }

        public override void Draw(DrawingContext d)
        {
            // One pixel for a point: the picture is drawn in pixels, and a window that shows it scales them itself.
            var t = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                Size, new SolidColorBrush(Ink), 1);
            d.DrawText(t, from);
        }
    }

    // A part that is not to be read: what is under it, in squares of one colour each.
    public sealed class Haze : Mark
    {
        public Shot On;
        BitmapSource made;
        System.Drawing.Rectangle of;

        System.Drawing.Rectangle Where
        {
            get
            {
                Rect b = Box;
                return System.Drawing.Rectangle.FromLTRB((int)Math.Floor(b.Left), (int)Math.Floor(b.Top), (int)Math.Ceiling(b.Right), (int)Math.Ceiling(b.Bottom));
            }
        }

        public override bool Any { get { return Where.Width >= 2 && Where.Height >= 2; } }

        public override void Draw(DrawingContext d)
        {
            System.Drawing.Rectangle r = Where;
            if (r.Width < 1 || r.Height < 1) return;
            if (made == null || of != r) { made = Squares(On.Under(r), Math.Max(4, (int)Math.Round(Wide * 4))); of = r; }
            d.DrawImage(made, new Rect(r.X, r.Y, r.Width, r.Height));
        }

        // Each square gets the mean of its pixels. size: of a square, in pixels.
        public static BitmapSource Squares(BitmapSource of, int size)
        {
            int wide = of.PixelWidth, high = of.PixelHeight, stride = wide * 4;
            var all = new byte[stride * high];
            of.CopyPixels(all, stride, 0);
            for (int top = 0; top < high; top += size)
                for (int left = 0; left < wide; left += size)
                {
                    int right = Math.Min(wide, left + size), bottom = Math.Min(high, top + size), count = (right - left) * (bottom - top);
                    long b = 0, g = 0, r = 0;
                    for (int y = top; y < bottom; y++)
                        for (int x = left, at = y * stride + left * 4; x < right; x++, at += 4) { b += all[at]; g += all[at + 1]; r += all[at + 2]; }
                    byte mb = (byte)(b / count), mg = (byte)(g / count), mr = (byte)(r / count);
                    for (int y = top; y < bottom; y++)
                        for (int x = left, at = y * stride + left * 4; x < right; x++, at += 4) { all[at] = mb; all[at + 1] = mg; all[at + 2] = mr; all[at + 3] = 255; }
                }
            BitmapSource made = BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgr32, null, all, stride);
            made.Freeze();
            return made;
        }
    }
}
