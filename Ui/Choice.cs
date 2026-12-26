using System;
using System.Windows.Controls;

namespace Ui
{
    // A box to pick from or to type into. What is typed stays as it is: nothing is completed.
    public class Choice : ComboBox
    {
        public Choice()
        {
            IsEditable = true;
            IsTextSearchEnabled = false;
            SetResourceReference(StyleProperty, typeof(ComboBox));      // the theme's, which goes by the exact kind
        }

        // An entry that was typed over still counts as picked, and picking it once more would change nothing.
        protected override void OnDropDownOpened(EventArgs e)
        {
            string typed = Text;
            if (SelectedItem != null && SelectedItem.ToString() != typed) { SelectedItem = null; Text = typed; }
            base.OnDropDownOpened(e);
        }
    }
}
