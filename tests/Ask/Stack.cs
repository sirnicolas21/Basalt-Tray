using System; using System.Collections.Generic; using System.Diagnostics; using System.Linq; using System.Runtime.InteropServices; using System.Text;
// The functions that a stuck thread of this process stands in, read from its stack with Windows' own dbghelp. For the watchdog alone: the thread stays suspended.
static class Stack
{
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern uint SuspendThread(IntPtr t);
    [DllImport("kernel32.dll")] static extern bool GetThreadContext(IntPtr t, IntPtr context);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr at, byte[] to, IntPtr size, out IntPtr read);
    [DllImport("dbghelp.dll")] static extern uint SymSetOptions(uint o);
    [DllImport("dbghelp.dll", CharSet = CharSet.Unicode)] static extern bool SymInitializeW(IntPtr p, string path, bool all);
    [DllImport("dbghelp.dll")] static extern bool SymFromAddr(IntPtr p, ulong at, out ulong off, IntPtr info);
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint id, Each f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out System.Drawing.Rectangle r);
    public static string Windows()
    {
        var b = new StringBuilder();
        foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
            EnumThreadWindows((uint)t.Id, (h, l) => { var c = new StringBuilder(100); GetClassNameW(h, c, 100); var x = new StringBuilder(60); InternalGetWindowText(h, x, 60); System.Drawing.Rectangle r; GetWindowRect(h, out r); b.AppendLine("   thread " + t.Id + " " + t.ThreadState + " " + (t.ThreadState == System.Diagnostics.ThreadState.Wait ? t.WaitReason.ToString() : "") + "  " + c + " '" + x + "' " + (IsWindowVisible(h) ? "visible " + r : "hidden")); return true; }, IntPtr.Zero);
        return b.ToString();
    }
    public static string Of(uint id, int most)
    {
        IntPtr me = Process.GetCurrentProcess().Handle, t = OpenThread(0x5A, false, id), raw = Marshal.AllocHGlobal(1300), c = new IntPtr((raw.ToInt64() + 15) & ~15L);
        var mods = Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Select(m => (Name: m.ModuleName, From: (ulong)m.BaseAddress, To: (ulong)m.BaseAddress + (ulong)m.ModuleMemorySize)).ToList();
        SymSetOptions(0x2 | 0x4); SymInitializeW(me, "C:\\nowhere", true);
        IntPtr info = Marshal.AllocHGlobal(1200);
        SuspendThread(t); for (int i = 0; i < 1232; i++) Marshal.WriteByte(c, i, 0); Marshal.WriteInt32(c, 0x30, 0x10000F); GetThreadContext(t, c);
        ulong sp = (ulong)Marshal.ReadInt64(c, 0x98), ip = (ulong)Marshal.ReadInt64(c, 0xF8);
        var mem = new byte[96 * 1024]; IntPtr got; int size = mem.Length; while (size > 4096 && !ReadProcessMemory(me, (IntPtr)sp, mem, (IntPtr)size, out got)) size -= 4096;
        var b = new StringBuilder(); string before = "";
        foreach (ulong a in new[] { ip }.Concat(Enumerable.Range(0, size / 8).Select(i => BitConverter.ToUInt64(mem, i * 8))))
        {
            var m = mods.FirstOrDefault(x => a >= x.From && a < x.To); if (m.Name == null) continue;
            for (int i = 0; i < 100; i++) Marshal.WriteByte(info, i, 0); Marshal.WriteInt32(info, 0, 88); Marshal.WriteInt32(info, 80, 1000);
            ulong off; string s = m.Name + "!" + (SymFromAddr(me, a, out off, info) ? Marshal.PtrToStringAnsi(info + 84) + "+" + off.ToString("x") : "?");
            string key = s.Split('+')[0]; if (key == before) continue; before = key; b.AppendLine("   " + s); if (--most == 0) break;
        }
        return b.ToString();
    }
}
