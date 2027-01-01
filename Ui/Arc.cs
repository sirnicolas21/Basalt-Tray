using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Ui
{
    // Text along a circle, around its middle: over it, or under it and still the right way up.
    class Arc : FrameworkElement
    {
        // A piece of the text with a look of its own.
        public struct Part
        {
            public string Text;
            public SolidColorBrush Ink;
            public double Size;
            public bool Bold;
            public Part(string text, SolidColorBrush ink, double size = 11, bool bold = false) { Text = text ?? ""; Ink = ink; Size = size; Bold = bold; }
        }

        public double Widest = 166 * Math.PI / 180;     // of the circle, so that the upper and the lower text do not meet
        public double Middle;           // where the middle of a text over the circle is: so far to the right of the top. At the sides it runs up, or down
        static readonly Typeface plain = new Typeface("Segoe UI"), bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        readonly double radius;         // of the line that the letters stand on
        readonly bool under;
        Part[] parts = new Part[0];

        public Arc(double radius, bool under) { this.radius = radius; this.under = under; }

        // Drawn anew only when it says something else.
        public void Say(params Part[] now)
        {
            now = now.Where(p => p.Text.Length > 0).ToArray();
            if (now.Length == parts.Length && now.Zip(parts).All(p => p.First.Text == p.Second.Text && p.First.Ink.Color == p.Second.Ink.Color && p.First.Size == p.Second.Size)) return;
            parts = now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext g)
        {
            double room = Widest * radius, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            List<FormattedText> letters = Letters(1, dpi);
            // Too long: a little smaller first, and then without its end.
            double wide = letters.Sum(l => l.WidthIncludingTrailingWhitespace);
            if (wide > room)
            {
                letters = Letters(Math.Max(.84, room / wide), dpi);
                FormattedText dots = Letter("…", parts[parts.Length - 1], .84, dpi);
                wide = letters.Sum(l => l.WidthIncludingTrailingWhitespace);
                if (wide > room + .5)
                {
                    while (letters.Count > 0 && wide + dots.WidthIncludingTrailingWhitespace > room) { wide -= letters[letters.Count - 1].WidthIncludingTrailingWhitespace; letters.RemoveAt(letters.Count - 1); }
                    letters.Add(dots);
                    wide += dots.WidthIncludingTrailingWhitespace;
                }
            }
            if (letters.Count == 0) return;
            double x = ActualWidth / 2, y = ActualHeight / 2, at = -wide / 2 / radius;
            // The mouse meets the whole band, and not only the letters.
            var band = new StreamGeometry();
            double mid = under ? radius - 4 : radius + 4;
            using (StreamGeometryContext c = band.Open())
            {
                c.BeginFigure(On(x, y, mid, at), false, false);
                c.ArcTo(On(x, y, mid, -at), new Size(mid, mid), 0, false, under ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
            }
            g.DrawGeometry(null, new Pen(Brushes.Transparent, 15), band);
            foreach (FormattedText l in letters)
            {
                double w = l.WidthIncludingTrailingWhitespace, turn = at + w / 2 / radius;
                Point p = On(x, y, radius, turn);
                g.PushTransform(new RotateTransform((under ? -turn : turn + Middle) * 180 / Math.PI, p.X, p.Y));
                g.DrawText(l, new Point(p.X - w / 2, p.Y - l.Baseline));
                g.Pop();
                at += w / radius;
            }
        }

        // turn: from the middle of the text, to the right.
        Point On(double x, double y, double r, double turn)
        {
            return under ? new Point(x + r * Math.Sin(turn), y + r * Math.Cos(turn)) : new Point(x + r * Math.Sin(turn + Middle), y - r * Math.Cos(turn + Middle));
        }

        List<FormattedText> Letters(double size, double dpi)
        {
            var all = new List<FormattedText>();
            foreach (Part p in parts)
                for (TextElementEnumerator e = StringInfo.GetTextElementEnumerator(p.Text); e.MoveNext();) all.Add(Letter(e.GetTextElement(), p, size, dpi));
            return all;
        }

        static FormattedText Letter(string s, Part p, double size, double dpi)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, p.Bold ? bold : plain, p.Size * size, p.Ink, dpi);
        }
    }
}
