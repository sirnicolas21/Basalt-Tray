using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ui
{
    // The expert map, and the comb that fills up in its place while a model loads or a file comes. What rests is kept,
    // and only what glows is put on it at each frame. There are few of those: the processor runs experts too.
    public class MapView : FrameworkElement
    {
        ExpertMap map = new ExpertMap();
        readonly Cells rest = new Cells(), all = new Cells();
        readonly DrawingVisual face = new DrawingVisual();
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(80) };
        int lastFrame, drawn = -1;
        bool empty = true, still;

        public MapView()
        {
            AddVisualChild(face);
            RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.NearestNeighbor);        // it has the pixels of the screen
            frames.Tick += (s, e) => Animate();
            IsVisibleChanged += (s, e) => Go();
            Unloaded += (s, e) => frames.Stop();
        }

        // The most rows of cells, and the widest that a cell gets, or 0 for no limit.
        public int Most { get; set; } = 8;
        public double Widest { get; set; }

        // A disc in place of rows.
        public bool Round { get { return map.Round; } set { map.Round = value; } }

        internal ExpertMap Map { get { return map; } }

        // Nothing is drawn: there is no map, or no room for it.
        public bool Empty { get { return empty; } }
        public event Action Turned = () => { };     // Empty is another one now
        public event Action Placed = () => { };

        // Something covers it, so it need not move.
        public bool Still { get { return still; } set { still = value; Go(); } }

        // Where its cells begin. A comb has whole cells, so that is seldom at its left side.
        internal double Begin { get { return map.Left; } }

        // Another server's, from nothing.
        public void Reset() { map = new ExpertMap { Round = map.Round }; drawn = -1; Changed(); }

        // After anything was said to the map.
        internal void Changed()
        {
            InvalidateArrange();
            Go();
        }

        void Go()
        {
            if (!IsVisible || still) { frames.Stop(); return; }
            if (frames.IsEnabled) return;
            lastFrame = Environment.TickCount;
            frames.Start();
        }

        void Animate()
        {
            int now = Environment.TickCount;
            float dt = Math.Max(0, Math.Min(.25f, (now - lastFrame) / 1000f));
            lastFrame = now;
            bool loading = map.Loading;
            if (!map.Step(dt)) frames.Stop();       // the next change starts it again
            if (loading && !map.Loading) InvalidateArrange();       // the full comb waited for a map, and none came
            if (map.Placed) Draw();         // a frame can come before the layout, on a busy PC. The last picture stays until then.
        }

        protected override Size ArrangeOverride(Size size)
        {
            bool before = empty;
            empty = !map.Place(new System.Drawing.RectangleF(0, 0, (float)size.Width, (float)size.Height), 1, Most, (float)Widest);
            Draw();
            if (empty != before) Turned();
            Placed();
            return size;
        }

        void Draw()
        {
            using (DrawingContext g = face.RenderOpen())
            {
                if (empty) return;
                if (map.Resting != drawn)
                {
                    drawn = map.Resting;
                    map.DrawRest(rest, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                }
                all.Start(rest);
                map.DrawGlow(all);
                all.Draw(g);
            }
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); drawn = -1; InvalidateArrange(); }

        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int i) { return face; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return null; }     // the mouse is for what is behind it
    }
}
