using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

// A monitor's window while a screenshot is taken: it shows what the monitor showed when the key was pressed, darker but for
// the picked part, and what is drawn on that. There is one for each monitor, as each has its own scale, and together they
// cover everything, so that nothing under them is clicked by mistake.
sealed class Veil : Window
{
    static readonly Brush Dark = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(120, 0, 0, 0)), Ground = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(225, 18, 20, 23));
    // A box for words with nothing around them, so that they stand where they will be drawn.
    static readonly ControlTemplate Bare = (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate TargetType='TextBox' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>"
        + "<Border BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Background='{TemplateBinding Background}'>"
        + "<ScrollViewer x:Name='PART_ContentHost' Margin='0' Padding='0' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/></Border></ControlTemplate>");
    const double Letters = 18;      // the size of what is typed, at 100% scale

    readonly Shot shot;
    readonly Shot.Part part;
    readonly Look look;
    readonly Canvas over = new Canvas();
    readonly Bars bars;
    TextBox typing;
    bool closing;

    // Opens one on each monitor. The one under the mouse has the keyboard.
    public static List<Veil> Open(Shot shot)
    {
        // What is open closes with the screenshot, also when one of them does not come up: no monitor is left covered.
        var all = new List<Veil>();
        shot.Ended += () => { foreach (Veil v in all) if (!v.closing) v.Close(); };
        foreach (Shot.Part p in shot.Parts) all.Add(new Veil(shot, p));
        Shot.Part first = shot.At(Ui.Pane.Mouse());
        foreach (Veil v in all.OrderBy(x => x.part == first)) v.Open(v.part == first);
        // With another program in front the screen would stand still for nothing: it is over then.
        foreach (Veil v in all)
            v.Deactivated += (s, e) => v.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!shot.Over && !all.Any(x => x.IsActive)) shot.Close(); }));
        return all;
    }

    Veil(Shot shot, Shot.Part part)
    {
        Shell.Ready();
        this.shot = shot;
        this.part = part;
        Title = "Basalt screenshot";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Made on its own monitor, as Pane's windows are: WPF counts places in units of the main monitor's scale.
        float main = Native.Scale(System.Windows.Forms.Screen.PrimaryScreen.Bounds);
        Left = (part.Area.X + 60) / main;
        Top = (part.Area.Y + 60) / main;
        Width = Height = 200;
        // Windows Forms runs the message loop, and would keep the keyboard's messages to itself.
        ElementHost.EnableModelessKeyboardInterop(this);

        var seen = new Image { Source = part.Seen, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(seen, BitmapScalingMode.NearestNeighbor);
        look = new Look(this);
        var all = new Grid();
        all.Children.Add(seen);
        all.Children.Add(look);
        all.Children.Add(over);
        Content = all;
        bars = new Bars(shot, part, over);

        look.MouseLeftButtonDown += (s, e) => { shot.Settle(); look.CaptureMouse(); shot.Down(Ui.Pane.Mouse()); };
        look.MouseMove += (s, e) => { System.Drawing.Point p = Ui.Pane.Mouse(); if (look.IsMouseCaptured) shot.Move(p); else look.Cursor = Hand(shot.Grip(p)); };
        look.MouseLeftButtonUp += (s, e) => { if (!look.IsMouseCaptured) return; look.ReleaseMouseCapture(); shot.Up(Ui.Pane.Mouse()); };
        shot.Changed += Redraw;
        shot.Settling += Typed;
        shot.Typing += Type;
        SizeChanged += (s, e) => Redraw();
        Closed += (s, e) => { shot.Changed -= Redraw; shot.Settling -= Typed; shot.Typing -= Type; shot.Close(); };
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { closing = true; base.OnClosing(e); }

    public IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

    void Open(bool front)
    {
        ShowActivated = front;
        IntPtr window = new WindowInteropHelper(this).EnsureHandle();
        // Twice: on a monitor with another scale WPF gives it another size first.
        for (int i = 0; i < 2 && Native.Area(window) != part.Area; i++) Native.Put(window, part.Area);
        Show();
        for (int i = 0; i < 2 && Native.Area(window) != part.Area; i++) Native.Put(window, part.Area);
        if (!front) return;
        Activate();
        Native.SetForegroundWindow(window);
        Focus();
    }

    double Scale { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }

    // The picked part in this window's own points. It can lie beside the window, on another monitor.
    Rect Picked
    {
        get
        {
            double s = Scale;
            System.Drawing.Rectangle a = shot.Area;
            return new Rect((a.X - part.Area.X) / s, (a.Y - part.Area.Y) / s, a.Width / s, a.Height / s);
        }
    }

    void Redraw()
    {
        bars.By = shot.Has ? Picked : Rect.Empty;
        bars.Room = new Size(look.ActualWidth, look.ActualHeight);
        bars.Show();
        look.InvalidateVisual();
    }

    Cursor Hand(int grip)
    {
        if (grip == 0) return Cursors.Cross;
        if (grip == Shot.Inside) return shot.With == Shot.Tool.None ? Cursors.SizeAll : shot.With == Shot.Tool.Text ? Cursors.IBeam : Cursors.Cross;
        return grip == 3 || grip == 12 ? Cursors.SizeNWSE : grip == 6 || grip == 9 ? Cursors.SizeNESW : (grip & 5) != 0 ? Cursors.SizeWE : Cursors.SizeNS;
    }

    // ---- words ----

    // The text tool was clicked there: a box opens in which the words are typed. Enter, or anything else that is done, keeps them.
    void Type(System.Drawing.Point at)
    {
        if (shot.At(at) != part) return;
        double s = Scale;
        var ink = new SolidColorBrush(shot.Ink);
        var edge = new SolidColorBrush(Color.FromArgb(150, shot.Ink.R, shot.Ink.G, shot.Ink.B));
        var box = typing = new TextBox { Template = Bare, FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold, FontSize = Letters, Foreground = ink, CaretBrush = ink,
            Background = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(1, 0, 0, 0)), BorderBrush = edge, BorderThickness = new Thickness(1), Padding = new Thickness(0), MinWidth = 30, ContextMenu = null };
        // The mouse is at the middle of the first letter's height.
        Canvas.SetLeft(box, Math.Round((at.X - part.Area.X) / s) - 3);
        Canvas.SetTop(box, Math.Round((at.Y - part.Area.Y) / s) - 13);
        over.Children.Add(box);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (typing == box) box.Focus(); }));
    }

    // What was typed is drawn where it stood.
    void Typed()
    {
        TextBox box = typing;
        if (box == null) return;
        typing = null;
        over.Children.Remove(box);
        double s = Scale;
        // Inside its edge of one point, and the two that a box leaves before its first letter.
        var at = new Point(Math.Round((Canvas.GetLeft(box) + 3) * s) + part.Area.X, Math.Round((Canvas.GetTop(box) + 1) * s) + part.Area.Y);
        shot.Add(new Mark.Words(box.Text.Trim(), shot.Ink, Letters * s, at));
        Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        Key k = e.Key == Key.System ? e.SystemKey : e.Key;
        // Ctrl alone: with Alt it is AltGr, which types a letter's third sign, such as the euro on E.
        bool ctrl = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control;
        int far = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        e.Handled = true;
        if (ctrl && k == Key.S) shot.Act(Shot.Job.Save);
        else if (ctrl && k == Key.E) shot.Act(Shot.Job.Explain);
        else if (typing != null)
        {
            // In the box the other keys are its own: Esc drops what is typed, and not the screenshot.
            if (k == Key.Escape) { TextBox box = typing; typing = null; over.Children.Remove(box); Focus(); }
            else if (k == Key.Enter) Typed();
            else e.Handled = false;
        }
        else if (k == Key.Escape) shot.Close();
        else if (ctrl && k == Key.C) shot.Act(Shot.Job.Copy);
        else if (ctrl && k == Key.Z) shot.Undo();
        else if (k == Key.Left) shot.Nudge(-far, 0);
        else if (k == Key.Right) shot.Nudge(far, 0);
        else if (k == Key.Up) shot.Nudge(0, -far);
        else if (k == Key.Down) shot.Nudge(0, far);
        else e.Handled = false;
        base.OnPreviewKeyDown(e);
    }

    // What lies over the monitor's picture: the dark, the picked part's edge with its grips and its size, and what is drawn.
    sealed class Look : FrameworkElement
    {
        readonly Veil veil;
        public Look(Veil veil) { this.veil = veil; }

        protected override void OnRender(DrawingContext d)
        {
            Shot shot = veil.shot;
            double s = veil.Scale, dot = 1 / s;
            var all = new Rect(0, 0, ActualWidth, ActualHeight);
            d.DrawRectangle(Brushes.Transparent, null, all);        // the mouse finds it everywhere
            if (shot.Over) return;
            if (!shot.Has)
            {
                d.DrawRectangle(Dark, null, all);
                Label(d, Lang.T("Drag over what the screenshot shall show. Esc closes."), new Point(all.Width / 2, all.Height / 2), 15, true);
                return;
            }
            Rect picked = veil.Picked;
            d.DrawGeometry(Dark, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(picked)));
            // What is drawn is in the screen's pixels: a pixel is 1/scale of this window's points.
            d.PushClip(new RectangleGeometry(picked));
            d.PushTransform(new ScaleTransform(dot, dot));
            d.PushTransform(new TranslateTransform(-veil.part.Area.X, -veil.part.Area.Y));
            foreach (Mark m in shot.Marks) m.Draw(d);
            if (shot.Drawn != null) shot.Drawn.Draw(d);
            d.Pop(); d.Pop(); d.Pop();
            // The edge is one pixel wide and lies around the part, not on it.
            Rect edge = Rect.Inflate(picked, dot / 2, dot / 2);
            var black = new Pen(Brushes.Black, dot);
            var white = new Pen(Brushes.White, dot) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) };
            d.DrawRectangle(null, black, edge);
            d.DrawRectangle(null, white, edge);
            if (shot.Settled)
                foreach (double x in new[] { picked.Left, picked.Left + picked.Width / 2, picked.Right })
                    foreach (double y in new[] { picked.Top, picked.Top + picked.Height / 2, picked.Bottom })
                        if (x != picked.Left + picked.Width / 2 || y != picked.Top + picked.Height / 2)
                            d.DrawRectangle(Brushes.White, black, new Rect(Math.Round(x * s) / s - 3, Math.Round(y * s) / s - 3, 6, 6));
            // Its size in pixels, over its upper left corner, or in it where the monitor ends there.
            string size = shot.Area.Width + " × " + shot.Area.Height;
            double top = picked.Top - 26;
            Label(d, size, new Point(Math.Max(2, picked.Left), top < 2 ? picked.Top + 6 : top), 12, false);
        }

        // Light words on a dark ground. middle: the place is their middle, else their upper left corner.
        void Label(DrawingContext d, string words, Point at, double size, bool middle)
        {
            var t = new FormattedText(words, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double wide = t.Width + 16, high = t.Height + 8;
            var box = middle ? new Rect(at.X - wide / 2, at.Y - high / 2, wide, high) : new Rect(at.X, at.Y, wide, high);
            d.DrawRoundedRectangle(Ground, null, box, 6, 6);
            d.DrawText(t, new Point(box.X + 8, box.Y + 4));
        }
    }
}
