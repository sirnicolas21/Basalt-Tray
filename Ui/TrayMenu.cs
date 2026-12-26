using System;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace Ui
{
    // The menu of the tray icon and of the overlay. A menu belongs to a window, and gets its scale and its keyboard from there.
    // The tray has none, so there is one of a single unseen point, under the mouse, while the menu is open.
    class TrayMenu : ContextMenu, System.Windows.Forms.IMessageFilter
    {
        HwndSource under;

        public TrayMenu()
        {
            SetResourceReference(StyleProperty, typeof(ContextMenu));
            Closed += (s, e) => Shut();
        }

        // Takes away what an open menu had.
        void Shut()
        {
            System.Windows.Forms.Application.RemoveMessageFilter(this);
            HwndSource w = under;
            under = null;
            // Later: the menu is still on its way out, and goes with it.
            if (w != null) Dispatcher.BeginInvoke(() => w.Dispose());
        }

        public event Action Opening = () => { };

        // Brings its lines up to date.
        public void Fill() { Opening(); }

        public void Open() { Open(System.Windows.Forms.Cursor.Position); }

        // at: in pixels.
        public void Open(System.Drawing.Point at)
        {
            if (under != null && !under.IsDisposed) { IsOpen = false; return; }
            // Its window was taken away from outside, and the menu went with it without a word: it would never open again.
            if (under != null) { IsOpen = false; Shut(); }
            Fill();
            var point = new Border();
            try
            {
                under = new HwndSource(new HwndSourceParameters("BasaltTray menu")
                {
                    WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x88,       // a popup that is seen, topmost and without a taskbar button
                    PositionX = at.X, PositionY = at.Y, Width = 1, Height = 1, UsesPerPixelOpacity = true, HwndSourceHook = Hook
                }) { RootVisual = point };
                System.Windows.Forms.Application.AddMessageFilter(this);
                PlacementTarget = point;
                Placement = PlacementMode.Bottom;       // or above it, where there is no room
                Native.SetForegroundWindow(under.Handle);       // or a click in another program would not close it
                IsOpen = true;
            }
            catch (Exception) { Shut(); throw; }       // or the next time would take it for open
        }

        // The message loop is Windows Forms', which does not hand the keys to WPF by itself.
        public bool PreFilterMessage(ref System.Windows.Forms.Message m)
        {
            if (under == null || m.HWnd != under.Handle || m.Msg < 0x100 || m.Msg > 0x109) return false;       // WM_KEYFIRST, WM_KEYLAST
            var key = new MSG { hwnd = m.HWnd, message = m.Msg, wParam = m.WParam, lParam = m.LParam };
            return ComponentDispatcher.RaiseThreadMessage(ref key);
        }

        // Another program came to the front: a menu does not stay open behind it.
        IntPtr Hook(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message == 0x1C && w == IntPtr.Zero) IsOpen = false;       // WM_ACTIVATEAPP
            // Alt+F4: Alt closes the menu, and F4 would close this window under it while the menu still fades.
            else if (message == 0x112 && ((int)w.ToInt64() & 0xFFF0) == 0xF060) { handled = true; IsOpen = false; }       // WM_SYSCOMMAND, SC_CLOSE
            return IntPtr.Zero;
        }
    }
}
