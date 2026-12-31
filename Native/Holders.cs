using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

// Which programs hold the GPU's memory, from Windows' own counters. That takes no administrator rights, and covers services too.
// Task Manager's column shows another counter, "Dedicated Usage". That one can add up to far more than the card has.
// "Local Usage" is what a program has on the card right now.
sealed class Holders
{
    public sealed class Program { public string Name; public int Id, Count; public double Bytes; }     // Id: of one of them

    public const int Most = 5;
    public List<Program> Top = new List<Program>();     // the largest first
    public Program Others = new Program();              // all the rest together
    public double Used;                                 // on the whole card, with what Windows and the driver keep for themselves
    public double Rest { get { return Math.Max(0, Used - Top.Sum(p => p.Bytes) - Others.Bytes); } }

    // used: what Basalt says is in use on its card. It tells which of the PC's cards is meant. null: Windows has no such counters.
    // Takes a moment, so not on the thread of the windows.
    public static Holders Read(double used)
    {
        IntPtr query;
        if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0) return null;
        try
        {
            IntPtr programs, cards;
            if (PdhAddEnglishCounterW(query, @"\GPU Process Memory(*)\Local Usage", IntPtr.Zero, out programs) != 0
                || PdhAddEnglishCounterW(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out cards) != 0
                || PdhCollectQueryData(query) != 0) return null;
            var files = new Dictionary<int, string>();
            foreach (Process p in Process.GetProcesses()) using (p) files[p.Id] = p.ProcessName;
            string file;
            Holders h = Sort(Values(programs), Values(cards), used, id => files.TryGetValue(id, out file) ? file : "PID " + id);
            if (h != null) foreach (Program p in h.Top) p.Name = Says(p);       // only these: it takes 20 ms each
            return h;
        }
        finally { PdhCloseQuery(query); }
    }

    // programs: "pid_1234_luid_0x00000000_0x00016A80_phys_0" and its bytes. cards: the same without the program.
    public static Holders Sort(List<KeyValuePair<string, double>> programs, List<KeyValuePair<string, double>> cards, double used, Func<int, string> name)
    {
        if (cards.Count == 0) return null;
        KeyValuePair<string, double> card = cards.OrderBy(c => Math.Abs(c.Value - used)).First();
        var all = new Dictionary<string, Program>();
        foreach (KeyValuePair<string, double> p in programs)
        {
            int at = p.Key.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase), id;
            if (!(p.Value > 0) || at < 5 || !p.Key.Substring(at + 1).Equals(card.Key, StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(p.Key.Substring(4, at - 4), NumberStyles.None, CultureInfo.InvariantCulture, out id)) continue;
            string n = name(id);
            Program one;
            if (!all.TryGetValue(n, out one)) all[n] = one = new Program { Name = n, Id = id };
            one.Count++;
            one.Bytes += p.Value;
        }
        List<Program> sorted = all.Values.OrderByDescending(p => p.Bytes).ToList();
        return new Holders
        {
            Top = sorted.Take(Most).ToList(), Used = card.Value,
            Others = new Program { Count = sorted.Skip(Most).Sum(p => p.Count), Bytes = sorted.Skip(Most).Sum(p => p.Bytes) }
        };
    }

    // As the program calls itself, or its file's name where Windows does not let anyone look.
    static string Says(Program of)
    {
        if (of.Name.Equals("dwm", StringComparison.OrdinalIgnoreCase)) return Lang.T("Windows desktop (dwm)");
        try
        {
            using (Process p = Process.GetProcessById(of.Id))
            {
                string says = p.MainModule.FileVersionInfo.FileDescription;
                if (!string.IsNullOrWhiteSpace(says)) return says.Trim();
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException || e is ArgumentException || e is System.IO.IOException) { }
        return of.Name;
    }

    // ---- Windows' counters ----

    static List<KeyValuePair<string, double>> Values(IntPtr counter)
    {
        var all = new List<KeyValuePair<string, double>>();
        int size = 0, count;
        if (PdhGetFormattedCounterArrayW(counter, Large, ref size, out count, IntPtr.Zero) != MoreData) return all;
        IntPtr room = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, Large, ref size, out count, room) != 0) return all;
            for (int i = 0; i < count; i++)
            {
                var v = Marshal.PtrToStructure<Item>(room + i * Marshal.SizeOf<Item>());
                if (v.Status <= 1) all.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(v.Name), v.Value));      // valid, or valid and new
            }
        }
        finally { Marshal.FreeHGlobal(room); }
        return all;
    }

    const uint Large = 0x400, MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    struct Item { public IntPtr Name; public uint Status; public long Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int size, out int count, IntPtr items);
}
