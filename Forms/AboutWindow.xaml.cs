using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Documents;

// Who made this program, what it runs, and where both are at home.
sealed partial class AboutWindow : Ui.Pane
{
    public const string Basalt = "https://github.com/jesdga95/basalt";
    // This program's own repository, as RepositoryUrl in the project file names it. Empty while that names none.
    public static readonly string Home = typeof(AboutWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Where(m => m.Key == "RepositoryUrl" && m.Value != null && m.Value.StartsWith("https://", StringComparison.Ordinal)).Select(m => m.Value).FirstOrDefault() ?? "";

    // installed: Basalt's version, or null when it is not installed.
    public AboutWindow(string installed)
    {
        InitializeComponent();
        version.Text = Lang.T("Version {0}", typeof(AboutWindow).Assembly.GetName().Version);
        basaltVersion.Text = installed == null ? Lang.T("Basalt is not installed") : "Basalt " + installed;
        author.Text = Lang.T("Made by {0}", "Andriopoulos Nikolaos");
        basalt.ToolTip = Basalt;
        home.ToolTip = Home;
        if (Home.Length == 0) homeLine.Visibility = Visibility.Collapsed;
        Loaded += (s, e) => close.Focus();
    }

    Action deed;

    // What is known about a newer BasaltTray, and what a click can do about it. does: null for nothing.
    public void Say(string text, string does, Action deed)
    {
        news.Visibility = Visibility.Visible;
        said.Text = does != null && text.Length > 0 ? text + " " : text;
        this.does.Text = does ?? "";
        this.deed = deed;
    }

    void Act(object sender, RoutedEventArgs e) { if (deed != null) deed(); }

    void Leave(object sender, RoutedEventArgs e) { Close(); }

    void Open(object sender, RoutedEventArgs e)
    {
        try { using (Process.Start(new ProcessStartInfo((string)((Hyperlink)sender).ToolTip) { UseShellExecute = true })) { } }
        catch (System.ComponentModel.Win32Exception x) { MessageBox.Show(this, x.Message, "Basalt"); }
    }
}
