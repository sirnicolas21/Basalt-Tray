using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// What the WPF windows share: the application object with its theme, and the icon. The tray icon and the message loop are Windows
// Forms', as WPF has no tray icon.
static class Shell
{
    static ImageSource icon;

    // Before the first window. More often does no harm.
    public static void Ready()
    {
        if (Application.Current != null) return;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.System };
        string here = typeof(Shell).Assembly.GetName().Name;        // the tests are built from the same files under another name
        app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/" + here + ";component/Ui/Theme.xaml", UriKind.Relative)));
    }

    // Whether windows are dark now, also when that follows Windows.
    public static bool Dark { get { return Brush("TextFillColorPrimaryBrush").Color.R > 128; } }

    // A colour of the theme that is on now.
    public static SolidColorBrush Brush(string name) { Ready(); return Application.Current.TryFindResource(name) as SolidColorBrush ?? Brushes.Gray; }

    // setting: "light", "dark", or anything else for what Windows is set to. Open windows change with it.
    public static void Look(string setting)
    {
        Ready();
        Application.Current.ThemeMode = setting == "dark" ? ThemeMode.Dark : setting == "light" ? ThemeMode.Light : ThemeMode.System;
    }

    // The program's icon: every size for a window's frame, the largest for a picture in it.
    public static ImageSource Icon { get { return icon ?? (icon = Frames().Frames[0]); } }
    public static ImageSource Picture { get { return Frames().Frames.OrderByDescending(f => f.PixelWidth).First(); } }

    static BitmapDecoder Frames()
    {
        using (Stream s = typeof(Shell).Assembly.GetManifestResourceStream("BasaltTray.ico"))
            return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    public static T[] Open<T>() where T : Window
    {
        return Application.Current == null ? new T[0] : Application.Current.Windows.OfType<T>().Where(w => w.IsVisible).ToArray();
    }
}
