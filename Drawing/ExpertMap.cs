using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

// The expert map of Basalt's web page, laid out in rows of cells: a few wide ones for the overlay's two-line bar, more in the
// servers window. The colours and the heat follow
// drawExpertMap and actFrame in serve/web/app.js. Fewer frames than the page: the CPU also runs experts.
class ExpertMap
{
    // One answer of /metrics. The server spreads all experts over 576 cells.
    public class Sample
    {
        public int[] Tier;                  // 0 VRAM, 1 another card, 2 RAM, 3 file
        public double[] Rate, Recent;       // lookups a second, and recent lookups that fade
        public double Vram = double.NaN;    // share of the last request's lookups
        public double Best;                 // tokens a second of the fastest request
    }

    static readonly Color[] TierColors = { Comb.Cell, Color.FromArgb(154, 134, 224), Color.FromArgb(18, 22, 26), Color.FromArgb(240, 180, 40) };

    readonly Random random = new Random();
    Sample sample;
    int[] tier = new int[0];
    double[] rate = new double[0], recent = new double[0];
    float[] heat = new float[0], spark = new float[0];
    double low, span = 1, sum;
    // the layout
    readonly Comb comb = new Comb();
    int merge;                              // how many of the server's cells make one here
    string layoutFor;
    Bitmap still;                           // the cells without their heat, redrawn once per sample
    // While the model loads the server has no map yet: the cells then fill up with the share that is loaded.
    double load = -1;                       // 0 to 1, or -1 when nothing loads
    readonly CombFill fill = new CombFill();
    long holdUntil;                         // a full comb waits for the first map until then
    int cells = 576;                        // as many as the last map had
    // A file that is downloaded or checked meanwhile fills the same cells with green, from the left. Over a map only their
    // resting colour changes, and the experts' heat shows on top as ever.
    double fetch = -1;                      // 0 to 1, or -1 when no file comes
    Fills fetching;                         // Get or Check
    readonly CombFill got = new CombFill();
    float gotBefore;                        // how far it was drawn a frame ago
    int stillFor;                           // how much green the kept picture has

    public bool HasData { get { return sample != null; } }
    public bool Loading { get { return load >= 0; } }
    public bool Fetching { get { return fetch >= 0; } }
    bool Bare { get { return load >= 0 || sample == null; } }       // the cells are only there to be filled
    public double Vram { get { return sample == null || Loading ? double.NaN : sample.Vram; } }

    // share: 0 to 1 of the model that is loaded.
    public void Load(double share)
    {
        if (load < 0) { fill.Start(0); layoutFor = null; }
        load = Math.Max(0, Math.Min(1, share));
        holdUntil = 0;
    }

    // keep: the model is loaded, so the full comb stays for the moment until its map comes. This is said at every look:
    // the moment is counted from the first time, or a model without a map would keep its comb for good.
    public void EndLoad(bool keep)
    {
        if (load < 0) return;
        if (!keep) { load = -1; layoutFor = null; }
        else if (holdUntil == 0) { load = 1; holdUntil = Environment.TickCount64 + 8000; }
    }

    // share: 0 to 1 of the file, or -1 when that is over. While a model loads, its own filling is what shows.
    // True when all of it is to be drawn again.
    public bool Fetch(double share, bool check)
    {
        bool was = fetch >= 0;
        if (share < 0)
        {
            fetch = -1;
            if (was) { layoutFor = null; Release(); }
            return was;
        }
        share = Math.Min(1, share);
        Fills now = check ? Fills.Check : Fills.Get;
        bool anew = !was || now != fetching || share < fetch - .001;
        if (anew) { got.Start(0); gotBefore = 0; Release(); }
        if (!was) layoutFor = null;
        fetching = now;
        fetch = share;
        return anew;
    }

    // Lets go of the picture that is kept between frames, when the map is used no more.
    public void Release()
    {
        if (still != null) still.Dispose();
        still = null;
    }

    // Null when the server has no map: no model loaded yet, or one without experts.
    public static Sample Read(string json)
    {
        Dictionary<string, object> d = Json.Object(json);
        var map = Value(d, "experts_map") as Dictionary<string, object>;
        if (map == null || Value(map, "kind") as string != "experts") return null;
        var s = new Sample { Tier = Numbers(map, "tier", 3).Select(v => (int)v).ToArray(), Rate = Numbers(map, "routed", 1e9), Recent = Numbers(map, "recent", 1e9) };
        // Basalt sends 576 cells. Far more than that is no map of its.
        if (s.Tier.Length == 0 || s.Tier.Length > 4096 || s.Rate.Length != s.Tier.Length || s.Recent.Length != s.Tier.Length) return null;
        var requests = Value(d, "requests") as List<object>;
        var last = requests == null || requests.Count == 0 ? null : requests[0] as Dictionary<string, object>;
        object hit = Value(last, "hit_rate"), other = Value(last, "pcie_share");
        if (hit != null) s.Vram = Plain(hit, 1) * (1 - Plain(other, 1));
        var best = Value(Value(d, "best") as Dictionary<string, object>, "decode") as Dictionary<string, object>;
        s.Best = Plain(Value(best, "tok_s"), 1e6);
        return s;
    }

    static object Value(Dictionary<string, object> d, string key)
    {
        object v;
        return d != null && d.TryGetValue(key, out v) ? v : null;
    }

    // A number of the answer, from 0 to most. Anything else counts as 0: the drawing relies on plain numbers,
    // and the answer may be another PC's.
    static double Plain(object v, double most)
    {
        double d = v is int ? (int)v : v is long ? (long)v : v is double ? (double)v : 0;
        return d > 0 ? Math.Min(most, d) : 0;
    }

    static double[] Numbers(Dictionary<string, object> d, string key, double most)
    {
        var a = Value(d, key) as List<object>;
        return a == null ? new double[0] : a.Select(v => Plain(v, most)).ToArray();
    }

    public void Show(Sample s)
    {
        if (s == null || sample == null || s.Tier.Length != sample.Tier.Length) layoutFor = null;
        sample = s;
        if (s != null)
        {
            cells = s.Tier.Length;
            if (load >= 0) { load = -1; layoutFor = null; }     // the map takes the place of the comb that filled up
        }
        if (layoutFor != null && comb.Cols > 0) Take();      // no columns: it did not fit, so there is nothing to fill
    }

    // Finds the most cells that are still readable in this space. False when there is no room.
    // most: the most rows of cells. The overlay's bar is low and wide, a window has room for more.
    // widest: the widest that a cell gets, or 0 for no limit. A large window would else have every frame fill a large picture.
    public bool Place(RectangleF space, float scale, int most = 8, float widest = 0)
    {
        if (sample == null && load < 0 && fetch < 0 || space.Width <= 0) return false;
        int count = Bare ? cells : sample.Tier.Length;
        string key = space + "|" + scale + "|" + most + "|" + widest + "|" + count + (Bare ? "|bare" : "");
        if (key == layoutFor) return comb.Cols > 0;
        layoutFor = key;
        comb.Cols = 0;
        float gap = Math.Max(1, scale);
        foreach (int m in new[] { 1, 2, 3, 4, 6 })
        {
            if (count % m != 0) continue;
            int n = count / m, rows = 0;
            float best = 0;
            for (int r = 2; r <= most; r++)
            {
                if (n % r != 0) continue;
                float size = Comb.Widest(space.Size, n / r, r, gap);
                if (size <= best) continue;
                best = size;
                rows = r;
            }
            if (best < 5.5f * scale) continue;
            merge = m;
            comb.Set(space, n / rows, rows, widest > 0 ? Math.Min(best, widest) : best, gap);
            break;
        }
        if (comb.Cols == 0) return false;
        if (!Bare) Take();
        return true;
    }

    // Where it draws, with the glow around it.
    public Rectangle Area { get { return Rectangle.Ceiling(RectangleF.Inflate(comb.Block, comb.High, comb.High)); } }
    // What of that changes from one frame to the next. A download can take hours, so without a map only its edge is drawn again.
    public Rectangle Moving
    {
        get
        {
            if (load >= 0 || sample != null || fetch < 0 || got.Filled >= 1) return Area;
            float step = comb.Wide + comb.Gap, from = comb.Block.X + (gotBefore * comb.Cols - CombFill.Band(comb) - 2) * step, to = comb.Block.X + (got.Filled * comb.Cols + 3) * step;
            Rectangle all = Area;
            return Rectangle.Intersect(all, Rectangle.Ceiling(RectangleF.FromLTRB(from, all.Top, to, all.Bottom)));
        }
    }
    public float Left { get { return comb.Block.Left; } }

    // Joins neighbouring cells to the drawn number. A joined cell has the home of its busiest part.
    void Take()
    {
        int n = comb.Rows * comb.Cols;
        if (heat.Length != n) { heat = new float[n]; spark = new float[n]; }
        tier = new int[n]; rate = new double[n]; recent = new double[n];
        for (int i = 0; i < n; i++)
        {
            double top = -1;
            for (int k = i * merge; k < (i + 1) * merge; k++)
            {
                rate[i] += Math.Max(0, sample.Rate[k]);
                recent[i] += Math.Max(0, sample.Recent[k]);
                if (sample.Recent[k] > top) { top = sample.Recent[k]; tier[i] = Math.Max(0, Math.Min(3, sample.Tier[k])); }
            }
        }
        // A cell glows for being busier than most, not for being used at all.
        double[] all = rate.OrderBy(v => v).ToArray();
        low = all[(int)(n * .3)];
        span = Math.Max(1, all[Math.Min(n - 1, (int)(n * .97))] - low);
        sum = all.Sum();
        if (still != null) still.Dispose();
        still = null;
    }

    double Target(int i) { return Math.Min(1, Math.Max(0, rate[i] - low) / span); }

    // Moves the heat on by dt seconds. False once everything is cold, and no file fills the cells.
    public bool Step(float dt)
    {
        bool filling = fetch >= 0 && !(got.Filled >= 1 && gotBefore >= 1);
        if (fetch >= 0) { gotBefore = got.Filled; got.Step((float)fetch, dt); }
        if (load >= 0)
        {
            if (holdUntil != 0 && Environment.TickCount64 > holdUntil) { load = -1; layoutFor = null; return filling; }      // no map came
            fill.Step((float)load, dt);
            return true;
        }
        if (sample == null || comb.Cols == 0) return filling;
        float up = 1 - (float)Math.Exp(-dt / .25), down = 1 - (float)Math.Exp(-dt / 1.4), fade = (float)Math.Exp(-dt / .28);
        double sparks = sum > 0 ? Math.Min(1, 70 / sum) : 0;      // about 70 a second in all
        bool busy = sum > 0 || filling;
        for (int i = 0; i < heat.Length; i++)
        {
            float t = (float)Target(i);
            heat[i] += (t - heat[i]) * (t > heat[i] ? up : down);
            spark[i] = random.NextDouble() < rate[i] * sparks * dt ? 1 : spark[i] * fade;
            if (heat[i] > .01f || spark[i] > .01f) busy = true;
        }
        return busy;
    }

    void DrawStill()
    {
        // In the form that the screen has, so that each frame copies it without working it out anew.
        still = new Bitmap((int)Math.Ceiling(comb.Block.Width) + 2, (int)Math.Ceiling(comb.Block.Height) + 2, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        double middle = recent.OrderBy(v => v).ElementAt(recent.Length / 2);
        if (middle <= 0) middle = 1;
        using (var g = Graphics.FromImage(still))
        using (var edge = new Pen(Color.FromArgb(86, 97, 108), Math.Max(.8f, comb.Gap * .8f)))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (int i = 0; i < tier.Length; i++)
            {
                double alpha = .14 + .26 * (1 - Math.Exp(-recent[i] / middle / 6));
                PointF c = comb.Center(i);
                bool has = fetch >= 0 && got.Has(comb, i), green = has || fetch >= 0 && fetching == Fills.Check;
                Color rest = green ? Color.FromArgb((int)(255 * (.2 + alpha)), Comb.FullOf(has ? fetching : Fills.Get, false)) : Color.FromArgb((int)(255 * alpha), TierColors[tier[i]]);
                Comb.Fill(g, rest, Comb.Hex(c, comb.High / 2));
                if (tier[i] >= 2) g.DrawPolygon(edge, Comb.Hex(c, comb.High / 2 - edge.Width / 2));     // off the GPU: an outline
            }
        }
    }

    public void Paint(Graphics g)
    {
        if (comb.Cols == 0) return;
        if (load >= 0) { fill.Paint(g, comb, Comb.Cell, g.ClipBounds); return; }
        if (sample == null) { if (fetch >= 0) got.Paint(g, comb, Comb.Cell, g.ClipBounds, fetching); return; }
        int green = fetch < 0 ? 0 : (int)(got.Filled * heat.Length);
        if (green != stillFor) { Release(); stillFor = green; }
        if (still == null) DrawStill();
        var state = g.Save();
        g.TranslateTransform(comb.Block.X, comb.Block.Y);
        g.DrawImage(still, 0, 0, still.Width, still.Height);
        for (int i = 0; i < heat.Length; i++)
        {
            float v = Math.Max(heat[i], spark[i] * .9f);
            PointF c = comb.Center(i);
            if (fetch >= 0) CombFill.Shine(g, comb, c, got.Glow(comb, i), fetching);
            if (v < .04f) continue;
            double t = .3 + .56 * Math.Min(1, heat[i] + spark[i] * .45);
            if (v > .5f) Comb.Fill(g, Comb.HeatAt(t, (v - .5) * .3), Comb.Hex(c, comb.High));
            Comb.Fill(g, Comb.HeatAt(t, v * 1.15), Comb.Hex(c, comb.High / 2 * .96f));
            if (spark[i] > .3f) Comb.Fill(g, Comb.HeatAt(.9, (spark[i] - .3) * .8), Comb.Hex(c, comb.High / 4));
        }
        g.Restore(state);
    }
}
