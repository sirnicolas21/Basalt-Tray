using System;
using System.Windows;
using System.Windows.Controls;

namespace Ui
{
    // One line of the tray menu.
    class Entry : MenuItem
    {
        string text = "";
        // The theme puts a box before a line that can be checked, and moves its text aside. Here every line has the same small
        // room before its text, with a tick in it when that is on.
        readonly TextBlock tick = new TextBlock { Width = 14, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

        public Entry(Action action = null)
        {
            SetResourceReference(StyleProperty, typeof(MenuItem));      // the theme names its styles after the exact type
            tick.SetResourceReference(TextBlock.FontFamilyProperty, "SymbolThemeFontFamily");
            Icon = tick;
            if (action != null) Click += (s, e) => { if (e.Source == this) action(); };
        }

        protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); tick.Text = "\uE73E"; }
        protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); tick.Text = ""; }

        // Shown as it is: an underscore would else mark a letter for the keyboard, and a server's name may have one.
        public string Text { get { return text; } set { if (value != text) { text = value; Header = value.Replace("_", "__"); } } }
        public bool Shown { get { return Visibility == Visibility.Visible; } set { Visibility = value ? Visibility.Visible : Visibility.Collapsed; } }
    }
}
