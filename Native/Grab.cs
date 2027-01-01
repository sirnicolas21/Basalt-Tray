using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// What the screen shows, as a picture.
static class Grab
{
    [StructLayout(LayoutKind.Sequential)]
    struct Head { public int Size, Width, Height; public short Planes, Bits; public int Packing, Bytes, X, Y, Used, Needed; }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Head head, uint colours, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr what);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int wide, int high, IntPtr from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr what);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    // The tests have a screen of their own.
    internal static Func<Rectangle, BitmapSource> From = Screen;

    // That part of the screen, in pixels as Windows counts them across all monitors, one pixel of the picture for each.
    // Null: Windows does not give it, as while it asks for a password.
    public static BitmapSource Of(Rectangle a) { return a.Width <= 0 || a.Height <= 0 ? null : From(a); }

    static BitmapSource Screen(Rectangle a)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = IntPtr.Zero, picture = IntPtr.Zero, before = IntPtr.Zero;
        if (screen == IntPtr.Zero) return null;
        try
        {
            dc = CreateCompatibleDC(screen);
            // The first line at the top, four bytes for a pixel.
            var head = new Head { Size = Marshal.SizeOf(typeof(Head)), Width = a.Width, Height = -a.Height, Planes = 1, Bits = 32 };
            IntPtr bits;
            if (dc == IntPtr.Zero || (picture = CreateDIBSection(screen, ref head, 0, out bits, IntPtr.Zero, 0)) == IntPtr.Zero || bits == IntPtr.Zero) return null;
            before = SelectObject(dc, picture);
            // 0x00CC0020: as it is. 0x40000000: with the windows that Windows lays over the others by itself, such as the tray's bar.
            if (!BitBlt(dc, 0, 0, a.Width, a.Height, screen, a.X, a.Y, 0x00CC0020 | 0x40000000)) return null;
            BitmapSource made = BitmapSource.Create(a.Width, a.Height, 96, 96, PixelFormats.Bgr32, null, bits, a.Width * 4 * a.Height, a.Width * 4);
            made.Freeze();
            return made;
        }
        finally
        {
            if (before != IntPtr.Zero) SelectObject(dc, before);
            if (picture != IntPtr.Zero) DeleteObject(picture);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
