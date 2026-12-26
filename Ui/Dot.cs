using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Ui
{
    // A state's colour as a dot, with a ring that runs out from it while there is work.
    public class Dot : FrameworkElement
    {
        const double R = 5;
        public static readonly DependencyProperty FillProperty = Property<SolidColorBrush>("Fill", null), PhaseProperty = Property<double>("Phase", 0.0);
        public static readonly DependencyProperty BusyProperty = DependencyProperty.Register("Busy", typeof(bool), typeof(Dot), new PropertyMetadata(false, (d, e) => ((Dot)d).Beat()));

        static DependencyProperty Property<T>(string name, T first) { return DependencyProperty.Register(name, typeof(T), typeof(Dot), new FrameworkPropertyMetadata(first, FrameworkPropertyMetadataOptions.AffectsRender)); }

        public Dot()
        {
            Width = Height = 16;
            IsVisibleChanged += (s, e) => Beat();
        }

        public SolidColorBrush Fill { get { return (SolidColorBrush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public bool Busy { get { return (bool)GetValue(BusyProperty); } set { SetValue(BusyProperty, value); } }

        void Beat()
        {
            if (!Busy || !IsVisible) { BeginAnimation(PhaseProperty, null); return; }
            var run = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(.9)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(run, 12);      // as often as the map moves
            BeginAnimation(PhaseProperty, run);
        }

        protected override void OnRender(DrawingContext g)
        {
            if (Fill == null) return;
            var middle = new Point(ActualWidth / 2, ActualHeight / 2);
            double t = (double)GetValue(PhaseProperty);
            if (Busy) g.DrawEllipse(Faded(.43 * (1 - t)), null, middle, R * (1 + 1.6 * t), R * (1 + 1.6 * t));
            g.DrawEllipse(Faded(.22), null, middle, R + 3, R + 3);
            g.DrawEllipse(Fill, null, middle, R, R);
        }

        Brush Faded(double share)
        {
            var b = new SolidColorBrush(Fill.Color) { Opacity = share };
            b.Freeze();
            return b;
        }
    }
}
