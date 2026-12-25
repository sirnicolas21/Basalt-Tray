using System.Drawing;
using System.IO;

// The program's own icon, from the exe itself: for its windows, and for the tray while Basalt's is not there.
static class AppIcon
{
    static Icon icon;

    public static Icon Icon
    {
        get
        {
            if (icon == null)
                using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream("BasaltTray.ico"))
                    icon = new Icon(s);
            return icon;
        }
    }

    public static Bitmap At(int size) { using (var one = new Icon(Icon, size, size)) return one.ToBitmap(); }
}
