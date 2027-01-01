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
    // The texts over and under the comb leave its sides free, for the signs: icons that say whether it hears and speaks.
    const double Wide = 136 * Math.PI / 180, Ring = 102;
    readonly Ui.Arc state = new Ui.Arc(105, false) { Widest = Wide }, speed = new Ui.Arc(88.5, false) { Widest = Wide }, context = new Ui.Arc(98, true) { Widest = Wide },
        card = new Ui.Arc(113, true) { Widest = Wide };
    // At the left what it takes in, a microphone and its memory. At the right what it gives and gets: a loudspeaker and the web.
    // Each side has room for a third.
    readonly Ui.Sign into = new Ui.Sign(Across, Ring, 188), outof = new Ui.Sign(Across, Ring, -8), minds = new Ui.Sign(Across, Ring, 172), webs = new Ui.Sign(Across, Ring, 8);
    static readonly Brush Off = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(105, 165, 172, 180)), Ready = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(112, 214, 138)),
        Listens = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(232, 72, 85)), Speaks = Ui.Cells.Frozen(Comb.HeatAt(.64, .55));
    readonly Settings settings;
    readonly Ui.TrayMenu menu;
    readonly HwndSource window;
    bool dragging, moved, pressed;      // pressed: the mouse went down on the GPU's figures
    Ui.Sign signed;                     // or on one of the signs
    bool rim;                           // the mouse went down outside the cells: only there it is taken hold of to be moved
    bool talking;                       // the microphone is open for it
    bool latched;                       // by a click: it stays open until the next one
    bool ends;                          // this press ended the listening
    long pressedAt;
    const int Click = 400;              // ms: a press that is shorter is a click, a longer one holds the microphone button down

    // The comb is a microphone button. A click: it listens until the next click. Held down: it listens until it is let go.
    // The tray is given how to tell whether it still is to listen, and says whether it does.
    public Func<Func<bool>, bool> Talk = held => false;
    public Action Voice = () => { };    // a click on one of the signs for the voice: its settings
    public Action Helpers = () => { };  // and on the one for the memory or the web: the servers for those
    System.Windows.Point grip;          // where the mouse took hold

    public Honeycomb(Settings settings, Ui.TrayMenu menu, Overlay figures)
    {
        this.figures = figures;
        this.settings = settings;
        this.menu = menu;
        Shell.Ready();
        UseLayoutRounding = true;
        foreach (UIElement e in new UIElement[] { map, state, speed, context, card, into, outof, minds, webs }) Children.Add(e);
        Voices("", 0, "", 0);
        Helps(false, false);
        figures.PropertyChanged += (s, e) => Tell();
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

    // The two signs at its sides: what writes down what is said, and what reads answers aloud. 0: not set up, 1: ready,
    // 2: at it now, -1: switched off.
    public void Voices(string ear, int hears, string mouth, int speaks)
    {
        into.Show("\uE720", hears == 2 ? Listens : hears == 1 ? Ready : Off);
        // Crossed out while reading aloud is switched off.
        outof.Show(speaks < 0 ? "\uE74F" : "\uE767", speaks == 2 ? Speaks : speaks == 1 ? Ready : Off);
        into.ToolTip = Lang.T("Voice in") + (hears > 0 && ear.Length > 0 ? ": " + ear : "") + "\n" + (hears > 0 ? Lang.T("Click the honeycomb, speak, and click it again. Or hold it down while you speak. A click here opens the settings of the voice.") : Lang.T("It does not hear yet. A click here opens the settings of the voice."));
        outof.ToolTip = Lang.T("Voice out") + (speaks != 0 && mouth.Length > 0 ? ": " + mouth : "") + "\n" + (speaks > 0 ? Lang.T("Answers to what you ask by voice are read aloud. A click here opens the settings of the voice.") : speaks < 0 ? Lang.T("Reading aloud is switched off. A click here opens the settings of the voice.") : Lang.T("It does not speak yet. A click here opens the settings of the voice."));
    }

    // The two signs under those: whether the bots have a memory, and whether they can search the web.
    public void Helps(bool memory, bool web)
    {
        minds.Show("\uE8F1", memory ? Ready : Off);
        webs.Show("\uE774", web ? Ready : Off);
        minds.ToolTip = Lang.T("Memory") + ": Hindsight\n" + (memory ? Lang.T("The bots remember on your Hindsight server. A click here opens its settings.") : Lang.T("The bots have no memory yet. A click here sets up a Hindsight server."));
        webs.ToolTip = Lang.T("Web search") + ": SearXNG\n" + (web ? Lang.T("The bots can search the web with your SearXNG server. A click here opens its settings.") : Lang.T("The bots cannot search the web yet. A click here sets up a SearXNG server."));
    }

    static Ui.Arc.Part Gap(string before, string after) { return new Ui.Arc.Part(before == "" || after == "" ? "" : "   ", Dim); }

    // The tray is done with what was said, or it could not listen: the next click listens anew.
    public void Rested() { talking = latched = false; }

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

    // How far from the middle a point is.
    static double Far(System.Windows.Point p) { return Math.Sqrt((p.X - Across / 2.0) * (p.X - Across / 2.0) + (p.Y - Across / 2.0) * (p.Y - Across / 2.0)); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        pressed = card.IsMouseOver && figures.MayShow;
        signed = new[] { into, outof, minds, webs }.FirstOrDefault(s => s.IsMouseOver);
        dragging = CaptureMouse();
        moved = false;
        grip = e.GetPosition(this);
        // The cells and the light are not a handle but the microphone button, all of them: held down there, it listens, and a hand
        // that holds them down to speak never moves it away.
        double far = Far(grip);
        rim = far > Cells / 2.0;
        ends = false;
        if (rim) return;
        // While it listens, a click ends that. Else it listens from now on: the first word is not lost to a wait.
        if (talking) { talking = latched = false; ends = true; return; }
        pressedAt = Environment.TickCount64;
        latched = false;
        talking = Talk(() => talking);
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        // The mouse shows that it can be moved only where it can: over the rim. While a button is held, the sign stays as it was.
        if (!dragging) Cursor = Far(e.GetPosition(this)) > Cells / 2.0 ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
        if (!dragging || !rim || talking) return;
        Point at = System.Windows.Forms.Cursor.Position;
        double s = window.CompositionTarget.TransformToDevice.M11;      // the scale changes on the way to another monitor
        Rectangle b = Native.Area(Handle);
        var p = new Point(at.X - (int)(grip.X * s), at.Y - (int)(grip.Y * s));
        if (!moved && Math.Abs(p.X - b.X) + Math.Abs(p.Y - b.Y) < 4) return;    // a click, not a drag
        moved = true;
        Native.Put(Handle, new Rectangle(p, b.Size));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool click = pressed && !moved;
        Ui.Sign sign = moved ? null : signed;
        pressed = false;
        signed = null;
        // A click leaves it listening until the next one. Held down for longer, it was a microphone button that is let go now.
        if (talking && !rim && !ends) { if (Environment.TickCount64 - pressedAt < Click) latched = true; else talking = false; }
        ReleaseMouseCapture();
        if (sign == into || sign == outof) Voice();
        else if (sign != null) Helpers();
        if (click) figures.ShowHolders(System.Windows.Forms.Cursor.Position);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { menu.Open(); }

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        if (!latched) talking = false;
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
