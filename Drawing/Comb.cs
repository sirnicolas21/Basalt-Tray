using System;
using System.Drawing;
using System.Windows.Forms;

// What a comb that fills up stands for: a model on its way to the GPU, a file that is downloaded, and one that is checked.
enum Fills { Load, Get, Check }

// The honeycomb: rows of six-sided cells, every other row half a cell further right. The expert map draws its cells on one,
// and so do the comb that fills up while a model loads and the progress bar of a window.
class Comb
{
    public static readonly Color Cell = Color.FromArgb(194, 202, 208);
    const float Tall = 1.1547f;             // a cell's height for its width

    static readonly float[] HeatStops = { 0, .30f, .48f, .64f, .82f, 1 };
    static readonly Color[] HeatColors = { Color.FromArgb(42, 51, 60), Color.FromArgb(90, 42, 30), Color.FromArgb(184, 64, 26),
        Color.FromArgb(242, 102, 43), Color.FromArgb(255, 181, 71), Color.FromArgb(255, 241, 214) };

    public int Cols, Rows;                  // Cols is 0 when nothing fits
    public float Wide, High, Gap;           // one cell, and the space between two
    public RectangleF Block;                // all cells

    // The widest cell with which this many fit in the space.
    public static float Widest(SizeF space, int cols, int rows, float gap)
    {
        return Math.Min(space.Width / (cols + .5f) - gap, (space.Height - (rows - 1) * gap * .87f) / (rows * .75f + .25f) / Tall);
    }

    // Lays the cells out in the middle of the space.
    public void Set(RectangleF space, int cols, int rows, float wide, float gap)
    {
        Cols = cols; Rows = rows; Wide = wide; Gap = gap;
        High = wide * Tall;
        float width = (cols + .5f) * (wide + gap) - gap, height = High * .25f + rows * High * .75f + (rows - 1) * gap * .87f;
        // On whole pixels: a kept picture is then copied as it is, where a place between pixels has every frame work it out anew.
        Block = new RectangleF((float)Math.Round(space.X + (space.Width - width) / 2), (float)Math.Round(space.Y + (space.Height - height) / 2), width, height);
    }

    // The middle of a cell, counted from the block's corner.
    public PointF Center(int i)
    {
        int row = i / Cols, col = i % Cols;
        return new PointF(Wide / 2 + col * (Wide + Gap) + (row % 2) * (Wide + Gap) / 2, High / 2 + row * (High * .75f + Gap * .87f));
    }

    public static PointF[] Hex(PointF c, float r)
    {
        float x = r * .866f, y = r / 2;
        return new[] { new PointF(c.X, c.Y - r), new PointF(c.X + x, c.Y - y), new PointF(c.X + x, c.Y + y),
            new PointF(c.X, c.Y + r), new PointF(c.X - x, c.Y + y), new PointF(c.X - x, c.Y - y) };
    }

    public static void Fill(Graphics g, Color c, PointF[] shape) { using (var b = new SolidBrush(c)) g.FillPolygon(b, shape); }

    public static Color HeatAt(double t, double alpha)
    {
        t = Math.Max(0, Math.Min(1, t));
        int i = 1;
        while (i < HeatStops.Length - 1 && HeatStops[i] < t) i++;
        double f = (t - HeatStops[i - 1]) / (HeatStops[i] - HeatStops[i - 1]);
        Color a = HeatColors[i - 1], b = HeatColors[i];
        return Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, alpha))), (int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
    }

    static readonly Color Dark = Color.FromArgb(30, 110, 60), Green = Color.FromArgb(60, 185, 95), Bright = Color.FromArgb(200, 255, 212);

    // The glow of a filling comb, from .3 to .86 like the heat: green where a file comes.
    public static Color GlowAt(Fills what, double t, double alpha)
    {
        if (what == Fills.Load) return HeatAt(t, alpha);
        t = Math.Max(0, Math.Min(1, (t - .3) / .56));
        Color a = t < .6 ? Dark : Green, b = t < .6 ? Green : Bright;
        double f = t < .6 ? t / .6 : (t - .6) / .4;
        return Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, alpha))), (int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
    }

    // A cell that is filled. The check of a file runs over the green of its download, so it has to stand out from that:
    // lighter on a dark ground, darker on a light one.
    public static Color FullOf(Fills what, bool light)
    {
        return what == Fills.Check ? light ? Color.FromArgb(20, 115, 55) : Color.FromArgb(150, 235, 170) : Green;
    }
}

// A comb that fills up column by column, from the left, and glows where it grows.
class CombFill
{
    float filled, pulse;                    // the share that is drawn, and the time for the edge's glow

    public float Filled { get { return filled; } }

    public void Start(float share) { filled = share; }

    // Moves on by dt seconds. The share is only known now and then, and the comb moves evenly in between.
    public void Step(float share, float dt)
    {
        filled += (share - filled) * (1 - (float)Math.Exp(-dt / .5));
        if (Math.Abs(share - filled) < .002) filled = share;
        pulse += dt;
    }

    // How many columns behind the edge still glow.
    public static float Band(Comb comb) { return Math.Max(2.5f, comb.Cols * .04f); }

    // Where a cell comes in the order of filling, in columns: a column is full when its last row is.
    static float Place(Comb comb, int i) { return i % comb.Cols + (i / comb.Cols + 1f) / comb.Rows; }

    public bool Has(Comb comb, int i) { return Place(comb, i) <= filled * comb.Cols; }

    // How much a cell glows: 1 at the edge, 0 a few columns behind it, before it, and once all is full.
    public float Glow(Comb comb, int i)
    {
        float behind = filled * comb.Cols - Place(comb, i);
        return filled >= 1 || behind < 0 ? 0 : Math.Max(0, 1 - behind / Band(comb)) * (.82f + .18f * (float)Math.Sin(pulse * 5));
    }

    // Cells whose glow does not reach into clip are left out. light: on a light ground.
    public void Paint(Graphics g, Comb comb, Color cell, RectangleF clip, Fills what = Fills.Load, bool light = false)
    {
        float r = comb.High / 2;
        clip.Offset(-comb.Block.X, -comb.Block.Y);
        clip.Inflate(comb.High, comb.High);
        var state = g.Save();
        g.TranslateTransform(comb.Block.X, comb.Block.Y);
        using (var empty = new SolidBrush(what == Fills.Check ? Color.FromArgb(120, Comb.FullOf(Fills.Get, light)) : Color.FromArgb(26, cell)))
        using (var full = new SolidBrush(what == Fills.Load ? Color.FromArgb(104, cell) : Color.FromArgb(what == Fills.Get ? 120 : 175, Comb.FullOf(what, light))))
            for (int i = 0; i < comb.Rows * comb.Cols; i++)
            {
                PointF c = comb.Center(i);
                if (!clip.Contains(c)) continue;
                if (!Has(comb, i)) { g.FillPolygon(empty, Comb.Hex(c, r)); continue; }
                g.FillPolygon(full, Comb.Hex(c, r));
                Shine(g, comb, c, Glow(comb, i), what);
            }
        g.Restore(state);
    }

    public static void Shine(Graphics g, Comb comb, PointF c, float glow, Fills what)
    {
        if (glow <= 0) return;
        if (glow > .5f) Comb.Fill(g, Comb.GlowAt(what, .3 + .56 * glow, (glow - .5) * .3), Comb.Hex(c, comb.High));
        Comb.Fill(g, Comb.GlowAt(what, .3 + .56 * glow, glow), Comb.Hex(c, comb.High / 2 * .96f));
    }
}

// A progress bar made of the honeycomb, for any window: set Share. It moves by itself while something is under way, and rests
// at 0 and when it is full.
class CombBar : Control
{
    const int Rows = 3;
    readonly Comb comb = new Comb();
    readonly CombFill fill = new CombFill();
    readonly System.Windows.Forms.Timer frames = new System.Windows.Forms.Timer { Interval = 80 };
    readonly Color cell = Application.IsDarkModeEnabled ? Comb.Cell : Color.FromArgb(70, 82, 94);
    float share;
    Fills what;
    int lastFrame;

    public CombBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        frames.Tick += (s, e) => Animate();
    }

    // Named before the share that belongs to it.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Fills What
    {
        get { return what; }
        set { if (value != what) { what = value; Invalidate(); } }
    }

    // From 0 to 1. More is reached smoothly, less at once: that is another job, or the next part of one.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Share
    {
        get { return share; }
        set
        {
            value = value > 0 ? Math.Min(1, value) : 0;
            if (value == share) return;
            if (value < share) { fill.Start(value); Invalidate(); }
            share = value;
            if (share == 0) frames.Stop();
            else if (!frames.Enabled) { lastFrame = Environment.TickCount; frames.Start(); }
        }
    }

    void Animate()
    {
        int now = Environment.TickCount;
        float dt = Math.Max(0, Math.Min(.25f, (now - lastFrame) / 1000f)), before = fill.Filled;
        lastFrame = now;
        fill.Step(share, dt);
        if (fill.Filled >= 1) { frames.Stop(); Invalidate(); return; }
        // Only the part that changes is drawn again: the glowing edge, and what was filled since the last frame.
        float step = comb.Wide + comb.Gap, left = comb.Block.X + (before * comb.Cols - CombFill.Band(comb) - 2) * step, right = comb.Block.X + (fill.Filled * comb.Cols + 3) * step;
        Invalidate(Rectangle.Ceiling(RectangleF.FromLTRB(left, 0, right, Height)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float scale = DeviceDpi / 96f, gap = Math.Max(1, scale), room = 3 * scale;      // room: for the glow around the cells
        var space = RectangleF.Inflate(ClientRectangle, -1, -room);
        float wide = Comb.Widest(new SizeF(float.MaxValue, space.Height), 1, Rows, gap);
        if (wide < 2 || space.Width < 4 * wide) return;
        // As many cells as reach from one end to the other.
        int cols = (int)Math.Ceiling((space.Width + gap) / (wide + gap) - .5f);
        comb.Set(space, cols, Rows, (space.Width + gap) / (cols + .5f) - gap, gap);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        fill.Paint(e.Graphics, comb, cell, e.ClipRectangle, what, !Application.IsDarkModeEnabled);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) frames.Dispose();
        base.Dispose(disposing);
    }
}
