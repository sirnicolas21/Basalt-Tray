using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ui
{
    // A short note by the mouse, over all windows, that goes where the mouse goes. It takes neither the keyboard nor the mouse.
    // It says that the microphone is open, so that it is never open unseen, and what the voice says while no window shows that.
    // One that a click does something with is the exception: it waits where it came up, and takes that click.
    sealed class Toast : Border
    {
        const int High = 40, Widest = 560;      // at 100% scale
        readonly HwndSource window;
        readonly Ellipse dot = new Ellipse { Width = 12, Height = 12, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock text = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = Widest };
        readonly DispatcherTimer follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        static readonly Brush White = Cells.Frozen(System.Drawing.Color.White), Dim = Cells.Frozen(System.Drawing.Color.FromArgb(150, 255, 255, 255)),
            Now = Cells.Frozen(System.Drawing.Color.FromArgb(255, 96, 104));
        IList<Wording.Beat> read;       // the words that it shows as they are said
        int line = -1, at = -1;         // the sentence of them that stands there, and the word that is said now
        int first;                      // that sentence's first word among them
        string words = "";
        bool shown;
        long raised;                    // when it was put over all windows last
        System.Drawing.Color ink;
        Action does;                    // what a click on it does. Null: the mouse goes through it

        // What the mouse is on and the note is not to cover, in pixels, for a place of the mouse. Null: nothing, and it stands by the mouse.
        public Func<System.Drawing.Point, System.Drawing.Rectangle?> Beside = at => null;

        public Toast()
        {
            Shell.Ready();
            Background = Cells.Frozen(System.Drawing.Color.FromArgb(238, 18, 20, 23));
            BorderBrush = Cells.Frozen(System.Drawing.Color.FromArgb(90, 255, 255, 255));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(High / 2.0);
            Padding = new Thickness(16, 9, 20, 10);
            MinHeight = High;
            UseLayoutRounding = true;
            TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            text.Foreground = White;
            var row = new DockPanel();
            row.Children.Add(dot);
            row.Children.Add(text);
            Child = row;
            window = new HwndSource(new HwndSourceParameters("Basalt note")
            {
                // tool window, no focus, topmost, and the mouse goes through it
                WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 | 0x8000000 | 0x8 | 0x20,
                PositionX = 0, PositionY = 0, Width = 1, Height = 1, UsesPerPixelOpacity = true
            }) { SizeToContent = SizeToContent.Manual, RootVisual = this };
            follow.Tick += (s, e) => Place();
            MouseLeftButtonUp += (s, e) => { Action d = does; if (d != null) d(); };
        }

        public IntPtr Handle { get { return window.Handle; } }
        public string Words { get { return words; } }
        public bool Shown { get { return shown; } }
        public bool Clicked { get { return does != null; } }
        // The word that is shown as the one said now. Empty: none.
        public string Said { get { return read != null && at >= 0 && at < read.Count ? read[at].Word : ""; } }

        // Shows it by the mouse, or changes what it says. colour: of its dot. more: what stands behind the words, less bright.
        // does: what a click on it does.
        public void Say(string words, System.Drawing.Color colour, string more = null, Action does = null)
        {
            string whole = words + (string.IsNullOrEmpty(more) ? "" : "  " + more);
            // It waits for its click where it is, however often it is said again.
            if (shown && does != null && this.does != null && whole == this.words) { this.does = does; return; }
            Take(does);
            read = null;
            line = at = -1;
            this.words = whole;
            text.Inlines.Clear();
            text.Inlines.Add(new Run(words));
            if (!string.IsNullOrEmpty(more)) text.Inlines.Add(new Run("  " + more) { Foreground = Dim });
            Dot(colour);
            Up();
        }

        // Shows the sentence that the voice says, with the word that it says now in red, what it has said of it in white and what
        // is to come less bright. now: that word's place among the words. Less than the first: none is said yet. More than the last: all are.
        public void Read(IList<Wording.Beat> all, int now, System.Drawing.Color colour)
        {
            if (all == null || all.Count == 0) return;
            Take(null);
            int at = Math.Max(0, Math.Min(now, all.Count - 1));
            if (all != read || all[at].Line != line)
            {
                read = all;
                line = all[at].Line;
                first = at;
                while (first > 0 && all[first - 1].Line == line) first--;
                text.Inlines.Clear();
                var whole = new System.Text.StringBuilder();
                for (int i = first; i < all.Count && all[i].Line == line; i++)
                {
                    text.Inlines.Add(new Run(all[i].Word + " "));
                    whole.Append(all[i].Word).Append(' ');
                }
                words = whole.ToString().TrimEnd();
                this.at = int.MinValue;
            }
            if (now != this.at)
            {
                this.at = now;
                int i = first;
                foreach (Inline one in text.Inlines) { one.Foreground = i == now ? Now : i < now ? White : Dim; i++; }
            }
            Dot(colour);
            Up();
        }

        void Dot(System.Drawing.Color colour)
        {
            if (colour == ink && dot.Fill != null) return;
            ink = colour;
            dot.Fill = Cells.Frozen(colour);
        }

        // Whether it takes the mouse, for that click.
        void Take(Action does)
        {
            if ((does == null) != (this.does == null))
            {
                Native.LetThrough(Handle, does == null);
                Cursor = does == null ? null : System.Windows.Input.Cursors.Hand;
            }
            this.does = does;
        }

        void Up()
        {
            Place();
            if (does != null) follow.Stop(); else if (!follow.IsEnabled) follow.Start();
            if (shown) return;
            shown = true;
            Native.Show(Handle, true);
            Native.KeepOnTop(Handle);
            raised = Environment.TickCount64;
        }

        // By the mouse, below it and to its right, where the screen has room for that. On the honeycomb that floats: under that.
        void Place()
        {
            System.Drawing.Point mouse = Pane.Mouse();
            System.Drawing.Rectangle a = System.Windows.Forms.Screen.FromPoint(mouse).WorkingArea;
            float scale = Native.Scale(a);
            text.MaxWidth = Math.Max(120, Math.Min(Widest, a.Width / scale - 70));       // a narrow screen has all of it too
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            int wide = (int)Math.Ceiling(DesiredSize.Width * scale) + 2, high = Math.Max((int)Math.Round(High * scale), (int)Math.Ceiling(DesiredSize.Height * scale));
            System.Drawing.Rectangle? by = Beside(mouse);
            int x, y, gap = (int)(8 * scale);
            if (by != null)
            {
                x = by.Value.Left + (by.Value.Width - wide) / 2;
                y = by.Value.Bottom + gap;
                if (y + high > a.Bottom) y = by.Value.Top - high - gap;
            }
            else
            {
                x = mouse.X + 2 * gap;
                y = mouse.Y + 3 * gap;
                if (x + wide > a.Right) x = mouse.X - wide - gap;
                if (y + high > a.Bottom) y = mouse.Y - high - 2 * gap;
            }
            var r = new System.Drawing.Rectangle(Math.Max(a.Left, Math.Min(x, a.Right - wide)), Math.Max(a.Top, Math.Min(y, a.Bottom - high)), wide, high);
            // Twice: on a monitor with another scale WPF gives it another size first.
            for (int i = 0; i < 2 && Native.Area(Handle) != r; i++) Native.Put(Handle, r);
            // Other windows of the tray put themselves over all others now and then: it stays over those.
            if (!shown || Environment.TickCount64 - raised < 500) return;
            raised = Environment.TickCount64;
            Native.KeepOnTop(Handle);
        }

        public void Hide()
        {
            follow.Stop();
            Take(null);
            shown = false;
            read = null;
            line = at = -1;
            words = "";
            Native.Show(Handle, false);
        }

        public void Close() { follow.Stop(); window.Dispose(); }
    }
}
