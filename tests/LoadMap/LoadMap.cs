using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.InteropServices; using System.Windows.Forms; using System.Windows.Threading;
// The expert map while the model loads. test.exe <folder for settings and pictures>
static class T
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    static X Get<X>(object o, string f) { return (X)o.GetType().GetField(f, F).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, F).Invoke(o, a); }
    static int bad;
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr w, int m, IntPtr a, IntPtr b);
    static void Check(string what, bool ok, object seen = null) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (seen == null ? "" : "  [" + seen + "]")); }
    static void Pump(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } }

    [STAThread] static int Main(string[] a)
    {
        string folder = a[0].TrimEnd('\\') + "\\"; Directory.CreateDirectory(folder); File.WriteAllText(folder + "basalt-args.txt", "--port 18799\r\n");
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(120000); Console.WriteLine("STUCK"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Screen screen = a.Length > 1 && a[1] == "big" ? Screen.PrimaryScreen : Screen.AllScreens.OrderBy(x => Native.Scale(x.Bounds)).First();
        File.WriteAllText(folder + "settings.json", "{\"language\": \"en\", \"overlay\": {\"show\": true, \"position\": \"bar-top\", \"lines\": 2, \"monitor\": \"" + screen.DeviceName.Replace("\\", "\\\\") + "\", \"opacity\": 100}}");
        var s = new Settings(folder); var server = new Server(folder, s); var o = new Overlay(server, s); Pump(1200);
        var view = Get<Ui.MapView>(o, "map"); var map = view.Map; var frames = Get<DispatcherTimer>(view, "frames"); Get<DispatcherTimer>(o, "timer").Stop();      // its own questions to a server that is not there would take the stand-in map away
        Func<float> filled = () => Get<CombFill>(map, "fill").Filled;
        Func<Rectangle> area = () => Wpf.MapArea(o);
        // The share of the comb's cells that are drawn as full or glowing, counted in the picture.
        Func<string, double> shot = name =>
        {
            using (Bitmap all = Wpf.Picture(o))
            {
                all.Save(folder + name + ".png", ImageFormat.Png);
                Rectangle r = area(); if (r.IsEmpty) return -1; int lit = 0, cells = 0;
                for (int x = r.Left; x < r.Right; x += 2) { bool any = false, bright = false; for (int y = r.Top; y < r.Bottom; y++) { Color c = all.GetPixel(x, y); int v = c.R + c.G + c.B; if (v > 60) any = true; if (v > 190) bright = true; } if (any) cells++; if (bright) lit++; }
                return cells == 0 ? -1 : lit / (double)cells;
            }
        };
        o.SetStatus("Stopped", Color.Gray); o.SetLoad(-1, false); Pump(300);
        Check("nothing loads: no comb", !map.Loading && area().IsEmpty && shot("0-stopped") < 0);
        var seen = new List<string>(); bool grows = true; double before = -1;
        foreach (int p in new[] { 0, 25, 60, 99 })
        {
            o.SetStatus("Loading model " + p + "%", Color.Orange); o.SetLoad(p, false); Pump(p == 0 ? 500 : 3500); double lit = shot("1-loading-" + p);
            seen.Add(p + "%: drawn as full " + Math.Round(lit * 100) + "%, eased to " + Math.Round(filled() * 100, 1)); grows &= lit > before - .001 && Math.Abs(lit - p / 100.0) < .06 && Math.Abs(filled() - p / 100f) < .01; before = lit;
        }
        Check("the model loads: the comb is there and fills up from the left with the percent, moving while it does", grows && map.Loading && !area().IsEmpty && frames.IsEnabled, string.Join(" | ", seen));
        o.SetStatus("Ready, model on GPU", Color.LimeGreen); o.SetLoad(-1, true); Pump(2500); double full = shot("2-loaded-waiting");
        Check("loaded, the map not here yet: the comb stays, full", map.Loading && full > .97 && filled() == 1f, "drawn as full " + Math.Round(full * 100) + "%");
        var sample = new ExpertMap.Sample { Tier = Enumerable.Range(0, 576).Select(i => i % 9 == 0 ? 2 : 0).ToArray(), Rate = Enumerable.Range(0, 576).Select(i => (double)(i % 50)).ToArray(), Recent = Enumerable.Range(0, 576).Select(i => (double)(i % 7)).ToArray(), Vram = .87 };
        // A frame may be due before the layout knows of the map. That is no matter of luck here.
        string early = ""; Call(o, "ShowMap", sample); try { Call(view, "Animate"); } catch (TargetInvocationException e) { early = e.InnerException.ToString().Split('\n')[0].Trim(); }
        Check("a frame comes between the map and its layout: it is drawn without a fault", early == "", early);
        Pump(1200); shot("3-map");
        Check("the map comes: it takes the comb's place", !map.Loading && map.HasData && !area().IsEmpty, "loading " + map.Loading + ", has a map " + map.HasData + ", area " + area());
        o.SetLoad(-1, false); Call(o, "ShowMap", new object[] { null }); Pump(400);
        Check("the model is unloaded: no comb", !map.Loading && area().IsEmpty);
        o.SetLoad(40, false); Pump(300); float start = filled(); Pump(3000); double again = shot("4-loading-again-40");
        Check("it loads again: the comb starts empty and fills to the percent", start < .2f && Math.Abs(again - .4) < .06, "began at " + Math.Round(start * 100) + "%, drawn as full " + Math.Round(again * 100) + "%");
        o.SetStatus("Stopped", Color.Gray); o.SetLoad(-1, false); Pump(600);
        Check("stopped while it loads: the comb goes, and nothing moves any more", !map.Loading && area().IsEmpty && !frames.IsEnabled && shot("5-stopped-midway") < 0);
        o.SetLoad(100, false); Pump(300); o.SetLoad(-1, true); Pump(4000); bool held = map.Loading; Pump(5500);
        Check("loaded, and no map ever comes (a model without one): the full comb goes after a moment", held && !map.Loading && area().IsEmpty && !frames.IsEnabled);

        // ---- a download ----
        // The share of the comb's columns that are green, and of those the light green of a check.
        Func<string, double[]> green = name =>
        {
            shot(name); Rectangle r = area(); if (r.IsEmpty) return new double[] { -1, -1 };
            using (var all = new Bitmap(folder + name + ".png"))
            {
                int cells = 0, some = 0, light = 0;
                for (int x = r.Left; x < r.Right; x += 2) { bool any = false, g = false, l = false; for (int y = r.Top; y < r.Bottom; y++) { Color c = all.GetPixel(x, y); if (c.R + c.G + c.B > 60) any = true; if (c.G > c.R + 25 && c.G > c.B + 12) { g = true; if (c.G > 150 && c.R > 90) l = true; } } if (any) cells++; if (g) some++; if (l) light++; }
                return new[] { some / (double)cells, light / (double)cells };
            }
        };
        Action<double, bool> fetch = (share, check) => o.SetFetch(share, check);
        fetch(.02, false); Pump(300); fetch(.3, false); Pump(3500); double[] d1 = green("6-download-30"); fetch(.7, false); Pump(3500); double[] d2 = green("7-download-70");
        Check("a file downloads and no model is there: the comb fills with green from the left", Math.Abs(d1[0] - .3) < .06 && Math.Abs(d2[0] - .7) < .06 && frames.IsEnabled, string.Join(" ", d1.Concat(d2).Select(x => Math.Round(x, 2))));
        int rests = map.Resting; Pump(600); Check("        and only what glows at its edge is drawn again", map.Resting == rests && frames.IsEnabled, rests + " " + map.Resting);
        Call(o, "ShowMap", new object[] { null }); Check("        and it stays when Basalt has no figures", !area().IsEmpty && frames.IsEnabled);
        fetch(1, false); Pump(4500); double[] d3 = green("8-download-full"); fetch(.01, true); Pump(300); fetch(.5, true); Pump(3500); double[] d4 = green("9-check-50");
        Check("the check of the file fills the green once more, in a lighter one", d3[0] > .97 && d4[0] > .97 && Math.Abs(d4[1] - .5) < .08, string.Join(" ", d3.Concat(d4).Select(x => Math.Round(x, 2))));
        fetch(-1, false); Pump(400); Check("the file is there: no comb, and nothing moves", area().IsEmpty && !frames.IsEnabled && !map.Fetching);
        Call(o, "ShowMap", sample); Pump(1500); double[] m0 = green("10-map"); fetch(.01, false); Pump(300); fetch(.5, false); Pump(3500); double[] m1 = green("11-map-and-download"); int hot = 0, hotBefore = 0;
        foreach (string name in new[] { "10-map", "11-map-and-download" }) using (var all = new Bitmap(folder + name + ".png")) { int c1 = 0; Rectangle r = area(); for (int x = r.Left; x < r.Right; x++) for (int y = r.Top; y < r.Bottom; y++) { Color c = all.GetPixel(x, y); if (c.R > c.G + 40 && c.R > 120) c1++; } if (name == "10-map") hotBefore = c1; else hot = c1; }
        // Cells that glow hide some of the green.
        Check("while a model computes, the resting cells turn green up to the share, and its experts glow on top", m0[0] < .02 && m1[0] > .3 && m1[0] < .56 && hot > hotBefore * .6 && map.HasData, Math.Round(m0[0], 2) + " " + Math.Round(m1[0], 2) + ", glowing " + hotBefore + " -> " + hot);
        o.SetLoad(30, false); Pump(2500); double[] l1 = green("12-loads-meanwhile"); o.SetLoad(-1, false); Call(o, "ShowMap", sample); Pump(1500);
        Check("a model that loads meanwhile shows its own filling, and the download is back after it", l1[0] < .02 && green("13-after")[0] > .3, Math.Round(l1[0], 2));
        fetch(-1, false); Pump(500); Check("        and the map is as before at the end", green("14-map-again")[0] < .02 && map.HasData);

        // ---- a narrow monitor ----
        // The share of the lookups stands before the map and takes room from it. Where the map fits only without it, each
        // must not make way for the other in turn: that never ended, and nothing else got its turn any more.
        float sc = Native.Scale(o.Bounds); Rectangle whole = o.Bounds; var share = Get<System.Windows.Controls.StackPanel>(o, "share"); int laid = 0; view.Placed += () => laid++;
        Native.Put(o.Handle, new Rectangle(whole.X, whole.Y, (int)(790 * sc), whole.Height)); Pump(400); laid = 0; Pump(300);
        Check("a bar in which the map fits only without the share before it: the layout comes to rest, with neither", laid < 3 && view.Empty && share.Visibility == System.Windows.Visibility.Hidden, laid + " layouts, the share is " + share.Visibility);
        Native.Put(o.Handle, new Rectangle(whole.X, whole.Y, (int)(890 * sc), whole.Height)); Pump(400);
        Check("        and a little wider it has both", !view.Empty && share.Visibility == System.Windows.Visibility.Visible, share.Visibility);

        // ---- the taskbar is made anew ----
        SendMessageW(o.Handle, Native.RegisterWindowMessageW("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero); Pump(600);
        Check("Windows says that the taskbar is new while Explorer still knows the bar: it is a bar again, where it was", Get<bool>(o, "docked") && o.Bounds == whole, "docked " + Get<bool>(o, "docked") + ", at " + o.Bounds);

        // ---- a fault in a window ----
        int told = 0; Faults.Warn = t => told++; Faults.Catch(folder); File.Delete(folder + "logs\\tray-errors.log");
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { throw new InvalidOperationException("in WPF"); }));
        var forms = new System.Windows.Forms.Timer { Interval = 20 }; forms.Tick += (q, e) => { forms.Stop(); throw new InvalidOperationException("in Windows Forms"); }; forms.Start(); Pump(500);
        string log = File.Exists(folder + "logs\\tray-errors.log") ? File.ReadAllText(folder + "logs\\tray-errors.log") : ""; Func<string, int> times = w => log.Split(w).Length - 1;
        Check("a fault in a window does not end the program: each is logged once, and the user hears of it once", times("in WPF") == 1 && times("in Windows Forms") == 1 && told == 1, times("in WPF") + " " + times("in Windows Forms") + " " + told);
        o.Close(); Pump(300); Console.WriteLine(bad + " failed"); return bad;
    }
}
