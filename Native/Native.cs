using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] public static extern bool TerminateJobObject(IntPtr job, uint code);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int most, IntPtr[] layouts);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanExW(char c, IntPtr layout);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Rect area, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

    // ---- asking a program without a window to end ----

    delegate bool CtrlHandler(uint what);
    [DllImport("kernel32.dll")] static extern bool AttachConsole(uint process);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(CtrlHandler handler, bool add);
    [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint what, uint group);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern bool SetStdHandle(int which, IntPtr handle);
    [DllImport("kernel32.dll")] public static extern bool SetProcessShutdownParameters(uint level, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
    static readonly object console = new object();
    static readonly ManualResetEvent caught = new ManualResetEvent(false);
    static readonly CtrlHandler shield = what => { caught.Set(); return true; };      // kept here, so that it lives as long as Windows may call it

    // Whether one of the user's keyboard layouts has no Latin letters, as the Greek one.
    public static bool ForeignKeys()
    {
        var all = new IntPtr[64];
        int n = GetKeyboardLayoutList(all.Length, all);
        for (int i = 0; i < n; i++) if (VkKeyScanExW('c', all[i]) == -1) return true;
        return false;
    }

    // A program that is started takes over whether its parent ignores Ctrl+C. Said before a start: it is not ignored.
    public static void HeedCtrlC() { SetConsoleCtrlHandler(null, false); }

    // Ctrl+C for a program with a console of its own, seen or not, as if it was typed there. False: it could not be sent.
    public static bool CtrlC(int process)
    {
        lock (console)
        {
            // A console brings its own input and output. What is there now is put back, or the next program that is started gets a dead one.
            IntPtr[] std = { GetStdHandle(-10), GetStdHandle(-11), GetStdHandle(-12) };
            if (!AttachConsole((uint)process)) return false;
            try
            {
                // Everyone at the console gets it, this program too, and would end. Set only now: Windows forgets it at every new console.
                caught.Reset();
                if (!SetConsoleCtrlHandler(shield, true) || !GenerateConsoleCtrlEvent(0, 0)) return false;
                caught.WaitOne(2000);       // it comes on a thread of its own, and has to be here before the console is let go
                return true;
            }
            finally
            {
                FreeConsole();
                for (int i = 0; i < 3; i++) SetStdHandle(-10 - i, std[i]);
            }
        }
    }

    // ---- the shortcut and the selected text of another program ----

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, KeyInput[] keys, int size);

    // INPUT with its keyboard part. The union in it is as large as its mouse part, 32 bytes.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    public static bool Held(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    // Presses Ctrl with this key in the program that has the keyboard.
    public static void CtrlWith(ushort key, bool extended)
    {
        uint e = extended ? 1u : 0u;
        var keys = new[] { new KeyInput { Type = 1, Key = 0x11 }, new KeyInput { Type = 1, Key = key, Flags = e },
            new KeyInput { Type = 1, Key = key, Flags = e | 2 }, new KeyInput { Type = 1, Key = 0x11, Flags = 2 } };
        SendInput((uint)keys.Length, keys, Marshal.SizeOf(typeof(KeyInput)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData { public int Size; public IntPtr Window; public uint Callback, Edge; public Rect Area; public IntPtr Param; }

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessageW(string name);

    // Without this Windows stretches our windows on scaled monitors, which blurs them.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string RegistryKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice info, uint flags);

    // Names the monitor itself. "\\.\DISPLAY3" can mean another one after replugging.
    public static string MonitorId(string device)
    {
        var d = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
        return EnumDisplayDevicesW(device, 0, ref d, 1) && !string.IsNullOrEmpty(d.Id) ? d.Id : device;
    }

    // A screenshot is being taken: its windows show the screen as it was, and nothing of the tray's puts itself over them.
    public static bool Still;

    // Above other windows, without moving, resizing or taking the focus.
    public static void KeepOnTop(IntPtr window) { if (!Still) SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x13); }

    public static void KeepUnder(IntPtr window) { SetWindowPos(window, new IntPtr(1), 0, 0, 0, 0, 0x13); }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect area);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int what);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr window, int what, int value);

    public static Rectangle Area(IntPtr window) { Rect r; GetWindowRect(window, out r); return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }
    public static void Put(IntPtr window, Rectangle a) { SetWindowPos(window, IntPtr.Zero, a.X, a.Y, a.Width, a.Height, 0x14); }
    public static void Show(IntPtr window, bool on) { ShowWindow(window, on ? 8 : 0); }     // 8: without taking the keyboard

    // Takes the maximize button off a window that can be resized, and the minimize button too, or puts that one back.
    public static void OnlyClose(IntPtr window, bool minimize = false) { SetWindowLongW(window, -16, GetWindowLongW(window, -16) & ~0x30000 | (minimize ? 0x20000 : 0)); }

    // Whether the mouse goes through to what is under this window.
    public static void LetThrough(IntPtr window, bool on)
    {
        int now = GetWindowLongW(window, -20), want = on ? now | 0x20 : now & ~0x20;
        if (want != now) SetWindowLongW(window, -20, want);
    }

    // ---- bars that reserve their space, like the taskbar ----

    static AppBarData Bar(IntPtr window) { return new AppBarData { Size = Marshal.SizeOf(typeof(AppBarData)), Window = window }; }

    public static bool BarAdd(IntPtr window, int callback)
    {
        AppBarData d = Bar(window);
        d.Callback = (uint)callback;
        return SHAppBarMessage(0, ref d) != UIntPtr.Zero;
    }

    public static void BarRemove(IntPtr window) { AppBarData d = Bar(window); SHAppBarMessage(1, ref d); }
    public static void BarActivated(IntPtr window) { AppBarData d = Bar(window); SHAppBarMessage(6, ref d); }
    public static void BarMoved(IntPtr window) { AppBarData d = Bar(window); SHAppBarMessage(9, ref d); }

    // Where a bar of this height fits on that edge, next to the taskbar and other bars. With reserve,
    // Windows also keeps the space free, and maximized windows end at the bar.
    public static Rectangle BarArea(IntPtr window, Rectangle monitor, bool top, int height, bool reserve)
    {
        AppBarData d = Bar(window);
        d.Edge = top ? 1u : 3u;
        d.Area = new Rect { Left = monitor.Left, Top = monitor.Top, Right = monitor.Right, Bottom = monitor.Bottom };
        if (top) d.Area.Bottom = d.Area.Top + height; else d.Area.Top = d.Area.Bottom - height;
        SHAppBarMessage(2, ref d);          // moves the outer edge past what is already there
        if (top) d.Area.Bottom = d.Area.Top + height; else d.Area.Top = d.Area.Bottom - height;
        if (reserve) SHAppBarMessage(3, ref d);
        return Rectangle.FromLTRB(d.Area.Left, d.Area.Top, d.Area.Right, d.Area.Bottom);
    }

    // The Windows scaling of the monitor that holds this area: 1.5 for 150%.
    public static float Scale(Rectangle a)
    {
        uint x = 96, y;
        var r = new Rect { Left = a.Left, Top = a.Top, Right = a.Right, Bottom = a.Bottom };
        try { if (GetDpiForMonitor(MonitorFromRect(ref r, 2), 0, out x, out y) != 0) x = 96; } catch (DllNotFoundException) { }
        return x / 96f;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(IntPtr file, StringBuilder path, uint size, uint flags);

    // Where a folder really is, with links followed. Null when it does not exist.
    public static string FinalPath(string folder)
    {
        IntPtr h = CreateFileW(folder, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);  // BACKUP_SEMANTICS opens folders
        if (h == new IntPtr(-1)) return null;
        var b = new StringBuilder(1024);
        uint n = GetFinalPathNameByHandleW(h, b, 1024, 0);
        CloseHandle(h);
        return n > 0 && n < 1024 ? b.ToString() : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileExW(string from, string to, int how);
    // Windows deletes this file or empty folder when the PC starts the next time. It takes administrator rights.
    public static void DeleteAtRestart(string path) { MoveFileExW(path, null, 4); }

    // A folder that only leads to another one.
    public static bool IsLink(string folder) { return Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0; }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(IntPtr device, uint code, byte[] input, int size, IntPtr output, int outputSize, out int returned, IntPtr overlapped);

    // Makes link a folder that leads to target (a junction). There must be no link yet.
    public static void MakeJunction(string link, string target)
    {
        target = Path.GetFullPath(target).TrimEnd('\\');
        Directory.CreateDirectory(link);
        // write access, and BACKUP_SEMANTICS | OPEN_REPARSE_POINT to open the folder itself
        IntPtr h = CreateFileW(link, 0x40000000, 0, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        int error = h == new IntPtr(-1) ? Marshal.GetLastWin32Error() : 0;
        if (error == 0)
        {
            // REPARSE_DATA_BUFFER for a mount point: tag, data length, reserved, then the offsets and lengths
            // of two names and the names themselves, each with a closing zero.
            byte[] path = Encoding.Unicode.GetBytes(@"\??\" + target), shown = Encoding.Unicode.GetBytes(target);
            var b = new byte[20 + path.Length + shown.Length];
            BitConverter.GetBytes(0xA0000003).CopyTo(b, 0);
            BitConverter.GetBytes((ushort)(12 + path.Length + shown.Length)).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)path.Length).CopyTo(b, 10);
            BitConverter.GetBytes((ushort)(path.Length + 2)).CopyTo(b, 12);
            BitConverter.GetBytes((ushort)shown.Length).CopyTo(b, 14);
            path.CopyTo(b, 16);
            shown.CopyTo(b, 18 + path.Length);
            int n;
            if (!DeviceIoControl(h, 0x900A4, b, b.Length, IntPtr.Zero, 0, out n, IntPtr.Zero)) error = Marshal.GetLastWin32Error();
            CloseHandle(h);
        }
        if (error == 0) return;
        Directory.Delete(link);
        throw new IOException(Lang.T("Could not make the link {0} (Windows error {1}).", link, error));
    }

    // A job that ends all that is in it when this program ends. A program that is started with the job is in it from its first moment.
    // error: 0, or Windows' error number when that is not so. The job may be there all the same, and has to be closed.
    // alone: only the program itself is in it, and what it starts is not.
    public static IntPtr KillOnCloseJob(out int error, bool alone = false)
    {
        error = 0;
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) { error = Marshal.GetLastWin32Error(); return job; }
        var info = new ExtendedLimits();
        info.Basic.LimitFlags = alone ? 0x3000u : 0x2000;       // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, and JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK
        if (!SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(typeof(ExtendedLimits)))) error = Marshal.GetLastWin32Error();
        return job;
    }

    // Puts the process into such a job, which ends it, and all it started, when this program ends.
    public static IntPtr KillOnCloseJob(IntPtr process, out int error)
    {
        IntPtr job = KillOnCloseJob(out error);
        if (job != IntPtr.Zero && !AssignProcessToJobObject(job, process)) error = Marshal.GetLastWin32Error();
        return job;
    }
}
