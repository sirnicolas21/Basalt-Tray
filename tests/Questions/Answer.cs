using System; using System.Collections.Generic; using System.Linq; using System.Runtime.InteropServices; using System.Windows.Forms;
// Answers the tray's own question windows, and says so when one of them is open but not shown by Windows.
static class Answer
{
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
    static readonly HashSet<Question> seen = new HashSet<Question>();
    public static bool Hidden(IntPtr h) { int v; DwmGetWindowAttribute(h, 14, out v, 4); return v != 0; }
    public static string Text(Question q) { return q.Controls.OfType<Label>().First().Text; }
    public static void Click(Question q, bool yes) { var b = q.Controls.OfType<Button>().ToArray(); (yes ? b[0] : b[1]).PerformClick(); }
    public static void Questions(Func<string, bool> decide, Action<string, bool> note)
    {
        foreach (Question q in Application.OpenForms.OfType<Question>().ToArray())
        {
            if (!q.Visible || !seen.Add(q)) continue;
            if (Hidden(q.Handle)) Console.WriteLine("FAIL  a question window is open but Windows does not show it: " + Text(q));
            bool yes = decide(Text(q)); note(Text(q), yes); Click(q, yes);
        }
    }
}
