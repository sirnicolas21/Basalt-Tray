using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ui
{
    // A square honeycomb with lights that fall down its columns and leave a trail that cools. For the About window.
    public class CombRain : FrameworkElement
    {
        const int Cols = 13, Rows = 15;
        const float Trail = 7;                  // how many cells a light leaves warm behind it

        readonly Comb comb = new Comb();
        readonly Cells sheet = new Cells();
        readonly Random random = new Random();
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        // Two lights in each column, so that it is seldom dark for long: where each is, in rows, and how fast it falls.
        readonly float[] at = new float[Cols * 2], speed = new float[Cols * 2];
        static readonly Brush ground = Cells.Frozen(System.Drawing.Color.FromArgb(15, 17, 21));
        static readonly System.Drawing.Color rest = System.Drawing.Color.FromArgb(24, Comb.Cell);
        int lastFrame;

        public CombRain()
        {
            for (int i = 0; i < at.Length; i++) { Fall(i); at[i] = random.NextSingle() * (Rows + Trail) * 2 - Rows; }
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            frames.Tick += (s, e) => Animate();
            // It moves only while it can be seen.
            IsVisibleChanged += (s, e) => { lastFrame = Environment.TickCount; frames.IsEnabled = IsVisible; };
        }

        void Fall(int i)
        {
            at[i] = -1 - random.NextSingle() * Rows;
            speed[i] = 4 + random.NextSingle() * 7;
        }

        void Animate()
        {
            int now = Environment.TickCount;
            float dt = Math.Max(0, Math.Min(.2f, (now - lastFrame) / 1000f));
            lastFrame = now;
            for (int i = 0; i < at.Length; i++)
            {
                at[i] += speed[i] * dt;
                if (at[i] - Trail > Rows) Fall(i);
            }
            InvalidateVisual();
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

        protected override void OnRender(DrawingContext g)
        {
            g.DrawRoundedRectangle(ground, null, new Rect(RenderSize), 8, 8);
            if (ActualWidth < 40 || ActualHeight < 40) return;
            var space = new System.Drawing.RectangleF(10, 10, (float)ActualWidth - 20, (float)ActualHeight - 20);
            const float gap = 1.5f;
            comb.Set(space, Cols, Rows, Comb.Widest(space.Size, Cols, Rows, gap), gap);
            sheet.Start(comb, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            for (int i = 0; i < Rows * Cols; i++)
            {
                System.Drawing.PointF c = comb.Center(i);
                float heat = Heat(i % Cols, i / Cols);
                sheet.Add(rest, c, comb.High / 2);
                if (heat > .8f) sheet.Add(Comb.HeatAt(.7, (heat - .8) * 1.2), c, comb.High * .8f);
                if (heat > 0) sheet.Add(Comb.HeatAt(.25 + .7 * heat * heat, .15 + heat), c, comb.High / 2);
            }
            sheet.Draw(g);
        }
    }
}
