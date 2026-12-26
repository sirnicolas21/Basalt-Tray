using System;
using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // Puts its children in a row from the right, and leaves out the first ones where there is no room for all.
    public class Fewer : Panel
    {
        public double Gap { get; set; } = 20;

        protected override Size MeasureOverride(Size room)
        {
            double wide = 0, high = 0;
            foreach (UIElement c in Children)
            {
                c.Measure(new Size(double.PositiveInfinity, room.Height));
                if (c.DesiredSize.Width == 0) continue;
                wide += c.DesiredSize.Width + Gap;
                high = Math.Max(high, c.DesiredSize.Height);
            }
            return new Size(Math.Min(wide, room.Width), high);
        }

        protected override Size ArrangeOverride(Size room)
        {
            double right = room.Width;
            bool full = false;
            for (int i = Children.Count - 1; i >= 0; i--)
            {
                double w = Children[i].DesiredSize.Width;
                full |= right - w - Gap < 0;
                Children[i].Arrange(full || w == 0 ? new Rect() : new Rect(right - w, 0, w, room.Height));
                if (w > 0) right -= w + Gap;
            }
            return room;
        }
    }
}
