using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

// The two bars by the picked part of a screenshot: the tools to draw on it with, at its side, and what to do with it, under
// it. They look like the tray's other things that float over programs, dark in either look of Windows.
sealed class Bars
{
    static readonly Brush Ground = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(240, 18, 20, 23)), Edge = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(90, 255, 255, 255)),
        Light = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(228, 231, 235)), Over = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(46, 255, 255, 255)),
        Picked = Ui.Cells.Frozen(System.Drawing.Color.FromArgb(110, 59, 156, 255));
    static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
    const double Gap = 6;

    // A button of a bar. On: its tool is the one in the hand.
    sealed class Key : Border
    {
        bool on, over;
        public bool On { set { on = value; Background = on ? Picked : over ? Over : Brushes.Transparent; } }

        public Key(UIElement face, string tip, Action does)
        {
            MinWidth = Height = 30;
            CornerRadius = new CornerRadius(6);
            Margin = new Thickness(1);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            ToolTip = tip;
            Child = face;
            MouseEnter += (s, e) => { over = true; On = on; };
            MouseLeave += (s, e) => { over = false; On = on; };
            MouseLeftButtonDown += (s, e) => e.Handled = true;
            MouseLeftButtonUp += (s, e) => { e.Handled = true; does(); };
        }
    }

    readonly Shot shot;
    readonly Shot.Part part;
    readonly Border tools, acts, inks;
    readonly Dictionary<Shot.Tool, Key> keys = new Dictionary<Shot.Tool, Key>();
    readonly Ellipse ink = new Ellipse { Width = 16, Height = 16, Stroke = Light, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Key colour;

    public Bars(Shot shot, Shot.Part part, Canvas on)
    {
        this.shot = shot;
        this.part = part;
        var side = new StackPanel();
        Tool(side, Shot.Tool.Pen, Glyph("\uE70F"), Lang.T("Pen"));
        Tool(side, Shot.Tool.Line, Drawing("M3,13 L13,3", false), Lang.T("Line"));
        Tool(side, Shot.Tool.Arrow, Drawing("M3,13 L13,3 M13,3 L7,3.6 M13,3 L12.4,9", false), Lang.T("Arrow"));
        Tool(side, Shot.Tool.Box, Drawing("M2.5,4 H13.5 V12 H2.5 Z", false), Lang.T("Rectangle"));
        Tool(side, Shot.Tool.Marker, Glyph("\uE7E6"), Lang.T("Marker"));
        Tool(side, Shot.Tool.Text, new TextBlock { Text = "A", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Lang.T("Text"));
        Tool(side, Shot.Tool.Blur, Drawing("M2,2 H6 V6 H2 Z M10,2 H14 V6 H10 Z M6,6 H10 V10 H6 Z M2,10 H6 V14 H2 Z M10,10 H14 V14 H10 Z", true), Lang.T("Blur, for what is not to be read"));
        colour = new Key(ink, Lang.T("Colour"), () => { inks.Visibility = inks.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; Place(); });
        side.Children.Add(colour);
        side.Children.Add(new Key(Glyph("\uE7A7"), Lang.T("Undo") + " (Ctrl+Z)", shot.Undo));
        tools = Bar(side);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Key(Named("\uE8C8", Lang.T("Copy")), Lang.T("Copy to the clipboard") + " (Ctrl+C)", () => shot.Act(Shot.Job.Copy)));
        row.Children.Add(new Key(Named("\uE74E", Lang.T("Save")), Lang.T("Save as a PNG file") + " (Ctrl+S)", () => shot.Act(Shot.Job.Save)));
        row.Children.Add(new Key(Named("\uE99A", Lang.T("Explain")), Lang.T("Ask a bot what this shows") + " (Ctrl+E)", () => shot.Act(Shot.Job.Explain)));
        row.Children.Add(new Key(Glyph("\uE711"), Lang.T("Close") + " (Esc)", shot.Close));
        acts = Bar(row);

        var some = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (string hex in Shot.Inks)
        {
            Color c = Shot.Colour(hex);
            var dot = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(c), Stroke = Edge, StrokeThickness = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            some.Children.Add(new Key(dot, hex, () => { inks.Visibility = Visibility.Collapsed; shot.Paint(c); }));
        }
        inks = Bar(some);
        inks.Visibility = Visibility.Collapsed;

        foreach (Border b in new[] { tools, acts, inks }) on.Children.Add(b);
        Show();
    }

    void Tool(Panel into, Shot.Tool tool, UIElement face, string tip)
    {
        var k = new Key(face, tip, () => shot.Use(tool));
        keys[tool] = k;
        into.Children.Add(k);
    }

    static Border Bar(UIElement what)
    {
        return new Border { Background = Ground, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Child = what, UseLayoutRounding = true };
    }

    static TextBlock Glyph(string icon)
    {
        return new TextBlock { Text = icon, FontFamily = Icons, FontSize = 15, Foreground = Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    // An icon of lines, 16 across, for what the icon font has none of.
    static Path Drawing(string lines, bool filled)
    {
        return new Path { Data = Geometry.Parse(lines), Width = 16, Height = 16, Stroke = filled ? null : Light, Fill = filled ? Light : null, StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    // An icon with its word: the three things that a screenshot is for are said, not guessed.
    static StackPanel Named(string icon, string word)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Glyph(icon));
        p.Children.Add(new TextBlock { Text = word, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13, Foreground = Light, Margin = new Thickness(7, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
        return p;
    }

    // Where the picked part is in this monitor's window, and how large that window is, in its own points.
    public Rect By = Rect.Empty;
    public Size Room;

    // As the screenshot is now: which tool, which colour, and whether the bars are here at all.
    public void Show()
    {
        bool here = shot.Settled && shot.Host == part;
        tools.Visibility = acts.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        if (!here) inks.Visibility = Visibility.Collapsed;
        foreach (KeyValuePair<Shot.Tool, Key> k in keys) k.Value.On = shot.With == k.Key;
        ink.Fill = new SolidColorBrush(shot.Ink);
        if (here) Place();
    }

    // What to do with it stands under the picked part, at its right end, and the tools at its right side, at its foot. Where
    // the monitor has no room for that: over it, at its left side, and at last in it.
    void Place()
    {
        if (By.IsEmpty || Room.Width <= 0) return;
        Rect s = By;
        foreach (Border b in new[] { tools, acts, inks }) b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size a = acts.DesiredSize, t = tools.DesiredSize, i = inks.DesiredSize;
        double ax = s.Right - a.Width, ay = s.Bottom + Gap;
        if (ay + a.Height > Room.Height - 4) ay = s.Top - Gap - a.Height;
        if (ay < 4) ay = s.Bottom - a.Height - Gap;
        double tx = s.Right + Gap, ty = s.Bottom - t.Height;
        if (tx + t.Width > Room.Width - 4) tx = s.Left - Gap - t.Width;
        if (tx < 4) tx = s.Right - t.Width - Gap;
        tx = Math.Max(4, Math.Min(Room.Width - t.Width - 4, tx));
        ty = Math.Max(4, Math.Min(Room.Height - t.Height - 4, ty));
        ax = Math.Max(4, Math.Min(Room.Width - a.Width - 4, ax));
        ay = Math.Max(4, Math.Min(Room.Height - a.Height - 4, ay));
        // Where one would lie on the other: side by side, or the one under the other.
        if (new Rect(ax, ay, a.Width, a.Height).IntersectsWith(new Rect(tx, ty, t.Width, t.Height)))
        {
            if (tx - a.Width - Gap >= 4) ax = tx - a.Width - Gap;
            else if (tx + t.Width + Gap + a.Width <= Room.Width - 4) ax = tx + t.Width + Gap;
            else if (ty + t.Height + Gap + a.Height <= Room.Height - 4) ay = ty + t.Height + Gap;
            else ay = Math.Max(4, ty - a.Height - Gap);
        }
        Canvas.SetLeft(acts, Math.Round(ax)); Canvas.SetTop(acts, Math.Round(ay));
        Canvas.SetLeft(tools, Math.Round(tx)); Canvas.SetTop(tools, Math.Round(ty));
        // The colours, by their button: beside the tools, where there is room.
        double ix = tx - i.Width - 4, iy = ty + t.Height - 68;
        if (ix < 4) ix = tx + t.Width + 4;
        Canvas.SetLeft(inks, Math.Round(ix)); Canvas.SetTop(inks, Math.Round(Math.Max(4, iy)));
    }
}
