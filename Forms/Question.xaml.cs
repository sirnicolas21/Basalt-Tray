using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

// A yes or no question, in a window of the tray's own and not in a Windows message box. A tray program has
// no window to put a message box on, and one that hangs on a window that is never shown is not shown either
// when the dark theme is in use. A message box also keeps the tray menu from closing while it waits.
// quiet: for a question nobody asked for, such as a download found at start. It comes up above the other
// windows but leaves the keyboard where it is, so a key meant for another program does not answer it.
sealed partial class Question : Ui.Pane
{
    const double Narrow = 400, Widest = 700;
    readonly bool quiet;
    readonly string words;

    public bool Yes, Other;         // Other: the third button
    public Action Aside;            // what the third button does, when the question stays open for it

    // The words on the buttons, where Yes and No do not say enough. third: one more button.
    public Question(string question, bool quiet, string agree = null, string refuse = null, string third = null)
    {
        InitializeComponent();
        if (agree != null) yes.Content = agree;
        if (refuse != null) no.Content = refuse;
        if (third != null) { this.third.Content = third; this.third.Visibility = Visibility.Visible; }
        this.quiet = quiet;
        ShowActivated = !quiet;
        mark.Source = Shell.Picture;
        words = question;
        // A line may break at a hyphen, which would cut a folder name in two. This one looks the same and does not break.
        text.Text = question.Replace('-', '\u2011');
        // A folder name has no place to break at, so the window is as wide as the longest word needs.
        var face = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        double word = text.Text.Split(' ', '\n').Max(w => new FormattedText(w, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, FontSize, Brushes.Black, 1).Width);
        text.Width = Math.Min(Widest, Math.Max(Narrow, word + 16));
    }

    public string Words { get { return words; } }

    // As a click on the button.
    public void Answer(bool agree) { Yes = agree; Close(); }

    void Agree(object sender, RoutedEventArgs e) { Answer(true); }
    void Refuse(object sender, RoutedEventArgs e) { Answer(false); }
    void Choose(object sender, RoutedEventArgs e) { if (Aside != null) { Aside(); return; } Other = true; Answer(false); }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (quiet) return;
        Native.SetForegroundWindow(Handle);
        yes.Focus();
    }
}
