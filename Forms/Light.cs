using System.Drawing;
using Brush = System.Windows.Media.SolidColorBrush;

// The colours of a server's state, and how they are written and tinted in the theme that is on now.
static class Light
{
    public static readonly Color Green = Color.FromArgb(60, 190, 90), Blue = Color.FromArgb(70, 140, 230), Purple = Color.FromArgb(150, 100, 210),
        Amber = Color.FromArgb(235, 165, 35), Red = Color.FromArgb(225, 85, 75), Grey = Color.FromArgb(135, 140, 150);

    static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

    // For words in that colour, and for the ground under them.
    public static Brush Ink(Color c) { return Ui.Cells.Frozen(Shell.Dark ? Mix(c, Color.White, .3) : Mix(c, Color.Black, .3)); }
    public static Brush Tint(Color c) { return Ui.Cells.Frozen(Color.FromArgb(Shell.Dark ? 60 : 36, c)); }
}
