using System.Windows.Controls;

namespace Ui
{
    // What a window answers in a line of its own.
    static class Tone
    {
        public static void Say(TextBlock line, string words, bool bad)
        {
            line.SetResourceReference(TextBlock.ForegroundProperty, bad ? "SystemFillColorCriticalBrush" : "TextFillColorPrimaryBrush");
            line.Text = words;
        }
    }
}
