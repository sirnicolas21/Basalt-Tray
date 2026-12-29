using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ui
{
    // The column beside a conversation that says who talks. Each message has room at its left, and the name of who says it stands
    // there beside its first line. While that line is scrolled away, the name stays at the upper edge as long as there is something
    // of the message to see: what one reads always has a name beside it.
    //
    // The names lie over the box with the conversation and are no part of its text. So what is selected and copied there is what
    // was said, and nothing else.
    public class Speakers : Canvas
    {
        const double From = 12, Wide = 88;      // where a name begins, and how wide it is at most
        const double Letters = 11, Line = 15;   // the size of its letters, and the height of a line of them. It has two at most
        const double Down = 2, Card = 11;       // from the top of a line of the conversation to that of the name beside it, and from the top of a card
        const double Edge = 10;                 // from the upper edge to a name that stays there: as far as from the top of its message

        class One { public Section Of; public TextBlock Name; }
        readonly List<One> all = new List<One>();
        RichTextBox box;
        ScrollViewer view;
        FrameworkElement seen;          // the part of the box where its text shows
        bool again;                     // it is tried once more

        // The box that has the conversation. It lies under this in the same place.
        public void Over(RichTextBox box)
        {
            this.box = box;
            box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
            {
                // Something in the text can scroll as well, such as a long block of commands.
                var from = e.OriginalSource as ScrollViewer;
                if (from == null || from.TemplatedParent != box) return;
                if (view != from)
                {
                    view = from;
                    seen = Part(from) ?? from;
                    // Each time it makes its view, the box gives the text some room at both sides, for a caret. Here is none, and each message has its own room.
                    box.Document.PagePadding = new Thickness();
                }
                Lay();
            }));
            // A text can change where it stands, and nothing scrolls.
            box.TextChanged += (s, e) => Later();
        }

        static FrameworkElement Part(DependencyObject of)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(of, i);
                FrameworkElement found = c as ScrollContentPresenter ?? Part(c);
                if (found != null) return found;
            }
            return null;
        }

        // user: the message is the user's own.
        public void Add(Section of, string who, bool user)
        {
            var name = new TextBlock { Text = who, MaxWidth = Wide, FontSize = Letters, LineHeight = Line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Hidden };
            name.SetResourceReference(TextBlock.ForegroundProperty, user ? "TextFillColorSecondaryBrush" : "AccentTextFillColorPrimaryBrush");
            SetLeft(name, From);
            Children.Add(name);
            // One that is too long for its two lines is cut, and the tip has all of it. The others let the mouse through to the text.
            name.Measure(new Size(Wide, double.PositiveInfinity));
            bool cut = name.DesiredSize.Height > 2 * Line + 1;
            name.IsHitTestVisible = cut;
            if (cut)
            {
                name.MaxHeight = 2 * Line;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.ToolTip = who;
                name.MouseWheel += (s, e) => { e.Handled = true; box.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent }); };
            }
            all.Add(new One { Of = of, Name = name });
        }

        public void Clear() { all.Clear(); Children.Clear(); }

        // Puts the names of the messages that are in sight where those are now.
        void Lay()
        {
            if (view == null || !box.IsVisible) return;
            Point at = box.TranslatePoint(new Point(), this);
            Rect room = seen.TransformToVisual(this).TransformBounds(new Rect(seen.RenderSize)), first, last;
            Clip = new RectangleGeometry(new Rect(0, room.Top, Math.Max(0, ActualWidth), room.Height));
            // The first one whose end has not left at the upper edge. To ask for a place takes a moment, and a conversation can be long:
            // as they stand one under the other, each question settles it for half of them.
            int n = 0;
            for (int past = all.Count; n < past; )
            {
                int middle = (n + past) / 2;
                if (!Place(all[middle].Of.ContentEnd, LogicalDirection.Backward, out last)) return;
                if (at.Y + last.Bottom <= room.Top) n = middle + 1; else past = middle;
            }
            for (int i = 0; i < all.Count; i++)
            {
                TextBlock name = all[i].Name;
                if (i < n) { name.Visibility = Visibility.Hidden; continue; }
                if (!Place(all[i].Of.ContentStart, LogicalDirection.Forward, out first) || !Place(all[i].Of.ContentEnd, LogicalDirection.Backward, out last)) return;
                double high = name.DesiredSize.Height, top = at.Y + first.Top, foot = at.Y + last.Bottom;
                if (top >= room.Bottom) { for (; i < all.Count; i++) all[i].Name.Visibility = Visibility.Hidden; return; }
                SetTop(name, high > foot - top ? (top + foot - high) / 2
                    : Math.Max(top + (first.Height > 2 * Line ? Card : Down), Math.Min(room.Top + Edge, foot - high)));
                name.Visibility = Visibility.Visible;
            }
        }

        // Where the text at one end of a message stands in the box. Without a layout there is no place to be told, and for a box that
        // was never shown WPF would end the program for the question.
        bool Place(TextPointer end, LogicalDirection to, out Rect r)
        {
            TextPointer at = end.GetInsertionPosition(to);
            r = at.HasValidLayout ? at.GetCharacterRect(to) : Rect.Empty;
            if (r.IsEmpty) Later();
            return !r.IsEmpty;
        }

        // Once, when the layout is done. If there is none even then, the next change of the box brings it here again.
        void Later()
        {
            if (again) return;
            again = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { Lay(); again = false; }));
        }
    }
}
