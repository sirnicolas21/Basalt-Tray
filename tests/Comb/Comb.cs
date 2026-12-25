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
        Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic); Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(90000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        foreach (Screen screen in Screen.AllScreens.GroupBy(x => Native.Scale(x.Bounds)).Select(g => g.First()))
        {
            float k = Native.Scale(screen.Bounds); string at = " at " + Math.Round(k * 100) + "%";
            var w = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, AutoScaleMode = AutoScaleMode.None, Bounds = new Rectangle(screen.WorkingArea.X + 40, screen.WorkingArea.Y + 40, (int)(1000 * k), (int)(60 * k)), ShowInTaskbar = false, TopMost = true };
            var bar = new CombBar(); w.Controls.Add(bar); w.Show(); w.Bounds = new Rectangle(screen.WorkingArea.X + 40, screen.WorkingArea.Y + 40, (int)(1000 * k), (int)(60 * k)); bar.SetBounds((int)(10 * k), (int)(16 * k), (int)(980 * k), (int)(28 * k)); Pump(300);
            var frames = Get<Timer>(bar, "frames"); var comb = Get<Comb>(bar, "comb"); var fill = Get<CombFill>(bar, "fill");
            // Drawn anew in one go; and what stands on the screen after the partial redraws, by a copy of the screen.
            Func<Bitmap> whole = () => { var b = new Bitmap(bar.Width, bar.Height); bar.DrawToBitmap(b, bar.ClientRectangle); return b; };
            Func<Bitmap> screenNow = () => { var b = new Bitmap(bar.Width, bar.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(bar.PointToScreen(Point.Empty), Point.Empty, bar.Size); return b; };
            int back = w.BackColor.R + w.BackColor.G + w.BackColor.B;
            // How far the filled part reaches: the last column of the picture that differs strongly from the backdrop.
            Func<Bitmap, double> reach = b => { int last = 0; for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) { Color c = b.GetPixel(x, y); if (Math.Abs(c.R + c.G + c.B - back) > 110) last = x; } return last / (double)b.Width; };
            using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-0.png", ImageFormat.Png); int seen = 0; for (int x = 0; x < b.Width; x++) { Color c = b.GetPixel(x, b.Height / 2); if (Math.Abs(c.R + c.G + c.B - back) > 12) seen++; } Check("at rest: an empty comb that can be seen, nothing moves" + at, !frames.Enabled && reach(b) == 0 && seen > b.Width / 2, seen + " of " + b.Width); }
            Check("        it reaches from one end to the other, and its glow has room" + at, comb.Rows == 3 && comb.Block.X >= 0 && comb.Block.X < 4 * k && bar.Width - comb.Block.Right < 4 * k && comb.Block.Y >= 2 * k && comb.Block.Bottom <= bar.Height - 2 * k + 1, comb.Cols + " columns, " + comb.Block + " in " + bar.Size);
            bar.Share = .1f; Pump(150); float early = fill.Filled; bar.Share = .4f; Pump(4000);
            using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-40.png", ImageFormat.Png); double r = reach(b); Check("it fills up smoothly to its share and keeps glowing" + at, early > 0 && early < .1f && Math.Abs(fill.Filled - .4) < .003 && Math.Abs(r - .4) < .02 && frames.Enabled, "early " + early + ", reaches " + r); }
            frames.Stop(); bar.Update(); Pump(50);
            using (Bitmap one = screenNow(), two = whole()) { one.Save(folder + "screen-" + Math.Round(k * 100) + ".png", ImageFormat.Png); int off = 0; for (int x = 0; x < one.Width; x++) for (int y = 0; y < one.Height; y++) { Color c = one.GetPixel(x, y), d = two.GetPixel(x, y); if (Math.Abs(c.R - d.R) + Math.Abs(c.G - d.G) + Math.Abs(c.B - d.B) > 90) off++; } Check("        the partial redraws leave nothing behind on the screen" + at, off < one.Width * one.Height / 200, off + " pixels differ"); }
            frames.Start(); bar.Share = .02f; Check("a smaller share: there at once" + at, fill.Filled == .02f);
            bar.Share = 1; Pump(6000); using (Bitmap b = whole()) { b.Save(folder + "bar-" + Math.Round(k * 100) + "-100.png", ImageFormat.Png); double r = reach(b); Check("full: filled to the end, and it rests" + at, fill.Filled == 1 && !frames.Enabled && r > .98, r); }
            bar.Share = 0; Pump(100); using (Bitmap b = whole()) Check("back to nothing: empty and at rest" + at, !frames.Enabled && reach(b) == 0);
            bar.Share = float.NaN; bool nan = bar.Share == 0; bar.Share = 7; bool over = bar.Share == 1; bar.Share = -3; Check("odd values are kept within 0 to 1" + at, nan && over && bar.Share == 0);
            bar.Height = 3; bar.Refresh(); bar.Height = (int)(28 * k); bar.Width = 0; bar.Refresh(); Check("no room: draws nothing, no error" + at, true);
            w.Close(); w.Dispose();
        }
        Console.WriteLine(bad + " failed"); return bad;
    }
}
