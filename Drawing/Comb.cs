using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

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
    Disc disc;                              // null for one of rows
    public int Count { get { return disc != null ? disc.Cells.Length : Rows * Cols; } }

    // The cells of a round comb, counted from its middle, with the space from one cell to the next as 1.
    sealed class Disc
    {
        public PointF[] Cells, Hole;        // row by row, and the ones that are left out in the middle
        public float[] Turn;                // where each comes when the comb fills up, from 0 to 1: from the rim inward
        public float Reach;                 // how far out the farthest is
        static readonly Dictionary<int, Disc> known = new Dictionary<int, Disc>();

        public static Disc Of(int count)
        {
            lock (known)
            {
                Disc d;
                if (known.TryGetValue(count, out d)) return d;
                if (known.Count > 8) known.Clear();
                known[count] = d = new Disc(count);
                return d;
            }
        }

        Disc(int count)
        {
            // Cells that are equally far from the middle make a ring, and only whole rings are round. The hole is the smallest
            // of 7 cells or more with which the count ends with a whole ring: that is 7 for Basalt's 576.
            int most = (int)Math.Sqrt((count + 80) / 3.0) + 6;
            var all = new List<(int Far, int Col, int Row)>();
            for (int row = -most; row <= most; row++)
                for (int col = -most; col <= most; col++) all.Add((col * col + col * row + row * row, col, row));
            all = all.OrderBy(c => c.Far).ThenBy(c => Math.Atan2(c.Col + c.Row / 2.0, -c.Row)).ToList();
            Func<int, bool> whole = n => all[n - 1].Far != all[n].Far;
            int hole = Enumerable.Range(7, Math.Max(1, count / 8)).FirstOrDefault(h => whole(h) && whole(h + count));
            if (hole == 0) hole = 7;
            Hole = all.Take(hole).Select(At).ToArray();
            // From the rim to the middle: the last cells to come lie around the light, where it shows that some are still missing.
            var used = all.Skip(hole).Take(count).Select((c, i) => (c, Turn: (float)(count - i) / count)).OrderBy(c => c.c.Row).ThenBy(c => c.c.Col).ToArray();
            Cells = used.Select(c => At(c.c)).ToArray();
            Turn = used.Select(c => c.Turn).ToArray();
            Reach = (float)Math.Sqrt(all[hole + count - 1].Far);
        }

        static PointF At((int Far, int Col, int Row) c) { return new PointF(c.Col + c.Row / 2f, c.Row * .8660254f); }
    }

    // Lays this many cells out as a disc with a small hole.
    public void SetRound(PointF middle, float radius, int count, float gap)
    {
        disc = Disc.Of(count);
        float step = radius / (disc.Reach + .5774f);
        Gap = gap;
        Wide = step - gap;
        High = Wide * Tall;
        Cols = Math.Max(1, (int)Math.Round(disc.Reach));       // how many cells it grows outward
        Rows = 1;
        Block = new RectangleF(middle.X - radius, middle.Y - radius, 2 * radius, 2 * radius);
    }

    // The middles of the cells that a round comb leaves out.
    public IEnumerable<PointF> Hole { get { return disc == null ? new PointF[0] : disc.Hole.Select(OnDisc); } }
    PointF OnDisc(PointF c) { return new PointF(Block.Width / 2 + c.X * (Wide + Gap), Block.Height / 2 + c.Y * (Wide + Gap)); }

    // Where a cell comes in the order of filling, in columns: a column is full when its last row is. A round one fills from its rim to its middle.
    public float Turn(int i) { return disc != null ? disc.Turn[i] * Cols : i % Cols + (i / Cols + 1f) / Rows; }

    // The widest cell with which this many fit in the space.
    public static float Widest(SizeF space, int cols, int rows, float gap)
    {
        return Math.Min(space.Width / (cols + .5f) - gap, (space.Height - (rows - 1) * gap * .87f) / (rows * .75f + .25f) / Tall);
    }

    // Lays the cells out in the middle of the space.
    public void Set(RectangleF space, int cols, int rows, float wide, float gap)
    {
        disc = null;
        Cols = cols; Rows = rows; Wide = wide; Gap = gap;
        High = wide * Tall;
        float width = (cols + .5f) * (wide + gap) - gap, height = High * .25f + rows * High * .75f + (rows - 1) * gap * .87f;
        Block = new RectangleF((float)Math.Round(space.X + (space.Width - width) / 2), (float)Math.Round(space.Y + (space.Height - height) / 2), width, height);
    }

    // The middle of a cell, counted from the block's corner.
    public PointF Center(int i)
    {
        if (disc != null) return OnDisc(disc.Cells[i]);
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

    public bool Has(Comb comb, int i) { return comb.Turn(i) <= filled * comb.Cols; }

    // How much a cell glows: 1 at the edge, 0 a few columns behind it, before it, and once all is full.
    public float Glow(Comb comb, int i)
    {
        float behind = filled * comb.Cols - comb.Turn(i);
        return filled >= 1 || behind < 0 ? 0 : Math.Max(0, 1 - behind / Band(comb)) * (.82f + .18f * (float)Math.Sin(pulse * 5));
    }

    // The colours of a cell that is still empty, and of one that is filled. cell: the comb's own.
    public static Color Empty(Fills what, Color cell, bool light) { return what == Fills.Check ? Color.FromArgb(120, Comb.FullOf(Fills.Get, light)) : Color.FromArgb(26, cell); }
    public static Color Full(Fills what, Color cell, bool light) { return what == Fills.Load ? Color.FromArgb(104, cell) : Color.FromArgb(what == Fills.Get ? 120 : 175, Comb.FullOf(what, light)); }
}
