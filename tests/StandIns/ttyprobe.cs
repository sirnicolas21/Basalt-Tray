using System; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Text; using System.Threading;
// For the terminal's tests, in place of a shell or under one: ttyprobe <log> <step>... does the steps in their order and ends. Every byte that it
// reads is in the log at once, as UTF-8.
//   say=<hex>   shows these bytes               wait=<ms>
//   key         reads one character, without Enter           line   reads a line, as a program that asks something does
//   raw         reads until it is ended, key by key          echo   the same, and shows what it read
//   deaf        from here on it does not end when its console is closed, until Windows ends it
// It is built a second time as noconsole.exe, a program without a console, which can only wait. What a shell starts like that does not end with the console.
static class P
{
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr h, out uint mode);
    [DllImport("kernel32.dll")] static extern bool SetConsoleMode(IntPtr h, uint mode);
    [DllImport("kernel32.dll")] static extern bool SetConsoleOutputCP(uint page);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool ReadConsoleW(IntPtr h, [Out] char[] to, int most, out int read, IntPtr control);

    delegate bool Told(int what);
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(Told told, bool add);
    static readonly Told deaf = what => { Thread.Sleep(Timeout.Infinite); return true; };

    static int Main(string[] a)
    {
        if (a.Length == 0) return 2;
        using (var log = new FileStream(a[0], FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            IntPtr input = GetStdHandle(-10), output = GetStdHandle(-11); uint lines, shown;
            GetConsoleMode(input, out lines); if (GetConsoleMode(output, out shown)) SetConsoleMode(output, shown | 5);       // escape sequences are obeyed, not shown
            SetConsoleOutputCP(65001); Stream o = Console.OpenStandardOutput(); Encoder utf8 = Encoding.UTF8.GetEncoder(); var c = new char[4096]; var b = new byte[16384];
            // 0x200: an arrow key comes as its escape sequence. Without the other flags there is no line, no echo, and Ctrl+C is a byte like any other.
            Func<bool, int, bool, bool> read = (whole, most, back) =>
            {
                int n; SetConsoleMode(input, whole ? lines : 0x200);
                if (!ReadConsoleW(input, c, most, out n, IntPtr.Zero) || n == 0) return false;
                int m = utf8.GetBytes(c, 0, n, b, 0, false); log.Write(b, 0, m); log.Flush();
                if (back) { o.Write(b, 0, m); o.Flush(); }
                return true;
            };
            foreach (string step in a.Skip(1))
            {
                if (step.StartsWith("say=")) { byte[] say = Enumerable.Range(0, (step.Length - 4) / 2).Select(i => Convert.ToByte(step.Substring(4 + 2 * i, 2), 16)).ToArray(); o.Write(say, 0, say.Length); o.Flush(); }
                else if (step.StartsWith("wait=")) Thread.Sleep(int.Parse(step.Substring(5)));
                else if (step == "deaf") SetConsoleCtrlHandler(deaf, true);
                else if (step == "key") read(false, 1, false);
                else if (step == "line") read(true, c.Length, false);
                else if (step == "raw" || step == "echo") while (read(false, c.Length, step == "echo")) { }
                else return 2;
            }
        }
        return 0;
    }
}
