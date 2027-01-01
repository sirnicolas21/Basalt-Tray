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
        Has(installed);
        author.Text = Lang.T("Made by {0}", "Andriopoulos Nikolaos");
        basalt.ToolTip = Basalt;
        home.ToolTip = Home;
        if (Home.Length == 0) homeLine.Visibility = Visibility.Collapsed;
        Loaded += (s, e) => close.Focus();
    }

    public Action Check;        // what the button does
    Action deed;

    public void Has(string installed) { basaltVersion.Text = installed == null ? Lang.T("Basalt is not installed") : "Basalt " + installed; }

    // Whether the button can be pressed now, and what it looks for. what: null when there is nothing to look for.
    public void May(bool now, string what)
    {
        if (!now && check.IsKeyboardFocused) close.Focus();      // Enter and Esc go on closing the window
        check.IsEnabled = now;
        check.Visibility = what == null ? Visibility.Collapsed : Visibility.Visible;
        check.ToolTip = what;
    }

    // What is known about updates, and what a click can do about it. does: null for nothing.
    public void Say(string text, string does = null, Action deed = null)
    {
        news.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        said.Text = does != null ? text + " " : text;
        this.does.Text = does ?? "";
        this.deed = deed;
    }

    void Look(object sender, RoutedEventArgs e) { if (Check != null) Check(); }

    void Act(object sender, RoutedEventArgs e) { if (deed != null) deed(); }

    void Leave(object sender, RoutedEventArgs e) { Close(); }

    // Closes the window too: the browser comes up in front of it, and it would stay behind.
    void Open(object sender, RoutedEventArgs e)
    {
        try { using (Process.Start(new ProcessStartInfo((string)((Hyperlink)sender).ToolTip) { UseShellExecute = true })) { } }
        catch (System.ComponentModel.Win32Exception x) { MessageBox.Show(this, x.Message, "Basalt"); return; }
        Close();
    }
}
