using System.Drawing;
using System.IO;

// The program's own icon, from the exe itself, for the tray while Basalt's is not there.
static class AppIcon
{
    public static Bitmap At(int size)
    {
        using (Stream s = typeof(AppIcon).Assembly.GetManifestResourceStream("BasaltTray.ico"))
        using (var one = new Icon(s, size, size)) return one.ToBitmap();
    }
}
