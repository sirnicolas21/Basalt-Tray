// A BasaltTray of a later version. This one says that it is up, unless it was built as the one that does not start.
using System; using System.IO; using System.Reflection; using System.Threading;
[assembly: AssemblyProduct("Basalt Tray")]
#if DEAD
[assembly: AssemblyFileVersion("99.0.0.2")]
#else
[assembly: AssemblyFileVersion("99.0.0.1")]
#endif
static class P
{
    static int Main(string[] a)
    {
        string exe = typeof(P).Assembly.Location;
        File.AppendAllText(Path.Combine(Path.GetDirectoryName(exe), "started.txt"), string.Join(" ", a) + "\n");
        if (a.Length > 0 && a[0] == "stay") { Thread.Sleep(20000); return 0; }
#if DEAD
        return 3;
#else
        Thread.Sleep(300);
        EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable("BASALT_TEST_SIGNAL")).Set();
        return 0;
#endif
    }
}
