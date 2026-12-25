using System;
using System.Drawing;
using System.Windows.Forms;

// A square honeycomb with lights that fall down its columns and leave a trail that cools. For the About window.
class CombRain : Control
{
    const int Cols = 13, Rows = 15;
    const float Trail = 7;                  // how many cells a light leaves warm behind it

    readonly Comb comb = new Comb();
    readonly Random random = new Random();
    readonly System.Windows.Forms.Timer frames = new System.Windows.Forms.Timer { Interval = 50 };
    // Two lights in each column, so that it is seldom dark for long: where each is, in rows, and how fast it falls.
    readonly float[] at = new float[Cols * 2], speed = new float[Cols * 2];
    int lastFrame;

    public CombRain()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        BackColor = Color.FromArgb(15, 17, 21);
        AccessibleRole = AccessibleRole.Graphic;
        for (int i = 0; i < at.Length; i++) { Drop(i); at[i] = random.NextSingle() * (Rows + Trail) * 2 - Rows; }
        frames.Tick += (s, e) => Animate();
    }

    void Drop(int i)
    {
        at[i] = -1 - random.NextSingle() * Rows;
        speed[i] = 4 + random.NextSingle() * 7;
    }

    // It moves only while it can be seen.
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        lastFrame = Environment.TickCount;
        frames.Enabled = Visible;
    }

    void Animate()
    {
        int now = Environment.TickCount;
        float dt = Math.Max(0, Math.Min(.2f, (now - lastFrame) / 1000f));
        lastFrame = now;
        for (int i = 0; i < at.Length; i++)
        {
            at[i] += speed[i] * dt;
            if (at[i] - Trail > Rows) Drop(i);
        }
        Invalidate();
    }

    // How hot a cell is: 1 where a light is, and less the longer ago it passed.
    float Heat(int col, int row)
    {
        float most = 0;
        for (int k = 0; k < 2; k++)
        {
            float behind = at[col * 2 + k] - row;
            if (behind >= 0 && behind < Trail) most = Math.Max(most, 1 - behind / Trail);
        }
        return most;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float scale = DeviceDpi / 96f, gap = Math.Max(1, 1.5f * scale);
        RectangleF space = RectangleF.Inflate(ClientRectangle, -8 * scale, -8 * scale);
        float wide = Comb.Widest(space.Size, Cols, Rows, gap);
        if (wide < 2) return;
        comb.Set(space, Cols, Rows, wide, gap);
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TranslateTransform(comb.Block.X, comb.Block.Y);
        using (var rest = new SolidBrush(Color.FromArgb(24, Comb.Cell)))
            for (int i = 0; i < Rows * Cols; i++)
            {
                PointF c = comb.Center(i);
                float heat = Heat(i % Cols, i / Cols);
                g.FillPolygon(rest, Comb.Hex(c, comb.High / 2));
                if (heat <= 0) continue;
                if (heat > .8f) Comb.Fill(g, Comb.HeatAt(.7, (heat - .8) * 1.2), Comb.Hex(c, comb.High * .8f));
                Comb.Fill(g, Comb.HeatAt(.25 + .7 * heat * heat, .15 + heat), Comb.Hex(c, comb.High / 2));
            }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) frames.Dispose();
        base.Dispose(disposing);
    }
}
