using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// What Windows has for a console without a window (a pseudoconsole, since Windows 10 1809): what a program shows on it comes
// out of a pipe as text with escape sequences, and what goes into the other pipe is typed there.
static class Pty
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Size { public short Columns, Rows; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Made { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    // STARTUPINFOEX: the usual STARTUPINFO, and after it the list that names the console and the job.
    [StructLayout(LayoutKind.Sequential)]
    public struct StartInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error, List;
    }

    public const int UseStdHandles = 0x100;                     // STARTF_USESTDHANDLES
    public const uint WithList = 0x00080000;                    // EXTENDED_STARTUPINFO_PRESENT
    public const uint UnicodeEnvironment = 0x400;               // CREATE_UNICODE_ENVIRONMENT
    public static readonly IntPtr Console = (IntPtr)0x00020016; // PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE
    public static readonly IntPtr Jobs = (IntPtr)0x0002000D;    // PROC_THREAD_ATTRIBUTE_JOB_LIST

    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr security, uint size);
    // The first two give 0 when it went well. None of the three is there on an older Windows.
    [DllImport("kernel32.dll")] public static extern int CreatePseudoConsole(Size size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr console);
    [DllImport("kernel32.dll")] public static extern int ResizePseudoConsole(IntPtr console, Size size);
    [DllImport("kernel32.dll")] public static extern void ClosePseudoConsole(IntPtr console);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr which, IntPtr value, IntPtr size, IntPtr before, IntPtr returned);
    [DllImport("kernel32.dll")] public static extern void DeleteProcThreadAttributeList(IntPtr list);
    // The variables that a program of this user gets that is started now, as Windows has them, and not as this program got them.
    [DllImport("userenv.dll", SetLastError = true)] public static extern bool CreateEnvironmentBlock(out IntPtr block, IntPtr token, bool inherit);
    [DllImport("userenv.dll")] public static extern bool DestroyEnvironmentBlock(IntPtr block);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateProcessW(string program, StringBuilder line, IntPtr processSecurity, IntPtr threadSecurity, bool inherit, uint flags, IntPtr environment, string folder, ref StartInfo info, out Made made);
}
