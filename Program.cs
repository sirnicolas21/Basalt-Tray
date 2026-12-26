// Basalt in the system tray. It installs Basalt and its model here when they are missing, and keeps them up to date.
// A Visual Studio 2026 project for .NET 11: open BasaltTray.slnx. README.md says how it is built and put to use.
// The server's options live in basalt-args.txt, the tray's own in settings.json.
// Both are set in the settings window, which opens by itself in a folder that has neither.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // Started by Windows as the service, or by the tray to install or remove it: no tray, no window.
        if (args.Length > 0 && args[0] == "--service") { Environment.ExitCode = Service.Host(Folder()); return; }
        if (args.Length > 0 && (args[0] == "--install-service" || args[0] == "--remove-service")) { Environment.ExitCode = Service.Setup(args, Folder()); return; }
        using var one = new Mutex(true, "BasaltTray.SingleInstance", out bool first);
        if (!first)
        {
            Debug.WriteLine("BasaltTray is already running, so this one ends. Exit the other one from its tray menu first.");
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Faults.Catch(Folder());
        Application.Run(new Tray(Folder()));
    }

    // The Basalt folder is the one the program is in. A debug build runs from bin\,
    // so it works on the folder that BasaltTray.csproj.user names, when it names one.
    static string Folder()
    {
#if DEBUG
        foreach (AssemblyMetadataAttribute m in typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            if (m.Key == "BasaltFolder" && Directory.Exists(m.Value)) return m.Value.TrimEnd('\\') + "\\";
#endif
        return AppContext.BaseDirectory;
    }
}
