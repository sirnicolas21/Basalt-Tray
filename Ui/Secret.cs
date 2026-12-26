using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // A box for a key: covered, until Shown is set.
    public class Secret : Grid
    {
        readonly PasswordBox covered = new PasswordBox();
        readonly TextBox open = new TextBox { Visibility = Visibility.Collapsed };
        readonly Hint hint = new Hint();

        public Secret()
        {
            Children.Add(covered);
            Children.Add(open);
            Children.Add(hint);
            covered.PasswordChanged += (s, e) => hint.Look(Text);
            open.TextChanged += (s, e) => hint.Look(Text);
        }

        public string Hint { get { return hint.Text; } set { hint.Text = value; } }

        public string Text
        {
            get { return Shown ? open.Text : covered.Password; }
            set { if (Shown) open.Text = value; else covered.Password = value; }
        }

        public bool Shown
        {
            get { return open.Visibility == Visibility.Visible; }
            set
            {
                if (value == Shown) return;
                string t = Text;
                open.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                covered.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                Text = t;
                // The key is not left behind in the box that is not used.
                if (value) covered.Clear(); else open.Clear();
                hint.Look(t);
            }
        }

        public void Enter() { if (Shown) open.Focus(); else covered.Focus(); }
    }
}
