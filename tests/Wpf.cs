using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.Globalization; using System.Linq; using System.Runtime.InteropServices;
using System.Windows; using System.Windows.Controls; using System.Windows.Controls.Primitives; using System.Windows.Media;

// For the tests of WPF windows.
static class Wpf
{
    // The monitors are asleep, as run.py has found: only the processor draws then.
    [System.Runtime.CompilerServices.ModuleInitializer] internal static void Asleep() { if (Environment.GetEnvironmentVariable("BASALT_TEST_ASLEEP") == "1") RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; }

    // The names that Windows Forms has for the same.
    extension(UIElement c) { public bool Visible => c.IsVisible; public bool Enabled => c.IsEnabled; }
    extension(CheckBox c) { public bool On { get => c.IsChecked == true; set => c.IsChecked = value; } }
    extension(Button b) { public string Text => b.Content as string; }
    extension(RichTextBox b) { public string Text => new System.Windows.Documents.TextRange(b.Document.ContentStart, b.Document.ContentEnd).Text.Replace("\r\n", "\n").TrimEnd('\n'); }

    extension(Ui.Entry e) { public bool Checked => e.IsChecked; public void Perform() { if (e.IsEnabled) e.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, e)); } }

    // The text of a field, whichever kind it is.
    public static string Text(object field)
    {
        if (field is ComboBox c) return c.IsEditable ? c.Text : c.SelectedItem == null ? "" : c.SelectedItem.ToString();
        return field is TextBox t ? t.Text : field is TextBlock b ? b.Text : field is Ui.Secret s ? s.Text : ((Button)field).Text;
    }
    public static void Type(object field, string text) { if (field is ComboBox c) c.Text = text; else if (field is Ui.Secret s) s.Text = text; else ((TextBox)field).Text = text; }

    // A click, as the mouse gives it: nothing happens on a button that is off.
    public static bool Click(Button b) { if (!b.IsEnabled) return false; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return true; }

    public static IEnumerable<X> All<X>(DependencyObject of) where X : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(of, i);
            if (c is X x) yield return x;
            foreach (X y in All<X>(c)) yield return y;
        }
    }

    // The texts of a window that is shown which have not enough room, or lie outside it.
    public static string Tight(Window w)
    {
        var bad = new List<string>(); var root = (FrameworkElement)w.Content; double dots = VisualTreeHelper.GetDpi(w).PixelsPerDip;
        foreach (TextBlock t in All<TextBlock>(root).Where(t => t.IsVisible && t.Text.Trim().Length > 0))
        {
            var f = new FormattedText(t.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, System.Windows.Media.Brushes.Black, dots);
            double wide = t.ActualWidth - t.Padding.Left - t.Padding.Right;
            if (t.TextWrapping != TextWrapping.NoWrap) { f.MaxTextWidth = Math.Max(1, wide + 1); if (f.MinWidth <= wide + 1 && f.Height <= t.ActualHeight + 2) continue; }
            else if (f.Width <= wide + 1) continue;
            bad.Add("\"" + t.Text.Substring(0, Math.Min(34, t.Text.Length)) + "\" needs " + Math.Round(f.Width) + "x" + Math.Round(f.Height) + " of " + Math.Round(t.ActualWidth) + "x" + Math.Round(t.ActualHeight));
        }
        // What a box shows is cut off by the box, and not made narrower.
        foreach (ComboBox c in All<ComboBox>(root).Where(c => c.IsVisible && Text(c) != ""))
        {
            var f = new FormattedText(Text(c), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(c.FontFamily, c.FontStyle, c.FontWeight, c.FontStretch), c.FontSize, System.Windows.Media.Brushes.Black, dots);
            if (f.Width + 48 > c.ActualWidth) bad.Add("box \"" + Text(c) + "\" needs " + Math.Round(f.Width + 48) + " of " + Math.Round(c.ActualWidth));
        }
        foreach (Control c in All<Control>(root).Where(c => c.IsVisible && (c is Button || c is TextBox || c is ComboBox || c is CheckBox) && c.TemplatedParent == null && c.ActualWidth > 0))
        {
            Rect r = c.TransformToAncestor(root).TransformBounds(new Rect(c.RenderSize));
            if (r.Left < -1 || r.Right > root.ActualWidth + 1) bad.Add(c.GetType().Name + " " + ((FrameworkElement)c).Name + " at " + r);
        }
        return string.Join(" | ", bad);
    }

    [StructLayout(LayoutKind.Sequential)] struct Edges { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Edges r);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr w, IntPtr dc, int how);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, int how);

    // Where a window is, in pixels.
    public static Rectangle Bounds(Ui.Pane w) { Edges o; GetWindowRect(w.Handle, out o); return Rectangle.FromLTRB(o.L, o.T, o.R, o.B); }
    public static void Move(Ui.Pane w, int x, int y) { SetWindowPos(w.Handle, IntPtr.Zero, x, y, 0, 0, 1 | 4 | 16); }
    // Of its own size, for the scale of the screen that it is on.
    public static bool Fits(Ui.Pane w, float scale) { Rectangle r = Bounds(w); return Math.Abs(r.Width - w.ActualWidth * scale) <= 2 && Math.Abs(r.Height - w.ActualHeight * scale) <= 2 && Math.Abs(VisualTreeHelper.GetDpi(w).DpiScaleX - scale) < .01; }

    // The window as it is drawn, also when another one covers it.
    public static Bitmap Picture(Ui.Pane w)
    {
        Rectangle r = Bounds(w); var b = new Bitmap(r.Width, r.Height);
        using (var g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); PrintWindow(w.Handle, dc, 2); g.ReleaseHdc(dc); }
        return b;
    }
    // A part with what is in it, at this scale, without the screen.
    public static Bitmap Picture(FrameworkElement of, double scale)
    {
        var all = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(of.ActualWidth * scale), (int)Math.Round(of.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); all.Render(of);
        var file = new System.Windows.Media.Imaging.PngBitmapEncoder(); file.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(all));
        using (var m = new System.IO.MemoryStream()) { file.Save(m); using (var b = new Bitmap(m)) return new Bitmap(b); }
    }
    public static Bitmap Picture(Overlay o) { return Picture(o, Native.Scale(o.Bounds)); }
    // Where the overlay's map or comb is drawn, in the pixels of that picture. Empty: nowhere.
    public static Rectangle MapArea(Overlay o)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var v = (Ui.MapView)typeof(Overlay).GetField("map", F).GetValue(o); if (v.Empty || !v.IsVisible) return Rectangle.Empty;
        var c = (Comb)typeof(ExpertMap).GetField("comb", F).GetValue(v.Map); double s = Native.Scale(o.Bounds); System.Windows.Point at = v.TransformToAncestor(o).Transform(new System.Windows.Point());
        return Rectangle.Intersect(Rectangle.Ceiling(new RectangleF((float)((at.X + c.Block.X - c.High) * s), (float)((at.Y + c.Block.Y - c.High) * s), (float)((c.Block.Width + 2 * c.High) * s), (float)((c.Block.Height + 2 * c.High) * s))), new Rectangle(new System.Drawing.Point(), o.Bounds.Size));
    }
    // Where an open menu is, on the screen.
    public static Rectangle Bounds(ItemsControl menu)
    {
        Visual top = menu is ContextMenu ? menu : (Visual)menu.ItemContainerGenerator.ContainerFromIndex(0);
        var s = PresentationSource.FromVisual(top) as System.Windows.Interop.HwndSource; return s == null ? Rectangle.Empty : Native.Area(s.Handle);
    }
    public static void Save(Ui.Pane w, string file) { using (Bitmap b = Picture(w)) b.Save(file, ImageFormat.Png); }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w, out Edges r);
    // The same without the unseen border at its sides and below it, by which a window is resized.
    public static void Frameless(Ui.Pane w, string file)
    {
        Edges inner; GetClientRect(w.Handle, out inner);
        using (Bitmap b = Picture(w)) { int e = (b.Width - inner.R) / 2; using (Bitmap c = b.Clone(new Rectangle(e, 0, b.Width - 2 * e, b.Height - e), b.PixelFormat)) c.Save(file, ImageFormat.Png); }
    }
}
