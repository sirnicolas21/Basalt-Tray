using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PointF = System.Drawing.PointF;

namespace Ui
{
    // A sheet that the cells of a honeycomb are put on, as pixels. As shapes, WPF would work out the edges of each one again at
    // every frame, on the processor, and that runs experts too. Here a cell is a stamp, which is made once.
    sealed class Cells
    {
        int left, top, wide, high;              // where the sheet is and its size, in pixels
        double scale;
        PointF corner;                          // the comb's
        int[] pixels = Array.Empty<int>();      // the colours are multiplied by the alpha, as WPF has them
        WriteableBitmap picture;

        // An empty sheet for this comb, with room for the glow around it.
        public void Start(Comb comb, double scale)
        {
            System.Drawing.RectangleF b = comb.Block;
            corner = b.Location;
            this.scale = scale;
            left = (int)Math.Floor((b.X - comb.High) * scale);
            top = (int)Math.Floor((b.Y - comb.High) * scale);
            Fit((int)Math.Ceiling((b.Right + comb.High) * scale) - left, (int)Math.Ceiling((b.Bottom + comb.High) * scale) - top);
            Array.Clear(pixels);
        }

        // Begins with what is on another one.
        public void Start(Cells under)
        {
            corner = under.corner;
            scale = under.scale;
            left = under.left;
            top = under.top;
            Fit(under.wide, under.high);
            under.pixels.CopyTo(pixels, 0);
        }

        void Fit(int w, int h)
        {
            if (w == wide && h == high) return;
            wide = w;
            high = h;
            pixels = new int[w * h];
        }

        // middle: counted from the comb's corner. r: from there to its upper end. hole: the same of what is left out of it.
        public void Add(System.Drawing.Color c, PointF middle, float r, double hole = 0)
        {
            if (c.A < 4) return;
            double x = (corner.X + middle.X) * scale - left, y = (corner.Y + middle.Y) * scale - top;
            int px = (int)Math.Floor(x), py = (int)Math.Floor(y);
            Stamp s = Stamp.Of(r * scale, hole * scale, x - px, y - py);
            px -= s.Reach;
            py -= s.Reach;
            uint rb = (uint)(c.R * c.A / 255 << 16 | c.B * c.A / 255), ag = (uint)(c.A << 16 | c.G * c.A / 255);
            int from = Math.Max(0, -px), to = Math.Min(s.Size, wide - px);
            for (int j = Math.Max(0, -py), end = Math.Min(s.Size, high - py); j < end; j++)
            {
                int at = (py + j) * wide + px;
                for (int i = from; i < to; i++)
                {
                    uint cover = s.Cover[j * s.Size + i];
                    if (cover == 0) continue;
                    uint a = ag * cover >> 8 & 0xFF00FF, b = rb * cover >> 8 & 0xFF00FF, less = a >> 16, under = (uint)pixels[at + i];
                    less = 256 - less - (less >> 7);
                    pixels[at + i] = (int)(b + ((under & 0xFF00FF) * less >> 8 & 0xFF00FF) | (a << 8) + ((under >> 8 & 0xFF00FF) * less & 0xFF00FF00));
                }
            }
        }

        // Puts the sheet where its comb is.
        public void Draw(DrawingContext g)
        {
            if (wide <= 0 || high <= 0) return;
            if (picture == null || picture.PixelWidth != wide || picture.PixelHeight != high) picture = new WriteableBitmap(wide, high, 96, 96, PixelFormats.Pbgra32, null);
            picture.WritePixels(new Int32Rect(0, 0, wide, high), pixels, wide * 4, 0);
            g.DrawImage(picture, new Rect(left / scale, top / scale, wide / scale, high / scale));
        }

        // A comb that fills up, without its glow.
        public void Fill(Comb comb, CombFill fill, System.Drawing.Color cell, Fills what, bool light)
        {
            System.Drawing.Color empty = CombFill.Empty(what, cell, light), full = CombFill.Full(what, cell, light);
            for (int i = 0; i < comb.Rows * comb.Cols; i++) Add(fill.Has(comb, i) ? full : empty, comb.Center(i), comb.High / 2);
        }

        // Its glow. The wide ones first, so that they lie under the others.
        public void Glow(Comb comb, CombFill fill, Fills what)
        {
            foreach (bool wide in new[] { true, false })
                for (int i = 0; i < comb.Rows * comb.Cols; i++)
                {
                    float glow = fill.Glow(comb, i);
                    if (glow <= (wide ? .5f : 0)) continue;
                    Add(Comb.GlowAt(what, .3 + .56 * glow, wide ? (glow - .5) * .3 : glow), comb.Center(i), wide ? comb.High : comb.High / 2 * .96f);
                }
        }

        public static SolidColorBrush Frozen(System.Drawing.Color c)
        {
            var b = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        // How much of each pixel a cell covers, from 0 to 256.
        sealed class Stamp
        {
            static readonly Dictionary<(int, int, int, int), Stamp> made = new Dictionary<(int, int, int, int), Stamp>();

            public int Reach, Size;             // from its first pixel to the one with its middle, and all of them
            public ushort[] Cover;

            // x, y: where in its pixel the middle is. A quarter of a pixel is near enough.
            public static Stamp Of(double r, double hole, double x, double y)
            {
                var key = ((int)Math.Round(r * 16), (int)Math.Round(hole * 16), (int)(x * 4), (int)(y * 4));
                Stamp s;
                if (made.TryGetValue(key, out s)) return s;
                if (made.Count > 2000) made.Clear();        // a window that is made larger has other cells at every step
                s = new Stamp { Reach = (int)Math.Ceiling(r) + 1 };
                s.Size = 2 * s.Reach + 1;
                var sum = new double[s.Size * s.Size];
                s.Lay(sum, r, 1, (key.Item3 + .5) / 4, (key.Item4 + .5) / 4);
                if (hole > 0) s.Lay(sum, hole, -1, (key.Item3 + .5) / 4, (key.Item4 + .5) / 4);
                s.Cover = Array.ConvertAll(sum, v => (ushort)Math.Round(256 * Math.Max(0, Math.Min(1, v))));
                return made[key] = s;
            }

            // In eight lines to a pixel, each with its exact ends.
            void Lay(double[] sum, double r, int sign, double x, double y)
            {
                const int Lines = 8;
                for (int j = 0; j < Size * Lines; j++)
                {
                    double off = Math.Abs((j + .5) / Lines - Reach - y), half = Math.Min(r * .8660254, (r - off) * 1.7320508);
                    if (half <= 0) continue;
                    double a = Reach + x - half, b = Reach + x + half;
                    for (int i = (int)a; i < b; i++) sum[j / Lines * Size + i] += sign * (Math.Min(b, i + 1) - Math.Max(a, i)) / Lines;
                }
            }
        }
    }
}
