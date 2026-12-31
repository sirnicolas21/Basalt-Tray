using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ui
{
    // A short note at the foot of the screen, over all windows. It takes neither the keyboard nor the mouse. It says that the
    // microphone is open, so that it is never open unseen.
    sealed class Toast : Border
    {
        const int High = 40;        // at 100% scale
        readonly HwndSource window;
        readonly Ellipse dot = new Ellipse { Width = 12, Height = 12, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock text = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = Cells.Frozen(System.Drawing.Color.White) };

        public Toast()
        {
            Shell.Ready();
            Background = Cells.Frozen(System.Drawing.Color.FromArgb(238, 18, 20, 23));
            BorderBrush = Cells.Frozen(System.Drawing.Color.FromArgb(90, 255, 255, 255));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(High / 2.0);
            Padding = new Thickness(16, 0, 20, 0);
            UseLayoutRounding = true;
            System.Windows.Documents.TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(dot);
            row.Children.Add(text);
            Child = row;
            window = new HwndSource(new HwndSourceParameters("Basalt note")
            {
                // tool window, no focus, topmost, and the mouse goes through it
                WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 | 0x8000000 | 0x8 | 0x20,
                PositionX = 0, PositionY = 0, Width = 1, Height = 1, UsesPerPixelOpacity = true
            }) { SizeToContent = SizeToContent.Manual, RootVisual = this };
        }

        public IntPtr Handle { get { return window.Handle; } }
        public string Words { get { return text.Text; } }

        // Shows it on the screen where the mouse is, or changes what it says. colour: of its dot.
        public void Say(string words, System.Drawing.Color colour)
        {
            text.Text = words;
            dot.Fill = Cells.Frozen(colour);
            System.Drawing.Rectangle a = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            float scale = Native.Scale(a);
            Measure(new Size(double.PositiveInfinity, High));
            int wide = (int)Math.Ceiling(DesiredSize.Width * scale) + 2, high = (int)Math.Round(High * scale);
            var r = new System.Drawing.Rectangle(a.Left + (a.Width - wide) / 2, a.Bottom - high - (int)(56 * scale), wide, high);
            // Twice: on a monitor with another scale WPF gives it another size first.
            for (int i = 0; i < 2 && Native.Area(Handle) != r; i++) Native.Put(Handle, r);
            Native.Show(Handle, true);
            Native.KeepOnTop(Handle);
        }

        public void Hide() { Native.Show(Handle, false); }
        public void Close() { window.Dispose(); }
    }
}
