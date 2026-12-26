using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // What an empty box is for, written inside it: laid over the box in XAML, and gone once something is typed.
    public class Hint : TextBlock
    {
        public static readonly DependencyProperty ForProperty = DependencyProperty.Register("For", typeof(TextBox), typeof(Hint), new PropertyMetadata(null, (d, e) => ((Hint)d).Follow((TextBox)e.NewValue)));

        public Hint()
        {
            IsHitTestVisible = false;
            VerticalAlignment = VerticalAlignment.Center;
            Margin = new Thickness(12, 0, 12, 0);
            TextTrimming = TextTrimming.CharacterEllipsis;
            SetResourceReference(ForegroundProperty, "TextFillColorSecondaryBrush");
        }

        public TextBox For { get { return (TextBox)GetValue(ForProperty); } set { SetValue(ForProperty, value); } }

        void Follow(TextBox box)
        {
            if (box == null) return;
            box.TextChanged += (s, e) => Look(box.Text);
            Look(box.Text);
        }

        public void Look(string typed) { Visibility = typed.Length == 0 ? Visibility.Visible : Visibility.Hidden; }
    }
}
