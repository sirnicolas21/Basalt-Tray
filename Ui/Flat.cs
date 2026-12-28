using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // For what stands beside something else and shall be as high as that, and never make it higher. Asked how much room it
    // needs, it says none in height. Then it gives its child all the height that it gets.
    public class Flat : Decorator
    {
        double wide, high;      // the width that it was asked with last, and the height that it got last

        // The child is asked with the height that it will get, as far as that is known. With any other one, what is in it
        // would lay itself out for a height that it does not have.
        protected override Size MeasureOverride(Size room)
        {
            if (Child == null) return new Size();
            wide = room.Width;
            Child.Measure(new Size(wide, high));
            return new Size(Child.DesiredSize.Width, 0);
        }

        protected override Size ArrangeOverride(Size size)
        {
            if (Child == null) return size;
            if (size.Height != high)
            {
                high = size.Height;
                Child.Measure(new Size(wide, high));
            }
            Child.Arrange(new Rect(size));
            return size;
        }
    }
}
