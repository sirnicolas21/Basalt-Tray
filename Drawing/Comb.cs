using System;
using System.Drawing;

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
        Block = new RectangleF((float)Math.Round(space.X + (space.Width - width) / 2), (float)Math.Round(space.Y + (space.Height - height) / 2), width, height);
    }

    // The middle of a cell, counted from the block's corner.
    public PointF Center(int i)
    {
        int row = i / Cols, col = i % Cols;
        return new PointF(Wide / 2 + col * (Wide + Gap) + (row % 2) * (Wide + Gap) / 2, High / 2 + row * (High * .75f + Gap * .87f));
    }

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

    // The colours of a cell that is still empty, and of one that is filled. cell: the comb's own.
    public static Color Empty(Fills what, Color cell, bool light) { return what == Fills.Check ? Color.FromArgb(120, Comb.FullOf(Fills.Get, light)) : Color.FromArgb(26, cell); }
    public static Color Full(Fills what, Color cell, bool light) { return what == Fills.Load ? Color.FromArgb(104, cell) : Color.FromArgb(what == Fills.Get ? 120 : 175, Comb.FullOf(what, light)); }
}
