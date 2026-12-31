using System;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Point = System.Drawing.Point;
using Screen = System.Windows.Forms.Screen;

// A round honeycomb that floats over the other windows. It does nothing yet: it can be dragged, and a right click opens the tray
// menu. It is drawn once and then stays as it is, so it costs neither the processor nor the GPU anything.
sealed class Honeycomb : FrameworkElement
{
    const int Across = 132;             // at 100% scale
    const int Rings = 3;                // around the cell in the middle
    static readonly double[] Heat = { .97, .82, .6, .36 };         // of the middle, and of each ring

    readonly Settings settings;
    readonly Ui.TrayMenu menu;
    readonly HwndSource window;
    bool dragging, moved;
    System.Windows.Point grip;          // where the mouse took hold

    public Honeycomb(Settings settings, Ui.TrayMenu menu)
    {
        this.settings = settings;
        this.menu = menu;
        Shell.Ready();
        Cursor = System.Windows.Input.Cursors.SizeAll;
        window = new HwndSource(new HwndSourceParameters("Basalt honeycomb")
        {
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 | 0x8000000 | 0x8,     // tool window, no focus on click, topmost
            PositionX = 0, PositionY = 0, Width = 1, Height = 1, UsesPerPixelOpacity = true, HwndSourceHook = Hook
        }) { SizeToContent = SizeToContent.Manual, RootVisual = this };
        Keep();
    }

    public IntPtr Handle { get { return window.Handle; } }

    public void Toggle()
    {
        settings.Comb = !settings.Comb;
        settings.Save();
        Keep();
    }

    // As the settings have it, also after monitors changed. The tray calls it every few seconds.
    public void Keep()
    {
        if (dragging) return;
        if (settings.Comb)
        {
            Arrange();
            if (!menu.IsOpen) Native.KeepOnTop(Handle);       // an open menu may lie over it
        }
        Native.Show(Handle, settings.Comb);
    }

    public void Close() { window.Dispose(); }

    void Arrange()
    {
        Screen s = Screen.AllScreens.FirstOrDefault(x => Native.MonitorId(x.DeviceName) == settings.CombMonitor) ?? Screen.PrimaryScreen;
        Rectangle a = s.WorkingArea;
        int size = (int)Math.Round(Across * Native.Scale(a));
        var r = new Rectangle(a.Left + (int)((long)(a.Width - size) * settings.CombX / 10000), a.Top + (int)((long)(a.Height - size) * settings.CombY / 10000), size, size);
        // Twice: on a monitor with another scale WPF gives it another size first.
        for (int i = 0; i < 2 && Native.Area(Handle) != r; i++) Native.Put(Handle, r);
    }

    // Alt+F4 does nothing, and another program cannot close it: that is done from the tray menu.
    IntPtr Hook(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == 0x0010 || message == 0x0112 && ((int)w.ToInt64() & 0xFFF0) == 0xF060) handled = true;
        return IntPtr.Zero;
    }

    // ---- mouse ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        dragging = CaptureMouse();
        moved = false;
        grip = e.GetPosition(this);
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        if (!dragging) return;
        Point at = System.Windows.Forms.Cursor.Position;
        double s = window.CompositionTarget.TransformToDevice.M11;      // the scale changes on the way to another monitor
        Rectangle b = Native.Area(Handle);
        var p = new Point(at.X - (int)(grip.X * s), at.Y - (int)(grip.Y * s));
        if (!moved && Math.Abs(p.X - b.X) + Math.Abs(p.Y - b.Y) < 4) return;    // a click, not a drag
        moved = true;
        Native.Put(Handle, new Rectangle(p, b.Size));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { menu.Open(); }

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        if (!moved) return;
        Rectangle b = Native.Area(Handle);
        Screen s = Screen.FromRectangle(b);
        Rectangle a = s.WorkingArea;
        settings.CombMonitor = Native.MonitorId(s.DeviceName);
        settings.CombX = Overlay.Share(b.X - a.X, a.Width - b.Width);
        settings.CombY = Overlay.Share(b.Y - a.Y, a.Height - b.Height);
        settings.Save();
        Keep();                             // back inside the screen, at that monitor's scaling
    }

    // ---- what is shown ----

    protected override void OnRender(DrawingContext g)
    {
        const double middle = Across / 2.0, step = 15.6, high = 16;     // from cell to cell, and one cell's height
        var center = new System.Windows.Point(middle, middle);
        g.DrawEllipse(Paint(System.Drawing.Color.FromArgb(225, 18, 20, 23)), new System.Windows.Media.Pen(Paint(Comb.HeatAt(.64, .55)), 1.5), center, middle - 2, middle - 2);
        var warm = new RadialGradientBrush(Tint(Comb.HeatAt(.7, .45)), Tint(Comb.HeatAt(.5, 0)));
        warm.Freeze();
        g.DrawEllipse(warm, null, center, middle * .75, middle * .75);
        for (int row = -Rings; row <= Rings; row++)
            for (int col = -Rings; col <= Rings; col++)
            {
                int ring = (Math.Abs(row) + Math.Abs(col) + Math.Abs(row + col)) / 2;
                if (ring > Rings) continue;
                g.DrawGeometry(Paint(Comb.HeatAt(Heat[ring], ring == Rings ? .8 : 1)), null, Cell(middle + (col + row / 2.0) * step, middle + row * step * .866, high / 2));
            }
    }

    static Geometry Cell(double x, double y, double r)
    {
        var shape = new StreamGeometry();
        using (StreamGeometryContext c = shape.Open())
        {
            c.BeginFigure(new System.Windows.Point(x, y - r), true, true);
            for (int i = 1; i < 6; i++) c.LineTo(new System.Windows.Point(x + r * Math.Sin(i * Math.PI / 3), y - r * Math.Cos(i * Math.PI / 3)), false, false);
        }
        shape.Freeze();
        return shape;
    }

    static System.Windows.Media.Color Tint(System.Drawing.Color c) { return System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B); }
    static System.Windows.Media.SolidColorBrush Paint(System.Drawing.Color c) { return Ui.Cells.Frozen(c); }
}
