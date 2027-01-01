using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ui
{
    // A sign on the ring around the honeycomb that floats: an icon that says by its colour whether something is there, ready
    // or at work. It is larger than its icon, so that the mouse finds it.
    sealed class Sign : Border
    {
        const double Size = 26;
        readonly TextBlock glyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        // across: the width of the round whole. radius: how far from its middle the sign stands. degrees: where on the ring,
        // 0 at the right and 90 at the foot. Several signs on a side stand some 14 degrees apart.
        public Sign(double across, double radius, double degrees)
        {
            Width = Height = Size;
            Background = Brushes.Transparent;
            Cursor = System.Windows.Input.Cursors.Hand;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            double at = degrees * Math.PI / 180;
            Margin = new Thickness(across / 2 + radius * Math.Cos(at) - Size / 2, across / 2 + radius * Math.Sin(at) - Size / 2, 0, 0);
            Child = glyph;
        }

        public string Icon { get { return glyph.Text; } }
        public Brush Ink { get { return glyph.Foreground; } }

        public void Show(string icon, Brush ink) { glyph.Text = icon; glyph.Foreground = ink; }
    }
}
