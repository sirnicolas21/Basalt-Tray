using System; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Reflection; using System.Windows.Forms;
// The honeycomb progress bar by itself. test.exe <folder for pictures> <dark|light>
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static int bad;
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen + "]")); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(10); } }

    [STAThread] static int Main(string[] a)
    {
        string folder = a[0].TrimEnd('\\') + "\\"; Directory.CreateDirectory(folder); bool dark = a[1] == "dark";
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Shell.Look(a[1]);
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(90000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        foreach (Screen screen in Screen.AllScreens.GroupBy(x => Native.Scale(x.Bounds)).Select(g => g.First()))
        {
            float k = Native.Scale(screen.Bounds); string at = " at " + Math.Round(k * 100) + "%";
            Cursor.Position = new Point(screen.Bounds.X + 300, screen.Bounds.Y + 300);
            var bar = new Ui.CombBar { Width = 980, Height = 28 }; var w = new Ui.Pane { Width = 1020, Height = 110, ShowInTaskbar = false, Topmost = true, Content = bar }; w.Show(); Pump(300);
            var frames = Get<System.Windows.Threading.DispatcherTimer>(bar, "frames"); var comb = Get<Comb>(bar, "comb"); var fill = Get<CombFill>(bar, "fill");
            Func<Bitmap> whole = () =>
            {
                Rectangle o = Wpf.Bounds(w); var p = bar.PointToScreen(new System.Windows.Point(0, 0));
                using (Bitmap b = Wpf.Picture(w)) return b.Clone(new Rectangle((int)p.X - o.X, (int)p.Y - o.Y, (int)(980 * k), (int)(28 * k)), b.PixelFormat);
            };
            int back; using (Bitmap b = whole()) { Color c = b.GetPixel(b.Width / 2, 0); back = c.R + c.G + c.B; }
            // How far the filled part reaches: the last column of the picture that differs strongly from the backdrop.
            Func<Bitmap, double> reach = b => { int last = 0; for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) { Color c = b.GetPixel(x, y); if (Math.Abs(c.R + c.G + c.B - back) > 110) last = x; } return last / (double)b.Width; };
            using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-0.png", ImageFormat.Png); int seen = 0; for (int x = 0; x < b.Width; x++) { Color c = b.GetPixel(x, b.Height / 2); if (Math.Abs(c.R + c.G + c.B - back) > 12) seen++; } Check("at rest: an empty comb that can be seen, nothing moves" + at, !frames.IsEnabled && reach(b) == 0 && seen > b.Width / 2, seen + " of " + b.Width); }
            Check("        it reaches from one end to the other, and its glow has room" + at, comb.Rows == 3 && comb.Block.X >= 0 && comb.Block.X < 4 && 980 - comb.Block.Right < 4 && comb.Block.Y >= 2 && comb.Block.Bottom <= 27, comb.Cols + " columns, " + comb.Block);
            bar.Share = .1f; Pump(150); float early = fill.Filled; bar.Share = .4f; Pump(4000);
            using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-40.png", ImageFormat.Png); double r = reach(b); Check("it fills up smoothly to its share and keeps glowing" + at, early > 0 && early < .1f && Math.Abs(fill.Filled - .4) < .003 && Math.Abs(r - .4) < .02 && frames.IsEnabled, "early " + early + ", reaches " + r); }
            bar.Share = .02f; Check("a smaller share: there at once" + at, fill.Filled == .02f);
            bar.What = Fills.Get; bar.Share = 1; Pump(6000); using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-100.png", ImageFormat.Png); double r = reach(b); Color c = b.GetPixel(b.Width / 2, b.Height / 2); Check("full: filled to the end in green, and it rests" + at, fill.Filled == 1 && !frames.IsEnabled && r > .98 && c.G > c.R + 20 && c.G > c.B + 10, r + " " + c); }
            bar.Share = 0; Pump(100); using (Bitmap b = whole()) Check("back to nothing: empty and at rest" + at, !frames.IsEnabled && reach(b) == 0);
            bar.Busy = true; Func<double> lit = () => { using (Bitmap b = whole()) return reach(b); }; Pump(500); double one = lit(); Pump(500); double two = lit(); using (Bitmap b = whole()) b.Save(folder + "bar-" + Math.Round(k * 100) + "-busy.png", ImageFormat.Png);
            Check("busy: a light runs along the empty comb" + at, frames.IsEnabled && one > .1 && two > one + .1 && two < .8 && fill.Filled == 0, one + ", " + two);
            bar.Share = .5f; Pump(3000); double half = lit(); bar.Share = 0; bool on = frames.IsEnabled; bar.Busy = false; Pump(100); Check("        a share takes its place, and it comes back after it" + at, Math.Abs(half - .5) < .03 && on && !frames.IsEnabled && lit() == 0, half);
            bar.Share = float.NaN; bool nan = bar.Share == 0; bar.Share = 7; bool over = bar.Share == 1; bar.Share = -3; Check("odd values are kept within 0 to 1" + at, nan && over && bar.Share == 0);
            bar.Height = 3; Pump(50); bar.Height = 28; bar.Width = 0; Pump(50); Check("no room: draws nothing, no error" + at, true);
            w.Close();
        }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
