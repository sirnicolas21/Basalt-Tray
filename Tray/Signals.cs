using System;
using System.Windows.Forms;

// What tells this program to end from outside: a taskkill without /F, and Windows when it shuts down or the user signs out.
// Both speak to windows, so this is one that is never shown.
sealed class Signals : NativeWindow, IDisposable
{
    const int Turn = 0x8001;        // a message of this window's own
    readonly Action<bool> end;

    // end gets true when Windows is about to go, and must then be done within a few seconds.
    public Signals(Action<bool> end)
    {
        this.end = end;
        // Told before the programs that have not asked for a place, so that Basalt is still there to be stopped.
        Native.SetProcessShutdownParameters(0x3FF, 0);
        CreateHandle(new CreateParams { Caption = "BasaltTray" });
    }

    // It waits for its turn, like a click on Exit.
    void Ask() { if (Handle != IntPtr.Zero) Native.PostMessageW(Handle, Turn, IntPtr.Zero, IntPtr.Zero); }

    // taskkill closes the first window of the program that it finds, and that need not be this one. So the program also ends when
    // a window of it is closed from outside. The unseen window that WinForms puts behind one without a taskbar button may be
    // the one that is hit: its window then goes without having been closed.
    public void Watch(Form w)
    {
        bool closed = false;
        w.FormClosing += (s, e) => { if (e.CloseReason == CloseReason.TaskManagerClosing) Ask(); };
        w.FormClosed += (s, e) => closed = true;
        w.HandleDestroyed += (s, e) => { if (!closed && !w.RecreatingHandle && !w.Disposing) Ask(); };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0010) Ask();                             // WM_CLOSE
        else if (m.Msg == Turn) end(false);
        else if (m.Msg == 0x0011) m.Result = new IntPtr(1);     // WM_QUERYENDSESSION: nothing here stands in the way
        else if (m.Msg == 0x0016)                               // WM_ENDSESSION. 0: it was called off
        {
            if (m.WParam != IntPtr.Zero) end(true);
            m.Result = IntPtr.Zero;
        }
        else base.WndProc(ref m);
    }

    public void Dispose() { DestroyHandle(); }
}
