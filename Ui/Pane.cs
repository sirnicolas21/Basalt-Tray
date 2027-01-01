using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Interop;

namespace Ui
{
    // A window of the tray. It opens in the middle of the screen where the mouse is, as that is where the user looks, in that
    // screen's own scale from the start.
    public class Pane : Window
    {
        const int Shown = 0x0018, Closing_ = 0x0010, Destroyed = 0x0002, Command = 0x0112, CloseCommand = 0xF060;
        bool placed, asked, leaving;

        // Where the mouse is: windows open on its screen.
        internal static Func<System.Drawing.Point> Mouse = () => System.Windows.Forms.Cursor.Position;
        // What the taskbar leaves of a window's screen, in pixels.
        internal static Func<IntPtr, System.Drawing.Rectangle> Area = window => System.Windows.Forms.Screen.FromHandle(window).WorkingArea;

        // Another program closed the window, as taskkill does, and not the user.
        public event Action Killed;

        public Pane()
        {
            Shell.Ready();
            Icon = Shell.Icon;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SetResourceReference(StyleProperty, "Pane");
            // Set here and not in the style, which counts only once the window is shown: a text can be measured before that.
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");
            FontSize = 13;
            UseLayoutRounding = true;
            // It is made on that screen, so that its size is worked out for that screen's scale. WPF counts places in units of
            // the main screen's scale.
            System.Drawing.Rectangle a = System.Windows.Forms.Screen.FromPoint(Mouse()).WorkingArea;
            float main = Native.Scale(System.Windows.Forms.Screen.PrimaryScreen.Bounds);
            // Near its corner: made for the main screen's scale at first, the window can be twice as large as it will be, and Windows
            // gives it to the screen that most of it lies on.
            Left = (a.X + 60) / main;
            Top = (a.Y + 60) / main;
            // Windows Forms runs the message loop, and would keep the keyboard's messages to itself.
            ElementHost.EnableModelessKeyboardInterop(this);
        }

        public IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        // True while ShowDialog waits.
        public bool Modal { get; private set; }

        // owner: a window of Windows Forms, or zero.
        public void Wait(IntPtr owner)
        {
            if (owner != IntPtr.Zero) new WindowInteropHelper(this).Owner = owner;
            Modal = true;
            try { ShowDialog(); }
            finally { Modal = false; }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(Handle).AddHook(Hook);
        }

        // A window that is not to take the keyboard does not. ShowActivated alone is not enough for that: before the window is
        // shown, WPF fits it to the scale of its screen with a call that activates it. So Windows is told to refuse that.
        public new void Show()
        {
            if (ShowActivated) { base.Show(); return; }
            HookProc no = (code, w, l) => code == ToActivate ? new IntPtr(1) : CallNextHookEx(IntPtr.Zero, code, w, l);
            IntPtr hook = SetWindowsHookExW(5, no, IntPtr.Zero, GetCurrentThreadId());      // 5: what happens to this thread's windows
            try { base.Show(); }
            finally { UnhookWindowsHookEx(hook); GC.KeepAlive(no); }
        }

        // From code. The window hears of it as it hears of another program's wish to close it.
        public new void Close()
        {
            asked = true;
            base.Close();
            asked = false;
        }

        IntPtr Hook(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == Shown && w != IntPtr.Zero && !placed)
            {
                placed = true;
                Rect r;
                GetWindowRect(window, out r);
                System.Drawing.Rectangle a = System.Windows.Forms.Screen.FromHandle(window).WorkingArea;
                Place(a, r.Right - r.Left, r.Bottom - r.Top);
            }
            // The user's ways to close a window come as this command first. A close without it is another program's.
            if (message == Command && ((int)w.ToInt64() & 0xFFF0) == CloseCommand) asked = true;
            if (message == Closing_ && !asked && Killed != null) Killed();
            // Behind a window without a taskbar button WPF puts one that is never seen. Closed in its place, it takes this one along.
            if (message == Destroyed && !leaving && Killed != null) Killed();
            return IntPtr.Zero;
        }

        // Where it opens, in pixels.
        protected virtual void Place(System.Drawing.Rectangle screen, int width, int height)
        {
            Put(screen.X + Math.Max(0, (screen.Width - width) / 2), screen.Y + Math.Max(0, (screen.Height - height) / 2));
        }

        // For a window as high as what is in it: no higher than its screen. The rest is then reached by scrolling.
        // And no wider: on a small screen its right side, with the buttons, would lie outside.
        protected void Limit()
        {
            System.Windows.Forms.Screen on = placed ? System.Windows.Forms.Screen.FromHandle(Handle) : System.Windows.Forms.Screen.FromPoint(Mouse());
            float scale = Native.Scale(on.Bounds);
            MaxHeight = on.WorkingArea.Height / scale - 8;
            MaxWidth = on.WorkingArea.Width / scale - 8;
            if (double.IsNaN(meant)) meant = Width;
            if (!double.IsNaN(meant)) Width = Math.Min(meant, MaxWidth);
        }
        double meant = double.NaN;      // the width that it was made with

        // For a window whose size the user can change: this large, or as large as its screen has room for.
        protected void Start(double width, double height)
        {
            System.Windows.Forms.Screen on = System.Windows.Forms.Screen.FromPoint(Mouse());
            float scale = Native.Scale(on.Bounds);
            Width = Math.Max(MinWidth, Math.Min(width, on.WorkingArea.Width / scale - 60));
            Height = Math.Max(MinHeight, Math.Min(height, on.WorkingArea.Height / scale - 60));
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            if (!double.IsInfinity(MaxHeight)) Limit();
        }

        // It was put away and not closed: the next time it is shown, it is placed anew.
        protected void Unplaced() { placed = false; asked = false; }       // and a close that comes later is not the user's of before

        protected void Put(int x, int y) { SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, NoSize | NoOrder | NoActivate); }

        // Before it gets this wide: as far to the left as that takes on its screen. Else most of it could come to lie on the screen
        // beside it, and Inside would take it there.
        protected void Room(double width)
        {
            Rect r;
            if (!placed || leaving || WindowState == WindowState.Minimized || !GetWindowRect(Handle, out r)) return;
            System.Drawing.Rectangle a = Area(Handle);
            int x = Math.Max(a.Left, a.Right - (int)Math.Ceiling(width * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX));
            if (x < r.Left) Put(x, r.Top);
        }

        // Back onto its screen with all of it, as after it grew.
        protected void Inside()
        {
            Rect r;
            if (!placed || leaving || WindowState == WindowState.Minimized || !GetWindowRect(Handle, out r)) return;
            System.Drawing.Rectangle a = Area(Handle);
            int x = Math.Max(a.Left, Math.Min(r.Left, a.Right - (r.Right - r.Left))), y = Math.Max(a.Top, Math.Min(r.Top, a.Bottom - (r.Bottom - r.Top)));
            if (x != r.Left || y != r.Top) Put(x, y);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!e.Cancel) leaving = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); return; }
            base.OnKeyDown(e);
        }

        const int ToActivate = 5;
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int kind, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        const int NoSize = 1, NoOrder = 4, NoActivate = 0x10;
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int how);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect r);
    }
}
