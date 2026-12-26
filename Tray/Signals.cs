using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Interop;

// What tells this program to end from outside: a taskkill without /F, and Windows when it shuts down or the user signs out.
// Both speak to windows, so this is one that is never shown.
sealed class Signals : NativeWindow, IDisposable
{
    const int Turn = 0x8001;        // a message of this window's own
    readonly Action<bool> end;
    readonly HookProc look;         // kept here, as Windows calls it
    readonly IntPtr hook;

    // end gets true when Windows is about to go, and must then be done within a few seconds.
    public Signals(Action<bool> end)
    {
        this.end = end;
        // Told before the programs that have not asked for a place, so that Basalt is still there to be stopped.
        Native.SetProcessShutdownParameters(0x3FF, 0);
        CreateHandle(new CreateParams { Caption = "BasaltTray" });
        look = Look;
        hook = SetWindowsHookExW(3, look, IntPtr.Zero, GetCurrentThreadId());      // 3: every message that this thread takes from its queue
    }

    // It waits for its turn, like a click on Exit.
    void Ask() { if (Handle != IntPtr.Zero) Native.PostMessageW(Handle, Turn, IntPtr.Zero, IntPtr.Zero); }

    // taskkill closes the first window of the program that it finds, and that need not be this one: Windows Forms and WPF have
    // windows of their own that are never seen, and the tray menu is a window too. Nobody else asks those to close.
    IntPtr Look(int code, IntPtr removed, IntPtr at)
    {
        if (code == 0 && removed == (IntPtr)1)
        {
            var m = Marshal.PtrToStructure<Posted>(at);
            // No window: the thread itself is asked, which some programs do after the windows.
            // Nothing may be thrown from here: Windows calls this, and would end the program.
            try { if (m.Message == 0x0010 && m.Window != Handle && (m.Window == IntPtr.Zero || Helper(m.Window))) Ask(); }
            catch (Exception) { }
        }
        return CallNextHookEx(IntPtr.Zero, code, removed, at);
    }

    static bool Helper(IntPtr w)
    {
        // The overlay, and the menu with what is under it, are WPF's without being windows of its own kind. Those know themselves.
        HwndSource of = HwndSource.FromHwnd(w);
        if (of != null && of.RootVisual != null) return !(of.RootVisual is System.Windows.Window);
        if (IsWindowVisible(w)) return false;
        // Windows Forms asks a window to close itself when its object was forgotten. It has let go of that one before.
        if (NativeWindow.FromHandle(w) != null) return true;
        var name = new StringBuilder(64);
        GetClassNameW(w, name, name.Capacity);
        return name.ToString().StartsWith("HwndWrapper[", StringComparison.Ordinal);
    }

    // A window that is seen ends the program too when it is closed from outside.
    public void Watch(Ui.Pane w) { w.Killed += Ask; }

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

    public void Dispose()
    {
        UnhookWindowsHookEx(hook);
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Posted { public IntPtr Window; public int Message; }     // the start of Windows' MSG
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int kind, HookProc call, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr w, StringBuilder name, int size);
}
