using System;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Brush = System.Windows.Media.SolidColorBrush;
using Point = System.Drawing.Point;
using Screen = System.Windows.Forms.Screen;

// The overlay's bar as a round honeycomb that floats over the other windows: the experts as its cells, the state as a light in
// its middle, and the figures as text on two circles around it. It can be dragged by its rim, a click on the GPU's figures lists the programs
// that hold its memory, and a right click opens the tray menu. It moves only while experts do, or a file or model comes.
sealed class Honeycomb : Grid
{
    const int Across = 240, Cells = 168;        // the whole, and its comb, at 100% scale
    static readonly Brush White = Ui.Cells.Frozen(System.Drawing.Color.White), Dim = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(165, 172, 180));

    readonly Overlay figures;
    readonly Ui.MapView map = new Ui.MapView { Round = true, Width = Cells, Height = Cells };
    readonly Ui.Arc state = new Ui.Arc(105, false), speed = new Ui.Arc(88.5, false), context = new Ui.Arc(98, true), card = new Ui.Arc(113, true);
    readonly Settings settings;
    readonly Ui.TrayMenu menu;
    readonly HwndSource window;
    bool dragging, moved, pressed;      // pressed: the mouse went down on the GPU's figures
    bool rim;                           // the mouse went down outside the cells: only there it is taken hold of to be moved
    bool talking;                       // the light in the middle is held down, and the microphone is open
    readonly System.Windows.Threading.DispatcherTimer hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

    // The light in the middle, held down, is a microphone button. The tray is given how to tell whether it still is held,
    // and says whether it listens.
    public Func<Func<bool>, bool> Talk = held => false;
    System.Windows.Point grip;          // where the mouse took hold

    public Honeycomb(Settings settings, Ui.TrayMenu menu, Overlay figures)
    {
        this.figures = figures;
        this.settings = settings;
        this.menu = menu;
        Shell.Ready();
        Cursor = System.Windows.Input.Cursors.SizeAll;
        UseLayoutRounding = true;
        foreach (UIElement e in new UIElement[] { map, state, speed, context, card }) Children.Add(e);
        figures.PropertyChanged += (s, e) => Tell();
        hold.Tick += (s, e) =>
        {
            hold.Stop();
            if (dragging && !moved && !talking) talking = Talk(() => talking);
        };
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
            if (!menu.IsOpen && !figures.Listing) Native.KeepOnTop(Handle);       // an open menu may lie over it
        }
        Visibility = settings.Comb ? Visibility.Visible : Visibility.Hidden;       // hidden, its map rests
        Native.Show(Handle, settings.Comb);
        figures.Also = settings.Comb ? map : null;
    }

    // What the bar says now.
    void Tell()
    {
        if (!settings.Comb) return;
        System.Windows.Media.Color c = figures.Fill.Color;
        map.Map.Light = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        string hit = figures.Vram == "" ? "" : figures.Vram + " " + figures.InVram;
        state.Say(new Ui.Arc.Part(figures.Status, White), Gap(figures.Status, figures.Jobs), new Ui.Arc.Part(figures.Jobs, figures.JobsInk));
        speed.Say(new Ui.Arc.Part(figures.Speed, figures.SpeedInk, 15, true), new Ui.Arc.Part(" tok/s", Dim), Gap(figures.Speed, figures.Reading), new Ui.Arc.Part(figures.Reading, Dim));
        context.Say(new Ui.Arc.Part(figures.Context, Dim), Gap(figures.Context, hit), new Ui.Arc.Part(hit, Dim));
        card.Say(new Ui.Arc.Part(figures.Card, Dim));
        card.Cursor = figures.Press;
        card.ToolTip = figures.PressHint;
    }

    static Ui.Arc.Part Gap(string before, string after) { return new Ui.Arc.Part(before == "" || after == "" ? "" : "   ", Dim); }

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
        pressed = card.IsMouseOver && figures.MayShow;
        dragging = CaptureMouse();
        moved = false;
        grip = e.GetPosition(this);
        // The cells and the light are not a handle: a hand that holds the light down to speak never moves it away.
        double far = Math.Sqrt((grip.X - Across / 2.0) * (grip.X - Across / 2.0) + (grip.Y - Across / 2.0) * (grip.Y - Across / 2.0));
        rim = far > Cells / 2.0;
        if (far < 20) hold.Start();
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        if (!dragging || !rim || talking) return;
        Point at = System.Windows.Forms.Cursor.Position;
        double s = window.CompositionTarget.TransformToDevice.M11;      // the scale changes on the way to another monitor
        Rectangle b = Native.Area(Handle);
        var p = new Point(at.X - (int)(grip.X * s), at.Y - (int)(grip.Y * s));
        if (!moved && Math.Abs(p.X - b.X) + Math.Abs(p.Y - b.Y) < 4) return;    // a click, not a drag
        moved = true;
        hold.Stop();
        Native.Put(Handle, new Rectangle(p, b.Size));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool click = pressed && !moved;
        pressed = false;
        ReleaseMouseCapture();
        if (click) figures.ShowHolders(System.Windows.Forms.Cursor.Position);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { menu.Open(); }

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        hold.Stop();
        talking = false;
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
        var middle = new System.Windows.Point(Across / 2.0, Across / 2.0);
        g.DrawEllipse(Ui.Cells.Frozen(System.Drawing.Color.FromArgb(232, 18, 20, 23)), new System.Windows.Media.Pen(Ui.Cells.Frozen(Comb.HeatAt(.64, .55)), 1.5), middle, Across / 2.0 - 1.5, Across / 2.0 - 1.5);
        g.DrawEllipse(null, new System.Windows.Media.Pen(Ui.Cells.Frozen(System.Drawing.Color.FromArgb(30, Comb.Cell)), 1), middle, Cells / 2.0 + 1.5, Cells / 2.0 + 1.5);
    }
}
