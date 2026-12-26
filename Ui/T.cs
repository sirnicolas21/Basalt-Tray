using System;
using System.Windows.Markup;

// {l:T 'Close'} in XAML: the text in the language that is set, as Lang.T gives it in code.
namespace Words
{
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class T : MarkupExtension
    {
        readonly string english;
        public T(string english) { this.english = english; }
        public override object ProvideValue(IServiceProvider services) { return Lang.T(english); }
    }
}
