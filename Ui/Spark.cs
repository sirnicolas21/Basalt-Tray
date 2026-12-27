using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Ui
{
    // How a figure went lately, as a line with its area filled. The newest value is at the right.
    public class Spark : FrameworkElement
    {
        const int Most = 60;
        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register("Values", typeof(IEnumerable<float>), typeof(Spark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty InkProperty = DependencyProperty.Register("Ink", typeof(SolidColorBrush), typeof(Spark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public IEnumerable<float> Values { get { return (IEnumerable<float>)GetValue(ValuesProperty); } set { SetValue(ValuesProperty, value); } }
        public SolidColorBrush Ink { get { return (SolidColorBrush)GetValue(InkProperty); } set { SetValue(InkProperty, value); } }

        protected override void OnRender(DrawingContext g)
        {
            if (Values == null || Ink == null) return;
            float[] v = Values.TakeLast(Most).ToArray();
            if (v.Length < 2 || ActualWidth < 4) return;
            double top = Math.Max(1, v.Max()), step = ActualWidth / (Most - 1);
            Point[] at = v.Select((x, i) => new Point(ActualWidth - (v.Length - 1 - i) * step, ActualHeight - 1 - x / top * (ActualHeight - 2))).ToArray();
            StreamGeometry line = new StreamGeometry(), area = new StreamGeometry();
            using (StreamGeometryContext s = line.Open()) { s.BeginFigure(at[0], false, false); s.PolyLineTo(at, true, true); }
            using (StreamGeometryContext s = area.Open()) { s.BeginFigure(new Point(at[0].X, ActualHeight), true, true); s.PolyLineTo(at, false, false); s.LineTo(new Point(ActualWidth, ActualHeight), false, false); }
            var fill = new SolidColorBrush(Ink.Color) { Opacity = .18 };
            fill.Freeze();
            g.DrawGeometry(fill, null, area);
            var pen = new Pen(Ink, 1.4) { LineJoin = PenLineJoin.Round };
            if (pen.CanFreeze) pen.Freeze();       // one of the theme's accent colours cannot be
            g.DrawGeometry(null, pen, line);
        }
    }
}
