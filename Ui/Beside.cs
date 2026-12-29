using System;
using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // A line of text with something at its right, such as its links. When the text does not fit in one line beside that, it gets
    // the whole width, and the other stands below it, at the right. The first child is the text, the second the other.
    public class Beside : Panel
    {
        bool below;

        protected override Size MeasureOverride(Size room)
        {
            UIElement text = InternalChildren[0], other = InternalChildren[1];
            var all = new Size(double.PositiveInfinity, double.PositiveInfinity);
            other.Measure(all);
            text.Measure(all);
            Size o = other.DesiredSize;
            below = text.DesiredSize.Width + o.Width > room.Width;
            if (below) text.Measure(new Size(room.Width, double.PositiveInfinity));
            Size t = text.DesiredSize;
            return below ? new Size(Math.Max(t.Width, o.Width), t.Height + o.Height) : new Size(t.Width + o.Width, Math.Max(t.Height, o.Height));
        }

        protected override Size ArrangeOverride(Size size)
        {
            UIElement text = InternalChildren[0], other = InternalChildren[1];
            double high = text.DesiredSize.Height, wide = other.DesiredSize.Width;
            text.Arrange(below ? new Rect(0, 0, size.Width, high) : new Rect(0, 0, Math.Max(0, size.Width - wide), size.Height));
            other.Arrange(new Rect(size.Width - wide, below ? high : 0, wide, below ? other.DesiredSize.Height : size.Height));
            return size;
        }
    }
}
