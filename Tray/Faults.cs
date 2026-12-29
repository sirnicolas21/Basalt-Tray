using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using System.Windows.Threading;

// A mistake in a window or in the bar must not end the tray: Basalt runs under it, and would end with it in the middle of an
// answer. It is written to tray-errors.log, and the tray goes on.
static class Faults
{
    static readonly HashSet<string> seen = new HashSet<string>();
    static string file;

    public static Action<string> Warn = t => { };       // tells the user

    // For the thread that calls it, which is the one with the windows. Windows Forms and WPF each have their own way.
    public static void Catch(string folder)
    {
        file = Place.Log(folder, "tray-errors.log");
        Application.ThreadException += (s, e) => Note(e.Exception);
        Dispatcher.CurrentDispatcher.UnhandledException += (s, e) => { Note(e.Exception); e.Handled = true; };
    }

    // One in the drawing comes again with every frame, so each is written once, and the user hears of the first.
    // Also for a mistake that was caught elsewhere, such as on a thread of its own: it is told here on the thread with the windows.
    public static void Note(Exception fault)
    {
        string what = fault.ToString();
        if (file == null || seen.Count >= 100 || !seen.Add(what)) return;
        try
        {
            var old = new FileInfo(file);
            if (old.Exists && old.Length > 1024 * 1024) old.Delete();
            File.AppendAllText(Place.Ready(file), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + what + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        if (seen.Count == 1) Warn(Lang.T("The tray had an error, but keeps running. The details are in logs\\tray-errors.log."));
    }
}
