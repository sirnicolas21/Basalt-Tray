using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ui
{
    // A progress bar made of the honeycomb, for any window: set Share. It moves by itself while something is under way, and
    // rests at 0 and when it is full. Busy: at 0 a light runs along it, for work of which nobody knows how much is left.
    public class CombBar : FrameworkElement
    {
        const int Rows = 3;
        readonly Comb comb = new Comb();
        readonly CombFill fill = new CombFill(), light = new CombFill();
        readonly Cells sheet = new Cells();
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(60) };
        float share;
        bool busy;
        Fills what;
        int lastFrame;

        public CombBar()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            frames.Tick += (s, e) => Animate();
            Unloaded += (s, e) => frames.Stop();
        }

        // Named before the share that belongs to it.
        internal Fills What
        {
            get { return what; }
            set { if (value != what) { what = value; InvalidateVisual(); } }
        }

        // From 0 to 1. More is reached smoothly, less at once: that is another job, or the next part of one.
        public float Share
        {
            get { return share; }
            set
            {
                value = value > 0 ? Math.Min(1, value) : 0;
                if (value == share) return;
                if (value < share) { fill.Start(value); InvalidateVisual(); }
                share = value;
                Go();
            }
        }

        public bool Busy
        {
            get { return busy; }
            set { if (value != busy) { busy = value; light.Start(0); InvalidateVisual(); Go(); } }
        }

        void Go()
        {
            if (share == 0 && !busy) frames.Stop();
            else if (!frames.IsEnabled) { lastFrame = Environment.TickCount; frames.Start(); }
        }

        void Animate()
        {
            int now = Environment.TickCount;
            float dt = Math.Max(0, Math.Min(.25f, (now - lastFrame) / 1000f));
            lastFrame = now;
            fill.Step(share, dt);
            light.Start((light.Filled + dt / 2) % 1);       // two seconds from one end to the other
            if (fill.Filled >= 1) frames.Stop();
            InvalidateVisual();
        }

        // Its picture has the pixels of the screen that it was made for.
        protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); InvalidateVisual(); }

        protected override void OnRender(DrawingContext g)
        {
            const float gap = 1, room = 3;      // room: for the glow around the cells
            var space = new System.Drawing.RectangleF(1, room, (float)ActualWidth - 2, (float)ActualHeight - 2 * room);
            float wide = space.Height <= 0 ? 0 : Comb.Widest(new System.Drawing.SizeF(float.MaxValue, space.Height), 1, Rows, gap);
            if (wide < 2 || space.Width < 4 * wide) return;
            // As many cells as reach from one end to the other.
            int cols = (int)Math.Ceiling((space.Width + gap) / (wide + gap) - .5f);
            comb.Set(space, cols, Rows, (space.Width + gap) / (cols + .5f) - gap, gap);
            bool bright = !Shell.Dark;
            System.Drawing.Color cell = bright ? System.Drawing.Color.FromArgb(70, 82, 94) : Comb.Cell;
            sheet.Start(comb, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            sheet.Fill(comb, fill, cell, what, bright);
            sheet.Glow(comb, share == 0 && busy ? light : fill, what);
            sheet.Draw(g);
        }
    }
}
