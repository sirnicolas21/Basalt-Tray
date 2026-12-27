using System.Collections.Generic;
using System.Globalization;

// The program's words in another language. English is in the code itself: a text is looked up by its English
// wording, and one without a translation stays English. Greek.cs holds the Greek ones.
static partial class Lang
{
    static volatile Dictionary<string, string> words;       // null: English

    // setting: "en", "el", or anything else for the language that Windows shows.
    public static void Use(string setting)
    {
        string code = setting == "en" || setting == "el" ? setting : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        words = code == "el" ? Greek : null;
    }

    public static bool IsGreek { get { return words != null; } }

    public static string T(string english)
    {
        Dictionary<string, string> w = words;
        string found;
        return w != null && w.TryGetValue(english, out found) ? found : english;
    }

    // With {0}, {1} for the parts that are put in.
    public static string T(string english, params object[] parts)
    {
        return string.Format(CultureInfo.InvariantCulture, T(english), parts);
    }
}
