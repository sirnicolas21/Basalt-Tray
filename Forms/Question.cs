using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A yes or no question, in a window of the tray's own and not in a Windows message box. A tray program has
// no window to put a message box on, and one that hangs on a window that is never shown is not shown either
// when the dark theme is in use. A message box also keeps the tray menu from closing while it waits.
// quiet: for a question nobody asked for, such as a download found at start. It comes up above the other
// windows but leaves the keyboard where it is, so a key meant for another program does not answer it.
sealed class Question : Form
{
    const int Edge = 20, Mark = 32, Gap = 14, Narrow = 380, Widest = 700, ButtonWide = 92, ButtonHigh = 28;

    readonly string question;
    readonly bool quiet;
    readonly Label text;
    readonly Button yes, no;
    readonly List<Font> fonts = new List<Font>();
    Icon mark;
    float scale = 1;

    public bool Yes;

    public Question(string question, bool quiet)
    {
        this.question = question;
        this.quiet = quiet;
        Text = "Basalt";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;
        text = new Label { Text = question, UseMnemonic = false };
        yes = new Button { Text = Lang.T("Yes"), FlatStyle = FlatStyle.System };
        no = new Button { Text = Lang.T("No"), FlatStyle = FlatStyle.System };
        yes.Click += (s, e) => { Yes = true; Close(); };
        no.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { text, yes, no });
        AcceptButton = yes;
        CancelButton = no;      // Esc, like the window's own X, is a no
        // On the screen where the mouse is: that is where the user looks.
        Screen screen = Screen.FromPoint(Cursor.Position);
        Location = screen.WorkingArea.Location;
        Arrange(Native.Scale(screen.Bounds));
    }

    protected override bool ShowWithoutActivation { get { return quiet; } }

    // Above the other windows. Set here and not with TopMost, which would also take the keyboard.
    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x8; return p; }
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    void Arrange(float to)
    {
        scale = to;
        // The fonts of an earlier scale are kept until the window closes: a control may still hold one.
        Font plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
        fonts.Add(plain);
        Icon old = mark;
        mark = SystemIcons.GetStockIcon(StockIconId.Help, S(Mark));
        if (old != null) old.Dispose();
        // A folder name has no place to break at, so the window is as wide as the longest word needs.
        int word = question.Split(new[] { ' ', '\n' }).Max(w => TextRenderer.MeasureText(w, plain, Size.Empty, TextFormatFlags.NoPrefix).Width);
        int wide = Math.Min(S(Widest), Math.Max(S(Narrow), word + S(16)));
        SuspendLayout();
        Font = plain;
        // The label says how high it is at that width: it is the one that breaks the lines.
        int high = text.GetPreferredSize(new Size(wide, 0)).Height;
        int left = S(Edge + Mark + Gap), below = S(Edge) + Math.Max(S(Mark), high) + S(Edge);
        text.SetBounds(left, S(Edge), wide, high);
        int right = left + wide;
        no.SetBounds(right - S(ButtonWide), below, S(ButtonWide), S(ButtonHigh));
        yes.SetBounds(right - S(2 * ButtonWide + 10), below, S(ButtonWide), S(ButtonHigh));
        ResumeLayout();
        // Windows measures the frame for the main monitor's scale, so the inside is measured after it was set.
        var want = new Size(right + S(Edge), below + S(ButtonHigh + 16));
        ClientSize = want;
        if (IsHandleCreated && ClientSize != want) Size = new Size(Width + want.Width - ClientSize.Width, Height + want.Height - ClientSize.Height);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (mark != null) e.Graphics.DrawIcon(mark, new Rectangle(S(Edge), S(Edge), S(Mark), S(Mark)));
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + Math.Max(0, (a.Width - Width) / 2), a.Y + Math.Max(0, (a.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!quiet) Native.SetForegroundWindow(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        // Dragged to a monitor with another scale: Windows names the new scale and place.
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        var at = new Point(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4));
        base.WndProc(ref m);        // WinForms resizes the fonts its own way first
        Arrange(to);
        Location = at;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (Font f in fonts) f.Dispose();
            if (mark != null) mark.Dispose();
        }
        base.Dispose(disposing);
    }
}
