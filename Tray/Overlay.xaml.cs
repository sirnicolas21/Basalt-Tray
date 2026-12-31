using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Brush = System.Windows.Media.SolidColorBrush;
using Cursors = System.Windows.Input.Cursors;
using Point = System.Drawing.Point;
using Screen = System.Windows.Forms.Screen;

// Live figures, as a small always-on-top panel or as a bar along the top or bottom of a monitor.
// The panel can be dragged. The bar reserves its space like the taskbar, so maximized windows end at it.
// Click the GPU's memory for the programs that hold it, right-click for the tray menu. Locked, the mouse goes through to what is under it.
sealed partial class Overlay : UserControl, INotifyPropertyChanged
{
    // In English: each is shown through Lang.T.
    static readonly string[] Places = { "Top left", "Top middle", "Top right", "Bottom left", "Bottom middle", "Bottom right" };
    const int Dragged = 6;              // a place of its own, kept as a share of the free space
    const int BarTop = 7, BarBottom = 8;
    const int OneLine = 30, TwoLines = 56;
    static readonly int BarMessage = Native.RegisterWindowMessageW("BasaltTray.Bar");
    static readonly int TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    static readonly int[] Levels = { 100, 85, 70, 55, 40, 25 };
    static readonly Brush White = Ui.Cells.Frozen(Color.White), Dim = Ui.Cells.Frozen(Color.FromArgb(165, 172, 180)), Orange = Ui.Cells.Frozen(Color.Orange);

    public readonly Ui.Entry Menu = new Ui.Entry();     // its part of the tray menu
    public Ui.TrayMenu Whole;                           // that menu, which a right click opens
    readonly Ui.TrayMenu holders = new Ui.TrayMenu();   // the programs that hold the GPU's memory
    bool pressed, asking;               // the mouse went down on the GPU's memory; its programs are being looked up
    long shut;                          // when that list closed
    Ui.MapView also;                                    // the floating honeycomb's, see Also
    readonly Server server;
    readonly Settings settings;
    readonly HwndSource window;         // not one of WPF's own windows: those take the keyboard, and have a frame
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    readonly SynchronizationContext ui;
    bool on, locked, polling, dragging, moved, twoLines;
    int level, place, shareX, shareY;   // shares are in 1/10000
    System.Windows.Point grip;          // where in the panel the mouse took hold
    string screen;                      // id of the chosen monitor; the main one is used while it is unplugged
    Dictionary<string, double> stats;   // null while the server gives none
    double best;                        // the fastest request, as far as the server told
    string problem, logged;             // why there are none
    bool docked, recheck, covered;      // covered: a full-screen window is open, so the bar stays under it
    Rectangle barArea;
    string barFor;                      // the monitor, scaling, edge and lines that barArea was made for

    public Overlay(Server server, Settings settings)
    {
        this.server = server;
        this.settings = settings;
        Shell.Ready();
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        DataContext = this;
        Visibility = Visibility.Hidden;
        window = new HwndSource(new HwndSourceParameters("Basalt overlay")
        {
            WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 | 0x8000000 | 0x8,     // tool window, no focus on click, topmost
            PositionX = 0, PositionY = 0, Width = 1, Height = 1, UsesPerPixelOpacity = true, HwndSourceHook = Hook
        }) { SizeToContent = SizeToContent.Manual, RootVisual = this };
        window.DpiChanged += (s, e) => Recheck();       // WPF fits it to the new scale by itself. Where it belongs is known here.
        map.Turned += Beside;
        map.Placed += Beside;
        TakeSettings();
        timer.Tick += (s, e) => Poll();
        holders.Closed += (s, e) => shut = Environment.TickCount64;
        Apply();
    }

    void TakeSettings()
    {
        on = settings.Show;
        level = settings.Opacity;
        place = settings.Place;
        shareX = settings.DragX;
        shareY = settings.DragY;
        locked = settings.Locked;
        twoLines = settings.TwoLines;
        screen = settings.Monitor;
    }

    // After settings.json was edited.
    public void Reload() { TakeSettings(); Apply(); }

    public IntPtr Handle { get { return window.Handle; } }
    public Rectangle Bounds { get { return Native.Area(Handle); } }

    // ---- menu ----

    // Before the menu opens.
    public void FillMenu()
    {
        Menu.Items.Clear();
        Menu.Items.Add(Choice(Lang.T("Show overlay"), on, () => on = !on));
        Menu.Items.Add(Choice(Lang.T("Lock (clicks go through)"), locked, () => locked = !locked));
        var monitors = new Ui.Entry { Text = Lang.T("Monitor") };
        Screen now = Target();
        int n = 0;
        foreach (Screen s in Screen.AllScreens)
        {
            string name = s.DeviceName;
            monitors.Items.Add(Choice(++n + ": " + s.Bounds.Width + " x " + s.Bounds.Height + (s.Primary ? " (" + Lang.T("main") + ")" : ""),
                s.DeviceName == now.DeviceName, () => screen = Native.MonitorId(name)));
        }
        var places = new Ui.Entry { Text = Lang.T("Position") };
        for (int i = 0; i < Places.Length; i++) { int x = i; places.Items.Add(Choice(Lang.T(Places[i]), place == i, () => place = x)); }
        places.Items.Add(Choice(Lang.T("Where I dragged it"), place == Dragged, () => place = Dragged));
        places.Items.Add(new Separator());
        places.Items.Add(Choice(Lang.T("Bar along the top"), place == BarTop, () => place = BarTop));
        places.Items.Add(Choice(Lang.T("Bar along the bottom"), place == BarBottom, () => place = BarBottom));
        Ui.Entry lines = Choice(Lang.T("Two-line bar with expert map"), twoLines, () => twoLines = !twoLines);
        lines.IsEnabled = IsBar;
        var levels = new Ui.Entry { Text = Lang.T("Opacity") };
        foreach (int l in Levels) { int x = l; levels.Items.Add(Choice(l + "%", level == l, () => level = x)); }
        foreach (Ui.Entry e in new[] { monitors, places, lines, levels }) Menu.Items.Add(e);
    }

    Ui.Entry Choice(string text, bool chosen, Action set)
    {
        return new Ui.Entry(() => { set(); Save(); Apply(); }) { Text = text, IsChecked = chosen };
    }

    void Save()
    {
        if (Screen.AllScreens.Any(s => s.DeviceName == screen)) screen = Native.MonitorId(screen);
        settings.Show = on;
        settings.Opacity = level;
        settings.Place = place;
        settings.DragX = shareX;
        settings.DragY = shareY;
        settings.Locked = locked;
        settings.TwoLines = twoLines;
        settings.Monitor = screen;
        settings.Save();
    }

    // ---- window ----

    Screen Target()
    {
        Screen[] all = Screen.AllScreens;
        return all.FirstOrDefault(s => Native.MonitorId(s.DeviceName) == screen)
            ?? all.FirstOrDefault(s => s.DeviceName == screen) ?? Screen.PrimaryScreen;    // early versions saved the name
    }

    void Apply()
    {
        timer.IsEnabled = Asked;
        if (!on || !HasMap) { map.Map.Show(null); map.Changed(); Fresh(); }
        Visibility = on ? Visibility.Visible : Visibility.Hidden;       // hidden, its map rests
        if (!on) { Undock(); Native.Show(Handle, false); return; }
        panel.Visibility = IsBar ? Visibility.Collapsed : Visibility.Visible;
        single.Visibility = IsBar && !twoLines ? Visibility.Visible : Visibility.Collapsed;
        two.Visibility = HasMap ? Visibility.Visible : Visibility.Collapsed;
        Native.LetThrough(Handle, locked);
        Cursor = locked || IsBar ? Cursors.Arrow : Cursors.SizeAll;
        Opacity = level / 100.0;
        Arrange();
        Native.Show(Handle, true);
        if (!covered) Native.KeepOnTop(Handle);
        Fresh();
        Poll();
    }

    float scale = 1;

    void Arrange()
    {
        if (dragging) return;
        Screen s = Target();
        Rectangle a = s.WorkingArea;
        scale = Native.Scale(a);
        if (IsBar) { DockTo(s); return; }
        Undock();
        int w = Px(212), h = Px(110), gap = Px(12);
        int x = place % 3 == 0 ? a.Left + gap : place % 3 == 1 ? a.Left + (a.Width - w) / 2 : a.Right - w - gap;
        int y = place < 3 ? a.Top + gap : a.Bottom - h - gap;
        if (place == Dragged)
        {
            x = a.Left + (int)((long)(a.Width - w) * shareX / 10000);
            y = a.Top + (int)((long)(a.Height - h) * shareY / 10000);
        }
        Put(new Rectangle(x, y, w, h));
    }

    void Put(Rectangle r)
    {
        // Twice: on a monitor with another scale WPF gives it another size first.
        for (int i = 0; i < 2 && Bounds != r; i++) Native.Put(Handle, r);
    }

    // ---- bar ----

    bool IsBar { get { return place >= BarTop; } }
    bool HasMap { get { return IsBar && twoLines; } }
    int BarHeight { get { return Px(twoLines ? TwoLines : OneLine); } }

    void DockTo(Screen s)
    {
        string want = s.DeviceName + s.Bounds + scale + place + twoLines;
        if (want != barFor) Undock();
        if (!docked)
        {
            // Fails while Explorer is restarting. The next tick tries again.
            if (!Native.BarAdd(Handle, BarMessage)) return;
            docked = true;
            barFor = want;
            barArea = Rectangle.Empty;
            recheck = true;
        }
        if (recheck)
        {
            recheck = false;
            // Reserving tells every bar to check again, so only do it when something changed.
            if (Native.BarArea(Handle, s.Bounds, place == BarTop, BarHeight, false) != barArea)
                barArea = Native.BarArea(Handle, s.Bounds, place == BarTop, BarHeight, true);
        }
        Put(barArea);
    }

    bool Covered { get { return covered; } set { covered = map.Still = value; } }

    void Undock()
    {
        if (!docked) return;
        docked = Covered = false;
        barFor = null;
        Native.BarRemove(Handle);
    }

    IntPtr Hook(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == BarMessage)
        {
            int what = w.ToInt32();
            if (what == 1) Recheck();                       // the taskbar or another bar changed
            else if (what == 2 && docked)                   // a full-screen window opened or closed
            {
                Covered = l != IntPtr.Zero;
                if (covered) Native.KeepUnder(Handle); else Native.KeepOnTop(Handle);
            }
            handled = true;
        }
        // Explorer restarted and forgot the bar. Windows says the same when the main monitor's scaling changes, and Explorer
        // then still knows the bar: it would refuse to add it a second time, so it is taken away first.
        else if (message == TaskbarCreated)
        {
            Undock();
            Recheck();
        }
        // Alt+F4 does nothing: it is closed from the tray menu only. Another program's wish to close it ends the tray, see Signals.
        else if (message == 0x0010 || message == 0x0112 && ((int)w.ToInt64() & 0xFFF0) == 0xF060) handled = true;
        else if (docked && message == 0x6) Native.BarActivated(Handle);     // WM_ACTIVATE
        else if (docked && message == 0x47) Native.BarMoved(Handle);        // WM_WINDOWPOSCHANGED
        return IntPtr.Zero;
    }

    // Later, because Windows may still be in the middle of placing bars.
    void Recheck()
    {
        recheck = true;
        ui.Post(_ => { if (on) Arrange(); }, null);
    }

    // ---- mouse ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        moved = false;
        // The click that closes the list does not open it again.
        pressed = OnMemory(e) && MayShow;
        if (IsBar) return;
        dragging = true;
        grip = e.GetPosition(this);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging) return;
        Point at = System.Windows.Forms.Cursor.Position;
        double s = window.CompositionTarget.TransformToDevice.M11;      // the scale changes on the way to another monitor
        Rectangle b = Bounds;
        var p = new Point(at.X - (int)(grip.X * s), at.Y - (int)(grip.Y * s));
        if (!moved && Math.Abs(p.X - b.X) + Math.Abs(p.Y - b.Y) < 4) return;    // a click, not a drag
        moved = true;
        Native.Put(Handle, new Rectangle(p, b.Size));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool click = pressed && !moved && (!IsBar || OnMemory(e));
        pressed = false;
        ReleaseMouseCapture();
        if (click) ShowHolders(System.Windows.Forms.Cursor.Position);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { LetGo(); }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (Whole != null) Whole.Open(); }

    // ---- the programs on the GPU ----

    // Not for another PC's Basalt: the programs would be this one's.
    bool CanPress { get { return !server.Remote && Memory != ""; } }
    bool OnMemory(MouseEventArgs e) { return new[] { held, memory, card }.Any(t => t.IsVisible && t.InputHitTest(e.GetPosition(t)) != null); }
    public System.Windows.Input.Cursor Press { get { return CanPress ? Cursors.Hand : null; } }
    public string PressHint { get { return CanPress ? Lang.T("Click to see which programs hold the GPU's memory") : null; } }

    // The list of the programs that hold the GPU's memory is open.
    public bool Listing { get { return holders.IsOpen; } }
    public bool MayShow { get { return CanPress && !holders.IsOpen && Environment.TickCount64 - shut > 300; } }

    public void ShowHolders(Point at)
    {
        if (asking) return;
        asking = true;
        double used = Get("gpu_memory_used_bytes"), total = Get("gpu_memory_total_bytes");
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Holders h = null;
            try { h = Holders.Read(used); } catch (Exception) { }       // the list then says that there is none
            ui.Post(x =>
            {
                asking = false;
                if (!Asked || holders.IsOpen) return;
                holders.Items.Clear();
                if (h == null) holders.Items.Add(new Ui.Entry { Text = Lang.T("Windows does not tell which programs hold it."), IsEnabled = false });
                else
                {
                    holders.Items.Add(Line(Lang.T("GPU memory in use"), 0, h.Used, total > 0 ? total : 0));
                    holders.Items.Add(new Separator());
                    foreach (Holders.Program p in h.Top) holders.Items.Add(Line(p.Name, p.Count, p.Bytes));
                    holders.Items.Add(new Separator());
                    if (h.Others.Count > 0) holders.Items.Add(Line(Lang.T("Other programs"), h.Others.Count, h.Others.Bytes));
                    holders.Items.Add(Line(Lang.T("Windows and the driver"), 0, h.Rest));
                }
                holders.Open(at);
            }, null);
        });
    }

    static Ui.Entry Line(string name, int count, double bytes, double of = 0)
    {
        return new Ui.Entry
        {
            Text = name + (count > 1 ? " (" + count + ")" : ""),
            InputGestureText = bytes < 1073741824 && of == 0 ? Num(bytes / 1048576, "0") + " MB" : Num(bytes / 1073741824, "0.0") + (of > 0 ? " / " + Num(of / 1073741824, "0.0") : "") + " GB"
        };
    }

    void LetGo()
    {
        if (!dragging) return;
        dragging = false;
        if (!moved) return;
        Rectangle b = Bounds;
        Screen s = Screen.FromRectangle(b);
        Rectangle a = s.WorkingArea;
        screen = Native.MonitorId(s.DeviceName);
        place = Dragged;
        shareX = Share(b.X - a.X, a.Width - b.Width);
        shareY = Share(b.Y - a.Y, a.Height - b.Height);
        Save();
        Arrange();                          // back inside the screen, at that monitor's scaling
    }

    public static int Share(int at, int free)
    {
        return free <= 0 ? 0 : (int)Math.Max(0, Math.Min(10000, Math.Round(at * 10000.0 / free)));
    }

    int Px(float v) { return (int)Math.Round(v * scale); }

    // ---- figures ----

    // Somebody looks at the figures: here, or on the floating honeycomb.
    bool Asked { get { return on || also != null; } }

    // The floating honeycomb's map, while that is shown. It gets what the bar's map gets, and the figures come also when the
    // overlay itself is off. null: it is not shown.
    public Ui.MapView Also
    {
        set
        {
            if (value == also) return;
            Ui.MapView was = also;
            also = value;
            if (was != null) { was.Map.Show(null); was.Map.EndLoad(false); was.Map.Fetch(-1, false); was.Changed(); }
            timer.IsEnabled = Asked;
            Fresh();
            Poll();
        }
    }
    Ui.MapView[] Maps { get { return also == null ? new[] { map } : new[] { map, also }; } }

    // Another Basalt is followed from now on: the last one's figures and map go.
    public void Forget()
    {
        stats = null;
        problem = null;
        best = 0;
        foreach (Ui.MapView m in Maps) m.Map.EndLoad(false);
        ShowMap(null);
    }

    public void SetStatus(string text, Color c)
    {
        Status = text;
        Fill = Ui.Cells.Frozen(c);
        Fresh();
    }

    // The status is on the screen when this returns, for what then keeps this thread for a while.
    public void ShowNow() { Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded); }

    // percent: how much of the model is loaded, or -1 when none loads. The expert map fills up with it.
    // loaded: the model is on the GPU, and its map comes with the next figures.
    public void SetLoad(int percent, bool loaded)
    {
        foreach (Ui.MapView m in Maps)
        {
            if (percent >= 0) m.Map.Load(percent / 100.0); else m.Map.EndLoad(loaded);
            m.Changed();
        }
    }

    // share: how much of a file is downloaded, or checked, from 0 to 1. -1: that is over.
    public void SetFetch(double share, bool check)
    {
        foreach (Ui.MapView m in Maps) { m.Map.Fetch(share, check); m.Changed(); }
    }

    public void Close()
    {
        on = false;
        also = null;
        timer.Stop();
        holders.IsOpen = false;
        Undock();                           // or the space would stay reserved
        window.Dispose();
    }

    void Poll()
    {
        if (!Asked) return;
        if (on) Arrange();                  // follows monitors and the taskbar as they change
        // An open tray menu may lie under the overlay, so it stays in front.
        // Nothing is placed over a bar's reserved space, so it does not need this.
        if (on && !IsBar && (Whole == null || !Whole.IsOpen) && !holders.IsOpen) Native.KeepOnTop(Handle);
        if (polling) return;
        polling = true;
        bool wantMap = on && HasMap && !covered || also != null;
        Settings.Remote at = server.Far;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Dictionary<string, double> d = null;
            string why = null, answer = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (server.Answers(at))
                {
                    answer = server.Request(at, "GET", "/metrics?format=prometheus", null, 15000);
                    d = Figure.Parse(answer);
                    if (!d.ContainsKey("basalt_requests_running")) { why = Lang.T("Unexpected answer"); d = null; }
                }
            }
            catch (Exception e)
            {
                var http = e as System.Net.Http.HttpRequestException;
                why = http == null ? e is TimeoutException ? Lang.T("No answer in time") : e.GetType().Name
                    : http.StatusCode != null ? Lang.T("Basalt answered {0}", (int)http.StatusCode) : Lang.T("No connection");
                answer = e.ToString();
            }
            ExpertMap.Sample sample = null;
            if (d != null && wantMap)
            {
                // Without a map the bar still shows its figures.
                try { sample = ExpertMap.Read(server.Request(at, "GET", "/metrics", null, 15000)); } catch (Exception) { }
            }
            Note(server.Answers(at) ? why ?? "OK" : at == null ? "Not running" : "Not available", clock.ElapsedMilliseconds, why == null ? null : answer);
            ui.Post(x =>
            {
                polling = false;
                if (at != server.Far) return;       // another Basalt is followed since: these are the last one's
                stats = d; problem = why;
                if (Asked) ShowMap(sample);
            }, null);
        });
    }

    // Shows the figures anew, with this map or none.
    void ShowMap(ExpertMap.Sample sample)
    {
        foreach (Ui.MapView m in Maps) m.Map.Show(m == map && !(on && HasMap) ? null : sample);
        if (sample != null) best = Math.Max(best, sample.Best);
        foreach (Ui.MapView m in Maps) m.Changed();
        Fresh();
    }

    // The share of the lookups stands right before the map's first cell. It keeps its room when the map has none: giving
    // that room to the map could make it fit, the share would come back and take it again, and so on without an end.
    void Beside()
    {
        beside.X = map.Begin;
        share.Visibility = double.IsNaN(map.Map.Vram) ? Visibility.Collapsed : map.Empty ? Visibility.Hidden : Visibility.Visible;
    }

    // One entry in overlay.log each time the outcome changes.
    void Note(string outcome, long ms, string detail)
    {
        if (outcome == logged) return;
        logged = outcome;
        try
        {
            // A Basalt that keeps changing its mind, as another PC's may, does not fill the disk: the log starts anew.
            var file = new System.IO.FileInfo(server.OverlayLog);
            if (file.Exists && file.Length > 1024 * 1024) file.Delete();
            System.IO.File.AppendAllText(Place.Ready(server.OverlayLog), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + outcome + ", " + ms + " ms"
                + Environment.NewLine + (detail == null ? "" : detail.Substring(0, Math.Min(1500, detail.Length)) + Environment.NewLine));
        }
        catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { }
    }

    double Get(string name)
    {
        double v;
        return stats != null && stats.TryGetValue("basalt_" + name, out v) ? v : double.NaN;
    }

    static string Num(double v, string format) { return v.ToString(format, CultureInfo.InvariantCulture); }

    // ---- what is shown ----

    public event PropertyChangedEventHandler PropertyChanged;
    void Fresh() { if (Asked && PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); Beside(); }       // null: all of it

    public string Status { get; private set; } = "";
    public Brush Fill { get; private set; } = Ui.Cells.Frozen(Color.Gray);

    public string Jobs
    {
        get
        {
            double running = Get("requests_running"), waiting = Get("requests_waiting"), slots = Get("request_slots");
            if (double.IsNaN(running)) return problem == null ? "" : Lang.T("No figures: {0}", problem);
            string busy = double.IsNaN(slots) ? Lang.T("Requests") + ": " + Num(running, "0") : Lang.T("{0} of {1} slots busy", Num(running, "0"), Num(slots, "0"));
            return busy + (waiting > 0 ? ", " + Lang.T("{0} waiting", Num(waiting, "0")) : "");
        }
    }
    public Brush JobsInk { get { return Get("requests_waiting") > 0 ? Orange : Dim; } }

    public string Memory
    {
        get
        {
            double used = Get("gpu_memory_used_bytes"), total = Get("gpu_memory_total_bytes");
            return double.IsNaN(used) ? "" : "GPU " + Num(used / 1073741824, "0.0") + (total > 0 ? " / " + Num(total / 1073741824, "0.0") : "") + " GB";
        }
    }

    public string Heat
    {
        get
        {
            double temp = Get("gpu_temperature_celsius");
            return double.IsNaN(temp) ? "" : Num(temp, "0") + " \u00b0C";
        }
    }

    string Load { get { double v = Get("gpu_utilization_ratio"); return double.IsNaN(v) ? "" : Num(v * 100, "0") + "%"; } }
    string Power { get { double v = Get("gpu_power_watts"); return double.IsNaN(v) ? "" : Num(v, "0") + " W"; } }

    // Not every server gives all of them.
    static string Row(params string[] figures) { return string.Join("   ", Array.FindAll(figures, f => f != "")); }

    public string Held { get { return Row(Memory, Heat); } }
    public string Work { get { return Row(Load == "" ? "" : Lang.T("GPU load") + " " + Load, Power); } }
    public string Card { get { return Row(Memory, Load == "" ? "" : Lang.T("Load {0}", Load), Power, Heat); } }

    public string Context { get { return Figure.Context(Get); } }

    double Rate { get { return Get("decode_tokens_per_second"); } }
    double Reads { get { return Get("prefill_tokens_per_second"); } }

    public string Speed { get { return double.IsNaN(Rate) ? "-" : Num(Rate, "#,0"); } }
    // The page's colour for the speed: hotter as it nears the best, and plain while nothing is generated.
    public Brush SpeedInk
    {
        get
        {
            double speed = Rate;
            if (!(speed > 0)) return White;
            double top = Math.Max(400, Math.Ceiling(Math.Max(best, speed) * 1.1 / 100) * 100);
            return Ui.Cells.Frozen(Comb.HeatAt(Math.Max(.56, speed / top), 1));
        }
    }
    public string Reading { get { return Reads > 0 ? Lang.T("reading {0} tok/s", Num(Reads, "#,0")) : ""; } }

    // The panel has room for one of the two speeds.
    bool OnlyReads { get { return Rate < 1 && Reads > 0; } }
    public string Number { get { return OnlyReads ? Num(Reads, "#,0") : Speed; } }
    public Brush NumberInk { get { return OnlyReads ? White : SpeedInk; } }
    public string NumberUnit { get { return OnlyReads ? Lang.T("tok/s reading") : double.IsNaN(Rate) ? "" : "tok/s"; } }

    public string Vram { get { double v = double.IsNaN(map.Map.Vram) && also != null ? also.Map.Vram : map.Map.Vram; return double.IsNaN(v) ? "" : Num(v * 100, "0.0") + "%"; } }
    public string InVram { get { return Lang.T("in VRAM"); } }
}
