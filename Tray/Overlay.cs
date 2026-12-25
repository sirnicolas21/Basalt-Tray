using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

// Live figures, as a small always-on-top panel or as a bar along the top or bottom of a monitor.
// The panel can be dragged. The bar reserves its space like the taskbar, so maximized windows end at it.
// Right-click for the tray menu. Locked, the mouse goes through to what is under it.
class Overlay : Form
{
    // In English: each is shown through Lang.T.
    static readonly string[] Places = { "Top left", "Top middle", "Top right", "Bottom left", "Bottom middle", "Bottom right" };
    const int Dragged = 6;              // a place of its own, kept as a share of the free space
    const int BarTop = 7, BarBottom = 8;
    const int OneLine = 30, TwoLines = 56;
    static readonly int BarMessage = Native.RegisterWindowMessageW("BasaltTray.Bar");
    static readonly int TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
    static readonly int[] Levels = { 100, 85, 70, 55, 40, 25 };

    public new readonly ToolStripMenuItem Menu = new ToolStripMenuItem("Overlay");
    readonly Server server;
    readonly Settings settings;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    readonly System.Windows.Forms.Timer frames = new System.Windows.Forms.Timer { Interval = 80 };
    readonly ExpertMap map = new ExpertMap();
    Rectangle mapArea;                  // empty while the map is not drawn
    int lastFrame;
    bool on, locked, polling, dragging, moved, twoLines;
    int level, place, shareX, shareY;   // shares are in 1/10000
    Point grip;                         // where in the panel the mouse took hold
    string screen;                      // id of the chosen monitor; the main one is used while it is unplugged
    string status = "";
    Color color = Color.Gray;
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
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(18, 20, 23);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        TakeSettings();
        Menu.DropDownItems.Add("...");                          // gives the item its arrow; filled when opened
        Menu.DropDownOpening += (s, e) => FillMenu();
        timer.Tick += (s, e) => Poll();
        frames.Tick += (s, e) => Animate();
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

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8;      // layered, tool window, no focus on click, topmost
            if (locked) p.ExStyle |= 0x20;                      // the mouse goes through
            return p;
        }
    }

    // ---- menu ----

    void FillMenu()
    {
        Menu.DropDownItems.Clear();
        Menu.DropDownItems.Add(Choice(Lang.T("Show overlay"), on, () => on = !on));
        Menu.DropDownItems.Add(Choice(Lang.T("Lock (clicks go through)"), locked, () => locked = !locked));
        var monitors = new ToolStripMenuItem(Lang.T("Monitor"));
        Screen now = Target();
        int n = 0;
        foreach (Screen s in Screen.AllScreens)
        {
            string name = s.DeviceName;
            monitors.DropDownItems.Add(Choice(++n + ": " + s.Bounds.Width + " x " + s.Bounds.Height + (s.Primary ? " (" + Lang.T("main") + ")" : ""),
                s.DeviceName == now.DeviceName, () => screen = Native.MonitorId(name)));
        }
        var places = new ToolStripMenuItem(Lang.T("Position"));
        for (int i = 0; i < Places.Length; i++) { int x = i; places.DropDownItems.Add(Choice(Lang.T(Places[i]), place == i, () => place = x)); }
        places.DropDownItems.Add(Choice(Lang.T("Where I dragged it"), place == Dragged, () => place = Dragged));
        places.DropDownItems.Add(new ToolStripSeparator());
        places.DropDownItems.Add(Choice(Lang.T("Bar along the top"), place == BarTop, () => place = BarTop));
        places.DropDownItems.Add(Choice(Lang.T("Bar along the bottom"), place == BarBottom, () => place = BarBottom));
        ToolStripMenuItem lines = Choice(Lang.T("Two-line bar with expert map"), twoLines, () => twoLines = !twoLines);
        lines.Enabled = IsBar;
        var levels = new ToolStripMenuItem(Lang.T("Opacity"));
        foreach (int l in Levels) { int x = l; levels.DropDownItems.Add(Choice(l + "%", level == l, () => level = x)); }
        Menu.DropDownItems.AddRange(new ToolStripItem[] { monitors, places, lines, levels });
    }

    ToolStripMenuItem Choice(string text, bool chosen, Action set)
    {
        return new ToolStripMenuItem(text, null, (s, e) => { set(); Save(); Apply(); }) { Checked = chosen };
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
        timer.Enabled = on;
        if (!on || !HasMap) ShowMap(null);
        if (!on) { Undock(); Hide(); return; }
        UpdateStyles();                     // applies the lock
        Cursor = locked || IsBar ? Cursors.Default : Cursors.SizeAll;
        // Never quite 1: WinForms then drops what makes the window see-through, and the level before stays.
        Opacity = Math.Min(level, 99.9) / 100.0;
        Arrange();
        if (!Visible) Show();
        if (!covered) Native.KeepOnTop(Handle);
        Invalidate();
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
        int w = Px(212), h = Px(94), gap = Px(12);
        int x = place % 3 == 0 ? a.Left + gap : place % 3 == 1 ? a.Left + (a.Width - w) / 2 : a.Right - w - gap;
        int y = place < 3 ? a.Top + gap : a.Bottom - h - gap;
        if (place == Dragged)
        {
            x = a.Left + (int)((long)(a.Width - w) * shareX / 10000);
            y = a.Top + (int)((long)(a.Height - h) * shareY / 10000);
        }
        var b = new Rectangle(x, y, w, h);
        if (b == Bounds && Region != null) return;
        Bounds = b;
        using (var path = new GraphicsPath())
        {
            int d = Px(16);
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(w - d, 0, d, d, 270, 90);
            path.AddArc(w - d, h - d, d, d, 0, 90);
            path.AddArc(0, h - d, d, d, 90, 90);
            path.CloseFigure();
            Region old = Region;
            Region = new Region(path);
            if (old != null) old.Dispose();
        }
        Invalidate();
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
        if (Region != null) { Region old = Region; Region = null; old.Dispose(); }
        if (Bounds == barArea) return;
        Bounds = barArea;
        Invalidate();
    }

    void Undock()
    {
        if (!docked) return;
        docked = covered = false;
        barFor = null;
        Native.BarRemove(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == BarMessage)
        {
            int what = m.WParam.ToInt32();
            if (what == 1) Recheck();                       // the taskbar or another bar changed
            else if (what == 2 && docked)                   // a full-screen window opened or closed
            {
                covered = m.LParam != IntPtr.Zero;
                if (covered) Native.KeepUnder(Handle); else Native.KeepOnTop(Handle);
            }
            return;
        }
        if (m.Msg == TaskbarCreated && docked)              // Explorer restarted and forgot the bar
        {
            docked = covered = false;
            barFor = null;
            Recheck();
        }
        // A new scale: Arrange sees it at the next poll. WinForms would resize the window by itself here.
        if (m.Msg == 0x02E0) { DefWndProc(ref m); return; }
        if (m.Msg == 0x0112 && ((int)m.WParam.ToInt64() & 0xFFF0) == 0xF060) return;      // Alt+F4: it is closed from the tray menu only
        base.WndProc(ref m);
        if (!docked) return;
        if (m.Msg == 0x6) Native.BarActivated(Handle);      // WM_ACTIVATE
        else if (m.Msg == 0x47) Native.BarMoved(Handle);    // WM_WINDOWPOSCHANGED
    }

    // Later, because Windows may still be in the middle of placing bars.
    void Recheck()
    {
        recheck = true;
        ui.Post(_ => { if (on && !IsDisposed) Arrange(); }, null);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Undock();                           // or the space would stay reserved
        base.OnHandleDestroyed(e);
    }

    // ---- mouse ----

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || IsBar) return;
        dragging = true;
        moved = false;
        grip = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        var p = new Point(Cursor.Position.X - grip.X, Cursor.Position.Y - grip.Y);
        if (!moved && Math.Abs(p.X - Left) + Math.Abs(p.Y - Top) < 4) return;    // a click, not a drag
        moved = true;
        Location = p;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Drop();
        else if (e.Button == MouseButtons.Right)
        {
            Native.SetForegroundWindow(Handle);         // or the menu would not close on a click elsewhere
            ((ContextMenuStrip)Menu.Owner).Show(Cursor.Position);
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) Drop();
    }

    void Drop()
    {
        if (!dragging) return;
        dragging = false;
        if (!moved) return;
        Screen s = Screen.FromRectangle(Bounds);
        Rectangle a = s.WorkingArea;
        screen = Native.MonitorId(s.DeviceName);
        place = Dragged;
        shareX = Share(Left - a.Left, a.Width - Width);
        shareY = Share(Top - a.Top, a.Height - Height);
        Save();
        Arrange();                          // back inside the screen, at that monitor's scaling
    }

    static int Share(int at, int free)
    {
        return free <= 0 ? 0 : (int)Math.Max(0, Math.Min(10000, Math.Round(at * 10000.0 / free)));
    }

    int Px(float v) { return (int)Math.Round(v * scale); }

    // ---- figures ----

    // Another Basalt is followed from now on: the last one's figures and map go.
    public void Forget()
    {
        stats = null;
        problem = null;
        best = 0;
        map.EndLoad(false);
        ShowMap(null);
        if (on) Invalidate();
    }

    public void SetStatus(string text, Color c)
    {
        status = text;
        color = c;
        if (on) Invalidate();
    }

    // percent: how much of the model is loaded, or -1 when none loads. The expert map fills up with it.
    // loaded: the model is on the GPU, and its map comes with the next figures.
    public void SetLoad(int percent, bool loaded)
    {
        bool was = map.Loading;
        if (percent >= 0) map.Load(percent / 100.0); else map.EndLoad(loaded);
        if (!on || !was && !map.Loading) return;
        if (map.Loading && !frames.Enabled) { lastFrame = Environment.TickCount; frames.Start(); }
        if (was != map.Loading) Invalidate();
    }

    // share: how much of a file is downloaded, or checked, from 0 to 1. -1: that is over.
    public void SetFetch(double share, bool check)
    {
        bool all = map.Fetch(share, check);
        if (!on) return;
        if (share >= 0 && HasMap && !covered && !frames.Enabled) { lastFrame = Environment.TickCount; frames.Start(); }
        if (all) Invalidate();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        on = false;
        timer.Stop();
        frames.Stop();
        Undock();
        base.OnFormClosed(e);
    }

    void Poll()
    {
        if (!on || IsDisposed) return;
        Arrange();                          // follows monitors and the taskbar as they change
        // An open tray menu may lie under the overlay, so it stays in front.
        // Nothing is placed over a bar's reserved space, so it does not need this.
        if (!IsBar && (Menu.Owner == null || !Menu.Owner.Visible)) Native.KeepOnTop(Handle);
        if (polling) return;
        polling = true;
        bool wantMap = HasMap && !covered;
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
                    d = Parse(answer);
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
                if (IsDisposed || !on) return;
                ShowMap(HasMap ? sample : null);
                Invalidate();
            }, null);
        });
    }

    void ShowMap(ExpertMap.Sample sample)
    {
        map.Show(sample);
        if (sample != null) best = Math.Max(best, sample.Best);
        if (sample == null && !map.Loading && !(HasMap && map.Fetching)) { frames.Stop(); mapArea = Rectangle.Empty; }
        else if (!frames.Enabled) { lastFrame = Environment.TickCount; frames.Start(); }
    }

    void Animate()
    {
        int now = Environment.TickCount;
        float dt = Math.Min(.25f, (now - lastFrame) / 1000f);
        lastFrame = now;
        bool loading = map.Loading;
        if (covered || !map.Step(dt)) frames.Stop();        // the next sample starts it again
        if (loading && !map.Loading) { mapArea = Rectangle.Empty; Invalidate(); }      // the full comb waited, and no map came
        else if (!mapArea.IsEmpty) Invalidate(Rectangle.Intersect(map.Moving, mapArea));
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
            System.IO.File.AppendAllText(server.OverlayLog, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + outcome + ", " + ms + " ms"
                + Environment.NewLine + (detail == null ? "" : detail.Substring(0, Math.Min(1500, detail.Length)) + Environment.NewLine));
        }
        catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { }
    }

    // The figures that are shown, each with the most that it can be. One below zero or above that is no figure:
    // a server that is not well sent it. It is left out, and shown like one that is missing.
    static readonly Dictionary<string, double> most = new Dictionary<string, double>
    {
        { "basalt_decode_tokens_per_second", 99999 }, { "basalt_prefill_tokens_per_second", 999999 },
        { "basalt_gpu_memory_used_bytes", 1e13 }, { "basalt_gpu_memory_total_bytes", 1e13 }, { "basalt_gpu_temperature_celsius", 200 },
        { "basalt_requests_running", 9999 }, { "basalt_requests_waiting", 9999 }, { "basalt_request_slots", 9999 },
        { "basalt_kv_cache_used_tokens", 1e9 }, { "basalt_kv_cache_capacity_tokens", 1e9 },
    };

    // Prometheus text: name{labels} value. Labels are dropped, and the first series of a name is kept.
    // A value that is no number, or beyond what that figure can be, is left out: what draws these relies on plain numbers.
    // Basalt has a few dozen figures. An answer with thousands is not kept whole: it may be another PC's.
    public static Dictionary<string, double> Parse(string text)
    {
        var d = new Dictionary<string, double>();
        foreach (string line in text.Split(new[] { '\n' }))
        {
            if (d.Count >= 2000) break;
            if (line.Length == 0 || line[0] == '#') continue;
            int name = line.IndexOfAny(new[] { '{', ' ' }), value = line.LastIndexOf(' ');
            double v, top;
            if (name <= 0 || !double.TryParse(line.Substring(value + 1), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
            string key = line.Substring(0, name);
            bool plain = most.TryGetValue(key, out top) ? v >= 0 && v <= top : Math.Abs(v) <= 1e15;
            if (plain && !d.ContainsKey(key)) d[key] = v;
        }
        return d;
    }

    double Get(string name)
    {
        double v;
        return stats != null && stats.TryGetValue("basalt_" + name, out v) ? v : double.NaN;
    }

    static string Num(double v, string format) { return v.ToString(format, System.Globalization.CultureInfo.InvariantCulture); }

    string Jobs()
    {
        double running = Get("requests_running"), waiting = Get("requests_waiting"), slots = Get("request_slots");
        if (double.IsNaN(running)) return problem == null ? "" : Lang.T("No figures: {0}", problem);
        string busy = double.IsNaN(slots) ? Lang.T("Requests") + ": " + Num(running, "0") : Lang.T("{0} of {1} slots busy", Num(running, "0"), Num(slots, "0"));
        return busy + (waiting > 0 ? ", " + Lang.T("{0} waiting", Num(waiting, "0")) : "");
    }

    string Memory()
    {
        double used = Get("gpu_memory_used_bytes"), total = Get("gpu_memory_total_bytes");
        return double.IsNaN(used) ? "" : "GPU " + Num(used / 1073741824, "0.0") + (total > 0 ? " / " + Num(total / 1073741824, "0.0") : "") + " GB";
    }

    string Heat()
    {
        double temp = Get("gpu_temperature_celsius");
        return double.IsNaN(temp) ? "" : Num(temp, "0") + " \u00b0C";
    }

    string Context()
    {
        double used = Get("kv_cache_used_tokens"), room = Get("kv_cache_capacity_tokens");
        return double.IsNaN(used) ? "" : Lang.T("Context {0}", Num(used / 1000, "#,0") + "k" + (room > 0 ? " / " + Num(room / 1000, "#,0") + "k" : ""));
    }

    // The page's colour for the speed: hotter as it nears the best, and plain while nothing is generated.
    Color SpeedColor(double speed)
    {
        if (!(speed > 0)) return Color.White;
        double top = Math.Max(400, Math.Ceiling(Math.Max(best, speed) * 1.1 / 100) * 100);
        return Comb.HeatAt(Math.Max(.56, speed / top), 1);
    }

    void PaintBar(Graphics g)
    {
        using (var small = new Font("Segoe UI", 13 * scale, GraphicsUnit.Pixel))
        using (var big = new Font("Segoe UI", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var dot = new SolidBrush(color))
        using (var dim = new SolidBrush(Color.FromArgb(165, 172, 180)))
        using (var row = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        {
            // Line 0 is the only one, 1 and 2 are the two of the higher bar.
            Func<string, Font, float> width = (t, f) => g.MeasureString(t, f, int.MaxValue, row).Width;
            Action<string, Font, Brush, float, float, int> put = (t, f, b, x, w, line) => g.DrawString(t, f, b, line == 0
                ? new RectangleF(x, 0, w + 1, Height) : new RectangleF(x, line == 1 ? Px(4) : Px(28), w + 1, Px(24)), row);
            int upper = twoLines ? 1 : 0, lower = twoLines ? 2 : 0;
            Brush jobs = Get("requests_waiting") > 0 ? Brushes.Orange : dim;

            g.FillEllipse(dot, Px(12), ((twoLines ? 2 * Px(4) + Px(24) : Height) - Px(9)) / 2f, Px(9), Px(9));
            put(status, small, Brushes.White, Px(26), Px(190), upper);
            // Fixed columns, so the row does not shift as the figures change.
            double speed = Get("decode_tokens_per_second"), reading = Get("prefill_tokens_per_second");
            float at = Px(226);
            string number = double.IsNaN(speed) ? "-" : Num(speed, "#,0");
            using (var hot = new SolidBrush(SpeedColor(speed))) put(number, big, hot, at, width(number, big), upper);
            put("tok/s", small, dim, at + width(number, big) - Px(3), width("tok/s", small), upper);
            if (!twoLines) at += Px(96);
            if (reading > 0)
            {
                string t = Lang.T("reading {0} tok/s", Num(reading, "#,0"));
                put(t, small, dim, at, width(t, small), lower);
            }
            at += Px(150);
            if (twoLines) put(Jobs(), small, jobs, Px(26), Px(200), 2);
            else
            {
                put(Jobs(), small, jobs, at, width(Jobs(), small), 0);
                at += width(Jobs(), small);
            }

            float right = Width - Px(12);
            if (!twoLines)
            {
                foreach (string t in new[] { Heat(), Memory(), Context() })
                {
                    if (t.Length == 0) continue;
                    float w = width(t, small);
                    if (right - w < at + Px(16)) break;         // a narrow monitor shows fewer
                    put(t, small, dim, right - w, w, 0);
                    right -= w + Px(20);
                }
                return;
            }

            string card = Memory() + "   " + Heat();
            put(Context(), small, dim, right - width(Context(), small), width(Context(), small), 1);
            put(card, small, dim, right - width(card, small), width(card, small), 2);
            right -= Math.Max(width(card, small), width("GPU 88.8 / 88.8 GB   88 \u00b0C", small));

            // The expert map takes what is free in between, behind the share of lookups that VRAM served.
            float label = double.IsNaN(map.Vram) ? 0 : width("100.0%", big) + Px(8);
            mapArea = Rectangle.Empty;
            if (!map.Place(new RectangleF(at + label, Px(3), right - Px(20) - at - label, Height - 2 * Px(3)), scale)) return;
            mapArea = Rectangle.Intersect(map.Area, ClientRectangle);
            if (label > 0)
            {
                string share = Num(map.Vram * 100, "0.0") + "%";
                put(share, big, Brushes.White, map.Left - label, width(share, big), 1);
                put(Lang.T("in VRAM"), small, dim, map.Left - label, label, 2);
            }
            map.Paint(g);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        if (IsBar)
        {
            // Between samples only the map moves.
            if (!mapArea.IsEmpty && mapArea.Contains(e.ClipRectangle)) map.Paint(g); else PaintBar(g);
            return;
        }
        double speed = Get("decode_tokens_per_second"), reading = Get("prefill_tokens_per_second");
        bool reads = speed < 1 && reading > 0;

        using (var dot = new SolidBrush(color)) g.FillEllipse(dot, Px(12), Px(12), Px(9), Px(9));
        using (var small = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel))
        using (var big = new Font("Segoe UI", 25 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var dim = new SolidBrush(Color.FromArgb(165, 172, 180)))
        using (var cut = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
        {
            g.DrawString(status, small, Brushes.White, new RectangleF(Px(25), Px(8), Px(180), Px(18)), cut);
            double shown = reads ? reading : speed;
            string number = double.IsNaN(shown) ? "-" : Num(shown, "#,0");
            // Typographic: measures the digits alone, without padding.
            using (var hot = new SolidBrush(reads ? Color.White : SpeedColor(speed))) g.DrawString(number, big, hot, Px(12), Px(24), StringFormat.GenericTypographic);
            float after = Px(12) + g.MeasureString(number, big, PointF.Empty, StringFormat.GenericTypographic).Width + Px(4);
            if (!double.IsNaN(shown)) g.DrawString(reads ? Lang.T("tok/s reading") : "tok/s", small, dim, after, Px(37));
            g.DrawString(Jobs(), small, Get("requests_waiting") > 0 ? Brushes.Orange : dim, Px(9), Px(56));
            g.DrawString(Memory() + "   " + Heat(), small, dim, Px(9), Px(72));
        }
    }
}
