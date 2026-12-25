using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

// A row of page names, with a line under the one that is open. Windows' own tabs have no dark look.
class TabStrip : Control
{
    readonly string[] names;
    readonly Color accent = Application.IsDarkModeEnabled ? Color.FromArgb(110, 165, 255) : Color.FromArgb(0, 102, 204);
    int page, over = -1;

    public event Action Turned = () => { };

    public TabStrip(params string[] names)
    {
        this.names = names;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTabList;
        AccessibleName = names[0];
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Page
    {
        get { return page; }
        set
        {
            value = (value + names.Length) % names.Length;
            if (value == page) return;
            page = value;
            AccessibleName = names[page];
            Invalidate();
            Turned();
        }
    }

    int Pad { get { return Font.Height * 3 / 4; } }

    Rectangle Place(int i)
    {
        int[] wide = names.Select(n => TextRenderer.MeasureText(n, Font).Width + 2 * Pad).ToArray();
        return new Rectangle(wide.Take(i).Sum(), 0, wide[i], Height);
    }

    int At(Point p) { return Enumerable.Range(0, names.Length).Where(i => Place(i).Contains(p)).DefaultIfEmpty(-1).First(); }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int i = At(e.Location); if (i >= 0) Page = i; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = At(e.Location); if (i != over) { over = i; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = -1; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left) Page--;
        else if (e.KeyCode == Keys.Right) Page++;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int thick = Math.Max(2, Font.Height / 7);
        using (var rest = new SolidBrush(Color.FromArgb(50, ForeColor))) e.Graphics.FillRectangle(rest, 0, Height - 1, Width, 1);
        for (int i = 0; i < names.Length; i++)
        {
            Rectangle r = Place(i);
            Color c = i == page || i == over ? ForeColor : Color.FromArgb((ForeColor.R * 3 + BackColor.R * 2) / 5, (ForeColor.G * 3 + BackColor.G * 2) / 5, (ForeColor.B * 3 + BackColor.B * 2) / 5);
            TextRenderer.DrawText(e.Graphics, names[i], Font, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (i != page) continue;
            using (var b = new SolidBrush(accent)) e.Graphics.FillRectangle(b, r.X, Height - thick, r.Width, thick);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(r, -3, -thick - 1));
        }
    }
}
