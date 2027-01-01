using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// What a voice can say of a text that was written to be read. Kokoro says the words that its word list has and leaves out the
// rest without a sound: a figure, a sign, a name, and even the plural of a word that it knows. So figures and signs are written
// out here, and a word that the list lacks is given to it: made from one that it has, from two, or from its letters.
static class Wording
{
    // ---- figures ----

    static readonly string[] Ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
        "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
    static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
    static readonly string[] Big = { "", " thousand", " million", " billion", " trillion" };
    static readonly string[] Months = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

    // "one hundred forty"
    public static string Number(long n)
    {
        if (n < 0) return "minus " + Number(-n);
        if (n < 20) return Ones[n];
        if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
        if (n < 1000) return Ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + Number(n % 100) : "");
        var parts = new List<string>();
        for (int i = 0; n > 0 && i < Big.Length; i++, n /= 1000) if (n % 1000 > 0) parts.Insert(0, Number(n % 1000) + Big[i]);
        return string.Join(" ", parts);
    }

    // Figures as they stand in a text: "1,250" and "2027", "007" and a number too long to be one by its digits.
    // bare: nothing is around them that makes them an amount, so four of them may be a year.
    static string Whole(string digits, bool bare = false)
    {
        bare &= digits.IndexOf(',') < 0;
        digits = digits.Replace(",", "");
        if (digits.Length > 15 || digits.Length > 1 && digits[0] == '0') return Digits(digits);
        long n = long.Parse(digits, CultureInfo.InvariantCulture);
        // A year, and what is said like one: "twenty twenty seven".
        if (bare && digits.Length == 4 && (n >= 1100 && n < 2000 || n >= 2010 && n < 2100))
            return Number(n / 100) + (n % 100 == 0 ? " hundred" : n % 100 < 10 ? " oh " + Ones[n % 100] : " " + Number(n % 100));
        return Number(n);
    }

    static string Digits(string digits) { return string.Join(" ", digits.Where(c => c >= '0' && c <= '9').Select(c => Ones[c - '0'])); }

    // "twenty first"
    static string Nth(long n)
    {
        string said = Number(n);
        int at = said.LastIndexOf(' ') + 1;
        string last = said.Substring(at), nth;
        switch (last)
        {
            case "one": nth = "first"; break; case "two": nth = "second"; break; case "three": nth = "third"; break; case "five": nth = "fifth"; break;
            case "eight": nth = "eighth"; break; case "nine": nth = "ninth"; break; case "twelve": nth = "twelfth"; break;
            default: nth = last.EndsWith("y") ? last.Substring(0, last.Length - 1) + "ieth" : last + "th"; break;
        }
        return said.Substring(0, at) + nth;
    }

    // "the 1990s", "the '80s", "the 1800s"
    static string Decade(long n, bool year)
    {
        long tens = n % 100 / 10;
        string many = n % 100 == 0 ? null : tens == 1 ? "tens" : Tens[tens].Substring(0, Tens[tens].Length - 1) + "ies";
        if (!year) return many ?? "hundreds";
        if (many == null) return n % 1000 == 0 ? Number(n / 1000) + " thousands" : Number(n / 100) + " hundreds";
        return Number(n / 100) + " " + many;
    }

    // What stands behind a figure, written out. One of it is without the s.
    static readonly Dictionary<string, string> Units = new Dictionary<string, string>
    {
        { "GB", "gigabytes" }, { "GiB", "gigabytes" }, { "gb", "gigabytes" }, { "MB", "megabytes" }, { "MiB", "megabytes" }, { "mb", "megabytes" }, { "KB", "kilobytes" }, { "kB", "kilobytes" },
        { "KiB", "kilobytes" }, { "TB", "terabytes" }, { "ms", "milliseconds" }, { "GHz", "gigahertz" }, { "MHz", "megahertz" }, { "kHz", "kilohertz" }, { "Hz", "hertz" },
        { "fps", "frames per second" }, { "px", "pixels" }, { "km", "kilometers" }, { "kg", "kilograms" }, { "cm", "centimeters" }, { "mm", "millimeters" }, { "kW", "kilowatts" },
        { "W", "watts" }, { "V", "volts" }, { "s", "seconds" }, { "sec", "seconds" }, { "min", "minutes" }, { "h", "hours" }, { "tok", "tokens" }, { "%", "percent" },
        { "°C", "degrees Celsius" }, { "°F", "degrees Fahrenheit" }, { "°", "degrees" },
        // These only right behind the figure: with a space between, the letter is a name of its own, as in "n to 10, k to 3".
        { "k", "thousand" }, { "K", "thousand" }, { "M", "million" }, { "x", "times" }
    };
    static readonly string[] Close = { "k", "K", "M", "x" };
    static readonly Dictionary<string, string> Per = new Dictionary<string, string> { { "s", "second" }, { "sec", "second" }, { "min", "minute" }, { "m", "minute" }, { "h", "hour" }, { "hr", "hour" }, { "day", "day" },
        { "week", "week" }, { "month", "month" }, { "mo", "month" }, { "year", "year" }, { "yr", "year" } };
    static readonly string UnitNames = string.Join("|", Units.Keys.Where(k => !Close.Contains(k)).OrderByDescending(k => k.Length).Select(Regex.Escape));
    static readonly Dictionary<string, string> Coins = new Dictionary<string, string> { { "$", "dollars" }, { "€", "euros" }, { "£", "pounds" }, { "¥", "yen" } };
    static readonly Dictionary<string, string> Many = new Dictionary<string, string> { { "k", "thousand" }, { "K", "thousand" }, { "M", "million" }, { "million", "million" }, { "B", "billion" },
        { "bn", "billion" }, { "billion", "billion" }, { "trillion", "trillion" } };
    static readonly Dictionary<string, string> Titles = new Dictionary<string, string> { { "Dr", "Doctor" }, { "Mr", "Mister" }, { "Mrs", "Missus" }, { "Ms", "Miss" }, { "Prof", "Professor" } };
    const string Amount = @"(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?";
    // Before letters that are said one by one, although the voice's list has them as a word: US, IT, a.m. No word begins so.
    const string Spell = "qqq";

    // ---- a text as words ----

    // A short form with a point, written out. Where the point ends the sentence too, it stays.
    static string Out(string t, string pattern, Func<Match, string> word)
    {
        return Regex.Replace(t, pattern, m =>
        {
            int end = m.Index + m.Length;
            bool last = m.Value.EndsWith(".") && Regex.IsMatch(t.Substring(end, Math.Min(8, t.Length - end)), @"^\s*$|^\s+[A-Z]");
            return " " + word(m) + (last ? ". " : " ");
        });
    }

    // The text with all that is no word taken out or written out: what is left are letters, apostrophes and , . ! ? ; :
    // Empty: there is nothing in it to say, as in a text in another script than the Latin one.
    public static string Plain(string text)
    {
        string t = text ?? "";
        // What a char holds only half of, emoji among it, cannot be said, and a half alone must not reach what follows.
        t = Regex.Replace(t, @"[\uD800-\uDFFF]", " ");
        // The figures of other scripts as the ones that are reckoned with here.
        if (t.Any(c => c > 127 && char.IsDigit(c))) t = new string(t.Select(c => c > 127 && char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c).ToArray());
        // Much of it in other letters than Latin ones: not this voice's language. It would say the few words that it knows, and no sense.
        int latin = t.Count(c => c < 128 && char.IsLetter(c)), other = t.Count(c => c >= 0x370 && char.IsLetter(c));
        if (other * 3 > latin) return "";
        t = t.Replace('\u2212', '-').Replace('’', '\'').Replace('‘', '\'').Replace("…", ". ");
        t = Regex.Replace(t, @"\[([^\]\n]+)\]\([^)\s]+\)", "$1");                                // [words](link)
        t = Regex.Replace(t, @"(?i)\b(?:https?://|www\.)\S+", " link ");
        t = Regex.Replace(t, @"(?m)^[ \t]*```.*$", "");                                           // the line that begins or ends code
        t = Regex.Replace(t, @"(?m)^[ \t]*(?:[-*•+]|\d{1,3}[.)]|#{1,6}|>)[ \t]+", "");             // what begins a line of a list, a heading, a quote
        t = Regex.Replace(t, @"[ \t]*\|[ \t]*", ", ");                                          // a table
        // A line is a sentence.
        t = Regex.Replace(t, @"[ \t]*[\r\n]+[ \t]*", m => m.Index > 0 && ".!?:;,".IndexOf(t[m.Index - 1]) >= 0 ? " " : ". ");
        // Short forms. Each only where it is one: "No." before a figure, a title before a name, "vs" in small letters.
        t = Regex.Replace(t, @"(?i)(?<![A-Za-z])e\.g\.", " for example ");
        t = Regex.Replace(t, @"(?i)(?<![A-Za-z])i\.e\.", " that is ");
        t = Regex.Replace(t, @"(?i)(?<![A-Za-z])approx\.", " approximately ");
        t = Regex.Replace(t, @"(?<![A-Za-z])vs\.?(?![A-Za-z])", " versus ");
        t = Out(t, @"(?i)(?<![A-Za-z])etc\.", m => "and so on");
        t = Out(t, @"(?<![A-Za-z])et al\.", m => "and others");
        // Behind a name it is a street, before one a saint.
        t = Out(t, @"(?<=[A-Z][a-z]+ )St\.", m => "Street");
        t = Regex.Replace(t, @"\bSt\.(?=\s+[A-Z])", "Saint");
        t = Regex.Replace(t, @"(?i)\bwi-fi\b", "wifi");
        t = Regex.Replace(t, @"\b(Dr|Mr|Mrs|Ms|Prof)\.(?=\s+[A-Z])", m => Titles[m.Groups[1].Value]);
        t = Regex.Replace(t, @"\bNo\.\s?(?=\d)", "number ");
        t = Regex.Replace(t, @"\b(?:Ctrl|CTRL)\b", "Control");
        t = Regex.Replace(t, @"\b(?:Esc|ESC)\b", "Escape");
        t = Regex.Replace(t, @"(?i)(?<![A-Za-z])w/o(?![A-Za-z])", " without ");
        t = Regex.Replace(t, @"(?i)(?<![A-Za-z])w/(?=\s|[A-Za-z])", " with ");
        // Letters with points between them, and a few without that the voice would take for a word.
        t = Out(t, @"(?i)(?<![A-Za-z.])([ap])\.m\.", m => Spell + m.Groups[1].Value.ToLowerInvariant() + "m");
        t = Out(t, @"(?<![A-Za-z.])Ph\.D\.", m => Spell + "phd");
        t = Out(t, @"(?<![A-Za-z.])(?:[A-Za-z]\.){2,}(?![A-Za-z])", m => Spell + m.Value.Replace(".", "").ToLowerInvariant());
        t = Regex.Replace(t, @"\bI/O\b", Spell + "io");
        t = Regex.Replace(t, @"\b(US|OS|ID|IT|AM|PM)(s?)\b", m => Spell + m.Groups[1].Value.ToLowerInvariant() + (m.Groups[2].Length > 0 ? "'s" : ""));
        t = Regex.Replace(t, @"(?<=[a-z])OS\b", " " + Spell + "os");                               // macOS
        t = Regex.Replace(t, @"\(s\)", "");
        // Sums and comparisons, before the signs in them are taken for something else.
        t = Regex.Replace(t, @"(?<=\d)\s*[*×]\s*(?=\d)", " times ");
        t = Regex.Replace(t, @"(?<=\d)\s*÷\s*(?=\d)", " divided by ");
        // In a sum it divides. Else it is a share of something, as in "3.9 / 15.9 GB".
        t = Regex.Replace(t, @"(?<=\d)\s+/\s+(?=\d[\d.,]*\s*=)", " divided by ");
        t = Regex.Replace(t, @"(?<=\d)\s+/\s+(?=\d)", " of ");
        t = Regex.Replace(t, @"(?<=\d)\s?\^\s?(?=\d)", " to the power of ");
        t = Regex.Replace(t, @"\s*(?:→|⇒|->|=>)\s*", ", ");
        t = Regex.Replace(t, @"(?:>=|≥)\s?(?=\d)", " at least ");
        t = Regex.Replace(t, @"(?:<=|≤)\s?(?=\d)", " at most ");
        t = Regex.Replace(t, @">\s?(?=\d)", " more than ");
        t = Regex.Replace(t, @"<\s?(?=\d)", " less than ");
        t = Regex.Replace(t, @"≈\s?(?=\d)", " about ");
        t = t.Replace("±", " plus or minus ");
        t = Regex.Replace(t, @"!==?|≠", " is not ");
        t = Regex.Replace(t, @"={2,3}", " equals ");
        t = Regex.Replace(t, @"\b([A-Z])#", "$1 sharp ");
        t = Regex.Replace(t, @"[""“”«»`*_]|~~", " ");
        // A day as it is written in files, a span, and a sum with a minus.
        t = Regex.Replace(t, @"(?<![\d-])(\d{4})-(\d{2})-(\d{2})(?![\d-])", m =>
        {
            int month = int.Parse(m.Groups[2].Value), day = int.Parse(m.Groups[3].Value);
            return month < 1 || month > 12 || day < 1 || day > 31 ? m.Value : Months[month - 1] + " " + Nth(day) + ", " + Whole(m.Groups[1].Value, true) + " ";
        });
        t = Regex.Replace(t, @"(?<=\d)\s?–\s?(?=\d)", " to ");
        t = Regex.Replace(t, @"(?<=\d)\s+-\s+(?=\d)", " minus ");
        t = Regex.Replace(t, @"\s[-–—]+\s|[–—]", ", ");
        t = Regex.Replace(t, @"(?<![\d.,])(?:(\d{2}\d0)|'(\d0))s\b", m => Decade(long.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value), m.Groups[1].Success));
        t = Regex.Replace(t, @"\b0x([0-9A-Fa-f]+)\b", m => m.Groups[1].Length > 8 ? " a hex number " : " hex " + string.Join(" ", m.Groups[1].Value.Select(c => c <= '9' ? c.ToString() : Spell + char.ToLowerInvariant(c))) + " ");
        // Money, and what is counted.
        t = Regex.Replace(t, @"([$€£¥])\s?(" + Amount + @")(?:\s?(k|K|M|B|bn|million|billion|trillion)\b)?", m => m.Groups[2].Value + " " + (m.Groups[3].Success ? Many[m.Groups[3].Value] + " " : "")
            + (m.Groups[2].Value == "1" && !m.Groups[3].Success ? Coins[m.Groups[1].Value].TrimEnd('s') : Coins[m.Groups[1].Value]) + " ");
        t = Regex.Replace(t, @"(" + Amount + @")\s?([€£¥])", m => m.Groups[1].Value + " " + Coins[m.Groups[2].Value] + " ");
        t = Regex.Replace(t, @"(?<![A-Za-z\d.])(" + Amount + @")(?:\s?(" + UnitNames + @")|(k|K|M|x))(?:/(" + string.Join("|", Per.Keys) + @"))?(?![A-Za-z\d])", m =>
        {
            string unit = Units[m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value];
            if (m.Groups[1].Value == "1" && unit.EndsWith("s") && !unit.StartsWith("degrees")) unit = unit.Replace("s per", " per").TrimEnd('s');
            return m.Groups[1].Value + " " + unit + (m.Groups[4].Success ? " per " + Per[m.Groups[4].Value] : "") + " ";
        });
        t = Regex.Replace(t, @"\btok(?:ens?)?/s(?:ec)?\b", "tokens per second");
        t = Regex.Replace(t, @"(?<=[A-Za-z]) ?/(sec|hr|day|week|month|mo|year|yr|s|h)\b|(?<=s) ?/(min|m)\b", m => " per " + Per[m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value]);
        t = Regex.Replace(t, @"\b(\d{1,2}):(\d{2})(?::\d{2})?\b", m =>
        {
            int h = int.Parse(m.Groups[1].Value), min = int.Parse(m.Groups[2].Value);
            return h > 24 || min > 59 ? m.Value.Replace(":", " ") : Number(h) + (min == 0 ? " o'clock" : min < 10 ? " oh " + Ones[min] : " " + Number(min));
        });
        t = Regex.Replace(t, @"\b(\d{1,6})(?:st|nd|rd|th)\b", m => Nth(long.Parse(m.Groups[1].Value)));
        // "3-5 items" is a span. In a name, as in gemma-2-9b, the figures only stand beside each other.
        t = Regex.Replace(t, @"(?<![\w.-])(\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)(?![\w-]|\.\d)", "$1 to $2");
        t = Regex.Replace(t, @"(?<![\d/.])(\d{1,3})/(\d{1,3})(?![\d/.])", m => m.Value == "1/2" ? " one half " : m.Value == "24/7" ? " twenty four seven " : m.Groups[1].Value + " over " + m.Groups[2].Value);
        t = Regex.Replace(t, @"(?<![\w.])-(?=\d)", "minus ");
        t = Regex.Replace(t, @"~\s?(?=\d)", "about ");
        t = Regex.Replace(t, @"#\s?(?=\d)", "number ");
        // A letter and a figure that stand together are two things: v0.12, 35b.
        t = Regex.Replace(t, @"(?<=[A-Za-z])(?=\d)|(?<=\d)(?=[A-Za-z])", " ");
        // The figures themselves. With several points it is a version: each part is a number.
        t = Regex.Replace(t, @"(?<![\d.])\d+(?:\.\d+){2,}(?![\d.]*\d)", m => string.Join(" point ", m.Value.Split('.').Select(p => Whole(p))));
        t = Regex.Replace(t, @"(?<![\d.])(\d{1,3}(?:,\d{3})+|\d+)(?:\.(\d+))?", m => Whole(m.Groups[1].Value, !m.Groups[2].Success) + (m.Groups[2].Success ? " point " + Digits(m.Groups[2].Value) : "") + " ");
        t = Regex.Replace(t, @"\d+", m => Digits(m.Value) + " ");
        // Signs that have a word.
        t = t.Replace("&", " and ").Replace("+", " plus ").Replace("=", " equals ").Replace("@", " at ").Replace("%", " percent ").Replace("°", " degrees ");
        t = Regex.Replace(t, @"(?<=[A-Za-z])\s?\.(?=[A-Za-z])|(?<![A-Za-z.!?])\.(?=[A-Za-z])", " dot ");
        t = Regex.Replace(t, @"(?<=\w)\s?/\s?(?=\w)", " slash ");
        // getUserName, and RTX5080 that is by now RTX with its figure behind it.
        t = Regex.Replace(t, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z]{2})", " ");
        // Letters with a mark over them, as in café, without it. All else that is no letter goes.
        t = new string(t.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        t = Regex.Replace(t, @"[()\[\]{}<>]", ", ");
        t = Regex.Replace(t, @"[^A-Za-z' ,.!?;:]", " ");
        t = Regex.Replace(t, @"(?<![A-Za-z])'+|'+(?![A-Za-z])", " ");
        t = Regex.Replace(t, @"\s+", " ");
        t = Regex.Replace(t, @" ([,.!?;:])", "$1");
        t = Regex.Replace(t, @"[,;:]+(?=[.!?])|(?<=[.!?,;:])[,;:]+", "");
        t = Regex.Replace(t, @"([.!?])[.!?]+", "$1");
        t = Regex.Replace(t, @"([,.!?;:])(?=[A-Za-z])", "$1 ");
        t = t.Trim(' ', ',', ';', ':', '.', '!', '?') + (t.TrimEnd().EndsWith("?") ? "?" : t.TrimEnd().EndsWith("!") ? "!" : ".");
        return t.Any(char.IsLetter) ? t : "";
    }

    // ---- words that the voice lacks ----

    // Names that are said every day where this runs, that the list lacks and that their letters do not give.
    static readonly Dictionary<string, string> Names = new Dictionary<string, string> { { "wifi", "w ˈ I f ˌ I" }, { "ryzen", "ɹ ˈ I z ə n" }, { "qwen", "k w ˈ ɛ n" },
        { "json", "ʤ ˈ A s ə n" }, { "yaml", "j ˈ æ m ᵊ l" } };

    // Lines for a word list of their own: each word of the text that the voice's own list lacks, with its sounds.
    // sounds: those of a word in lower case, as the list has them, or null.
    public static string Lacking(string plain, Func<string, string> sounds)
    {
        var lines = new StringBuilder();
        var seen = new HashSet<string>();
        Func<string, string> list = sounds;
        sounds = w => list(w) ?? (Names.TryGetValue(w, out string own) ? own : null);
        foreach (Match m in Regex.Matches(plain ?? "", @"[A-Za-z]+(?:'[A-Za-z]+)*"))
        {
            string low = m.Value.ToLowerInvariant();
            if (!seen.Add(low) || list(low) != null) continue;
            string made = sounds(low) ?? Made(m.Value, low, sounds);
            if (made != null) lines.Append(low).Append(' ').Append(made).Append('\n');
        }
        return lines.ToString();
    }

    static string Made(string word, string low, Func<string, string> sounds)
    {
        // GPU: by its letters.
        if (word.Length <= 5 && word.All(char.IsUpper) || low.StartsWith(Spell) && low.IndexOf('\'') < 0) return Spelled(low, sounds);
        // The model's, the GPU's: the word and its ending, never another word that is only written alike.
        if (low.EndsWith("'s") || low.EndsWith("s'")) return Bent(word, low, sounds, 0) ?? Bent(word, low, sounds, 1) ?? Bent(word, low, sounds, 2);
        string plain = low.Replace("'", "");
        // With an ending on a word that the list has. Else as the list has it without its apostrophe, or in whole words. Else
        // the ending on a word in whole words, then on one with letters in it, and at last all of it in pieces.
        return Bent(word, low, sounds, 0) ?? (plain != low ? sounds(plain) : null) ?? Pieces(plain, sounds, false) ?? Bent(word, low, sounds, 1) ?? Bent(word, low, sounds, 2)
            ?? Pieces(plain, sounds, true);
    }

    static string Spelled(string letters, Func<string, string> sounds)
    {
        if (letters.StartsWith(Spell)) letters = letters.Substring(Spell.Length);
        var all = letters.Where(char.IsLetter).Select(c => Letter(c, sounds)).ToList();
        return all.Count == 0 || all.Contains(null) ? null : string.Join(" ", all);
    }

    // A letter by its name, with a weight of its own: the list has "a" without any, and "A M" would be heard as one odd word.
    static string Letter(char c, Func<string, string> sounds)
    {
        string a = char.IsLetter(c) ? sounds(c.ToString()) : null;
        return a == null || a.Contains("ˈ") || a.Contains("ˌ") ? a : "ˈ " + a;
    }

    // The last sound of a word, without the marks of its stress and its length.
    static string Last(string sound) { return sound.Split(' ').LastOrDefault(s => s.Length > 0 && s != "ˈ" && s != "ˌ" && s != "ː") ?? ""; }

    // A word with an ending that English puts behind nearly every word: tokens, loaded, making, quickly, the model's, a tokenizer.
    // rough: 1, the word under the ending may be one that the list lacks and that is made of words that it has; 2, or of those
    // and single letters.
    static string Bent(string word, string w, Func<string, string> sounds, int rough)
    {
        Func<string, string> of = stem =>
        {
            if (stem.Length < 2 || rough > 0 && stem.Length < 3 && !stem.StartsWith(Spell)) return null;
            if (stem.StartsWith(Spell)) return Spelled(stem, sounds);
            // What is written in capitals up to the ending is said by its letters: GPUs, the API's.
            bool capitals = stem.Length <= 5 && stem.Length < word.Length && word.Take(stem.Length).All(char.IsUpper) && w.StartsWith(stem);
            if (capitals) return Spelled(stem, sounds);
            return sounds(stem) ?? (rough > 0 ? Pieces(stem, sounds, rough > 1) : null);
        };
        Func<string, string> s = stem =>
        {
            string a = of(stem);
            if (a == null) return null;
            string last = Last(a);
            return a + (Array.IndexOf(new[] { "s", "z", "ʃ", "ʒ", "ʧ", "ʤ" }, last) >= 0 ? " ᵻ z" : Array.IndexOf(new[] { "p", "t", "k", "f", "θ" }, last) >= 0 ? " s" : " z");
        };
        Func<string, string> ed = stem =>
        {
            string a = of(stem);
            if (a == null) return null;
            string last = Last(a);
            return a + (last == "t" || last == "d" ? " ᵻ d" : Array.IndexOf(new[] { "p", "k", "f", "θ", "s", "ʃ", "ʧ" }, last) >= 0 ? " t" : " d");
        };
        Func<string, string, string> plus = (stem, end) => { string a = of(stem); return a == null ? null : a + " " + end; };
        // How this voice ends "maker": with an r, or British without.
        string maker = sounds("maker"), make = sounds("make"), er = maker != null && make != null && maker.StartsWith(make + " ") ? maker.Substring(make.Length + 1) : "ə ɹ";
        int n = w.Length;
        if (w.EndsWith("'s")) return s(w.Substring(0, n - 2));
        if (w.EndsWith("s'")) return of(w.Substring(0, n - 1)) ?? s(w.Substring(0, n - 2));
        if (w.EndsWith("'d")) return plus(w.Substring(0, n - 2), "d");
        if (w.EndsWith("'ll")) return plus(w.Substring(0, n - 3), "ə l");
        if (w.EndsWith("'ve")) return plus(w.Substring(0, n - 3), "v");
        if (w.EndsWith("'re")) return plus(w.Substring(0, n - 3), er);
        if (w.Contains("'")) return null;
        if (n > 3 && w.EndsWith("ies")) { string a = s(w.Substring(0, n - 3) + "y"); if (a != null) return a; }
        if (n > 4 && w.EndsWith("ers"))
        {
            string a = plus(w.Substring(0, n - 3), er) ?? plus(w.Substring(0, n - 2), er) ?? (n > 5 && w[n - 4] == w[n - 5] ? plus(w.Substring(0, n - 4), er) : null);
            if (a != null) return a + " z";
        }
        if (n > 2 && w.EndsWith("s") && !w.EndsWith("ss")) { string a = s(w.Substring(0, n - 1)) ?? (w.EndsWith("es") ? s(w.Substring(0, n - 2)) : null); if (a != null) return a; }
        if (n > 3 && w.EndsWith("ied")) { string a = ed(w.Substring(0, n - 3) + "y"); if (a != null) return a; }
        if (n > 3 && w.EndsWith("ed"))
        {
            string a = ed(w.Substring(0, n - 2)) ?? ed(w.Substring(0, n - 1)) ?? (n > 4 && w[n - 3] == w[n - 4] ? ed(w.Substring(0, n - 3)) : null);
            if (a != null) return a;
        }
        if (n > 4 && w.EndsWith("ing"))
        {
            string a = plus(w.Substring(0, n - 3), "ɪ ŋ") ?? plus(w.Substring(0, n - 3) + "e", "ɪ ŋ") ?? (n > 5 && w[n - 4] == w[n - 5] ? plus(w.Substring(0, n - 4), "ɪ ŋ") : null);
            if (a != null) return a;
        }
        if (n > 3 && w.EndsWith("er"))
        {
            string a = plus(w.Substring(0, n - 2), er) ?? plus(w.Substring(0, n - 1), er) ?? (n > 4 && w[n - 3] == w[n - 4] ? plus(w.Substring(0, n - 3), er) : null);
            if (a != null) return a;
        }
        if (n > 4 && w.EndsWith("ily")) { string a = plus(w.Substring(0, n - 3) + "y", "l i"); if (a != null) return a; }
        if (n > 3 && w.EndsWith("ly")) { string a = plus(w.Substring(0, n - 2), "l i"); if (a != null) return a; }
        return null;
    }

    // Two letters in the list are mostly short for something. These are words that other words begin or end with: plugin, upsert.
    static readonly HashSet<string> Small = new HashSet<string> { "in", "on", "up", "re" };

    // A word that no ending explains, in the fewest pieces that the list knows: words of three letters or more. letters: and
    // single letters by their names where nothing else fits. "searxng" is sear, x, n, g.
    static string Pieces(string w, Func<string, string> sounds, bool letters)
    {
        int n = w.Length;
        if (n == 0 || n > 40) return null;
        var cost = new int[n + 1];
        var from = new int[n + 1];
        var said = new string[n + 1];
        for (int i = 1; i <= n; i++)
        {
            cost[i] = int.MaxValue;
            for (int j = Math.Max(0, i - 14); j < i; j++)
            {
                if (cost[j] == int.MaxValue) continue;
                int len = i - j;
                if (len == 1 && !letters || len == 2 && !Small.Contains(w.Substring(j, 2))) continue;
                string a = len == 1 ? Letter(w[j], sounds) : sounds(w.Substring(j, len));
                if (a == null) continue;
                if (len == 2 && j == 0 && w[0] == 'r') a = "ɹ i";        // re- before a word, not the note
                int c = cost[j] + (len == 1 ? 3 : 2);
                if (c < cost[i]) { cost[i] = c; from[i] = j; said[i] = a; }
            }
        }
        if (cost[n] == int.MaxValue) return null;
        var parts = new List<string>();
        for (int i = n; i > 0; i = from[i]) parts.Insert(0, said[i]);
        return string.Join(" ", parts);
    }

    // ---- a text as it is heard ----

    // A word as it is shown while it is said, the sentence that it stands in, and when it is said: in ms from where the sound begins.
    public struct Beat { public string Word; public int Line, From, To; }

    // How long a text takes to say, counted in letters. A long word is said faster than its letters tell, and letters that are
    // said one by one take the longest.
    static double Long(string plain)
    {
        double sum = 0;
        foreach (Match m in Regex.Matches(plain, "[A-Za-z]+"))
        {
            string w = m.Value;
            if (w.StartsWith(Spell)) sum += 3 * (w.Length - Spell.Length);
            else if (w.Length >= 2 && w.Length <= 5 && w.All(char.IsUpper)) sum += 3 * w.Length;
            else sum += w.Length <= 6 ? w.Length : 6 + .4 * (w.Length - 6);
        }
        return sum;
    }

    const double Drawn = 1.7;       // so much longer is the word before a pause

    // When each word of a text is said in the sound that a voice made of it. The voice does not tell. So the time is shared out
    // by how much each word has to say, and the marks in the text are laid on the pauses in the sound: a voice pauses at most
    // commas and at most ends of a sentence, and between two pauses it speaks evenly enough.
    // text: sentences, each on a line. ms: how long the sound is. pauses: where it is silent, as Sound.Pauses finds them.
    public static List<Beat> Beats(string text, int ms, IList<int[]> pauses)
    {
        var beats = new List<Beat>();
        var weigh = new List<double>();         // what each word has to say, in letters
        var marks = new List<int>();            // the words that a pause may follow: a mark stands behind them, or their line ends
        int lines = 0;
        foreach (string line in (text ?? "").Split('\n'))
        {
            string[] tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var sofar = new StringBuilder();
            int first = beats.Count;
            double letters = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                // What begins a line of a list or a heading is not said, and the marks that shape a text are not shown.
                if (i == 0 && Regex.IsMatch(tokens[i], @"^(?:[-*•+>]|#{1,6}|\d{1,3}[.)])\z")) continue;
                // By what it adds to the line as the voice says it: a figure is long, and so is the unit behind it.
                double now = Long(Plain(sofar.Append(tokens[i]).Append(' ').ToString())), more = now - letters, w = Math.Max(1, more);
                letters = Math.Max(letters, now);
                string shown = Regex.Replace(tokens[i], @"[*`~]+|^_+|_+(?=\W*\z)|\[(?=[^\]]+\]\()|\]\([^)]*\)", "");
                // A mark that the voice says nothing of, such as a dash, is not shown. A sign that it says, such as +, is.
                if (shown.Length == 0 || !shown.Any(char.IsLetterOrDigit) && more <= 0) continue;
                string bare = shown.TrimEnd('"', '”', '\'', ')', ']');
                // Behind a mark the voice mostly pauses, and the word before that it draws out. A point in a short form is no such mark.
                if (bare.Length > 0 && ",;:.!?".IndexOf(bare[bare.Length - 1]) >= 0 && !Regex.IsMatch(bare, @"^(?:(?:[A-Za-z]\.){2,}|(?i:e\.g|i\.e|etc|vs|dr|mr|mrs|ms|prof|approx|no|st)\.)\z"))
                {
                    marks.Add(beats.Count);
                    w *= Drawn;
                }
                beats.Add(new Beat { Word = shown, Line = lines });
                weigh.Add(w);
            }
            if (beats.Count == first) continue;
            if (marks.Count == 0 || marks[marks.Count - 1] != beats.Count - 1) { marks.Add(beats.Count - 1); weigh[beats.Count - 1] *= Drawn; }
            lines++;
        }
        if (beats.Count == 0 || ms <= 0) return beats;
        marks.RemoveAt(marks.Count - 1);        // behind the last word the sound ends

        // The voice begins a moment into its sound and ends a moment before it. Between that, the time without the pauses is
        // the time that the words share.
        int from = 0, to = ms;
        var gaps = new List<int[]>();
        foreach (int[] p in pauses ?? new int[0][])
        {
            if (p[0] <= 0) from = Math.Min(Math.Max(from, p[1]), ms);
            else if (p[1] >= ms - 10) to = Math.Max(from, Math.Min(to, p[0]));      // found in frames of 10 ms
            else if (p[0] >= from) gaps.Add(p);
        }
        gaps.RemoveAll(g => g[1] > to);
        double voiced = to - from - gaps.Sum(g => g[1] - g[0]), all = weigh.Sum();
        if (voiced <= 0) { gaps.Clear(); voiced = Math.Max(1, to - from); }
        var ends = new double[beats.Count];     // where each word ends in that time, by its letters
        double done = 0;
        for (int i = 0; i < beats.Count; i++) { done += weigh[i]; ends[i] = voiced * done / all; }
        var falls = new double[gaps.Count];     // where each pause falls in it
        double before = 0;
        for (int k = 0; k < gaps.Count; k++) { falls[k] = gaps[k][0] - from - before; before += gaps[k][1] - gaps[k][0]; }

        // Marks and pauses, each in its order, laid on each other so that they lie as near as can be. A mark can be without a
        // pause, which costs Miss. A pause can be without a mark, which costs its length: a short one is more likely none.
        const double Miss = 450;
        int m = marks.Count, n = gaps.Count;
        var cost = new double[m + 1, n + 1];
        var step = new byte[m + 1, n + 1];
        for (int i = 0; i <= m; i++)
            for (int k = 0; k <= n; k++)
            {
                if (i == 0 && k == 0) continue;
                double best = double.MaxValue, c;
                if (i > 0 && (c = cost[i - 1, k] + Miss) < best) { best = c; step[i, k] = 1; }
                if (k > 0 && (c = cost[i, k - 1] + gaps[k - 1][1] - gaps[k - 1][0]) < best) { best = c; step[i, k] = 2; }
                if (i > 0 && k > 0 && (c = cost[i - 1, k - 1] + Math.Abs(ends[marks[i - 1]] - falls[k - 1])) < best) { best = c; step[i, k] = 3; }
                cost[i, k] = best;
            }
        // Where the words' time is by the letters, and where it is by the pauses: between two such places it is stretched evenly.
        var letter = new List<double> { voiced };
        var heard = new List<double> { voiced };
        for (int i = m, k = n; i > 0 || k > 0; )
        {
            if (step[i, k] == 3) { letter.Add(ends[marks[i - 1]]); heard.Add(falls[k - 1]); i--; k--; }
            else if (step[i, k] == 1) i--;
            else k--;
        }
        letter.Add(0);
        heard.Add(0);
        letter.Reverse();
        heard.Reverse();
        Func<double, double> stretched = at =>
        {
            int a = 0;
            while (a + 2 < letter.Count && at > letter[a + 1]) a++;
            return letter[a + 1] <= letter[a] ? heard[a + 1] : heard[a] + (heard[a + 1] - heard[a]) * (at - letter[a]) / (letter[a + 1] - letter[a]);
        };
        // Back into the time of the sound. A word that ends where a pause falls ends before it, and the next one begins after it.
        Func<double, bool, int> sounds = (at, begins) =>
        {
            double t = from + at;
            for (int k = 0; k < gaps.Count && (begins ? falls[k] <= at + .5 : falls[k] < at - .5); k++) t += gaps[k][1] - gaps[k][0];
            return (int)Math.Round(t);
        };
        for (int i = 0; i < beats.Count; i++)
        {
            Beat b = beats[i];
            b.From = sounds(stretched(i == 0 ? 0 : ends[i - 1]), true);
            b.To = Math.Max(b.From, sounds(stretched(ends[i]), false));
            beats[i] = b;
        }
        return beats;
    }

    // ---- an answer as it is written ----

    // Takes a text piece by piece, as a model writes it, and gives it on in sentences: a voice needs a whole one to sound right,
    // and the first one early, so that it can begin. A line is given on as it is, with what begins it: a line that begins or
    // ends code comes too, so that who reads it aloud knows where the code is.
    public sealed class Flow
    {
        const int Longest = 320;
        static readonly HashSet<string> NoEnd = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "e.g", "i.e", "etc", "vs", "dr", "mr", "mrs", "prof", "approx", "st", "fig" };
        readonly StringBuilder rest = new StringBuilder();
        int looked;         // up to here nothing ends a sentence, whatever comes

        public List<string> Add(string piece) { rest.Append(piece); return Cut(false); }

        // What is left when the text is over.
        public string End()
        {
            string all = string.Join("\n", Cut(true));
            rest.Clear();
            looked = 0;
            return all;
        }

        List<string> Cut(bool over)
        {
            var found = new List<string>();
            int i = looked;
            for (; i < rest.Length; i++)
            {
                char c = rest[i];
                bool ends = c == '\n';
                if (!ends && (c == '.' || c == '!' || c == '?'))
                {
                    // What follows says whether the sentence is over, so it has to be there first.
                    if (i + 1 == rest.Length) { if (!over) break; }
                    else if (char.IsWhiteSpace(rest[i + 1]))
                    {
                        int next = i + 1;
                        while (next < rest.Length && char.IsWhiteSpace(rest[next]) && rest[next] != '\n') next++;
                        if (next == rest.Length) { if (!over) break; ends = true; }
                        else if (rest[next] == '\n') ends = true;
                        else
                        {
                            int word = i;
                            while (word > 0 && !char.IsWhiteSpace(rest[word - 1])) word--;
                            string before = rest.ToString(word, i - word);
                            // A small letter goes on with the sentence. So does what follows a short form, letters with points
                            // between them, a single capital, and the number that begins a line of a list.
                            bool first = true;
                            for (int k = word - 1; k >= 0 && rest[k] != '\n'; k--) if (!char.IsWhiteSpace(rest[k])) { first = false; break; }
                            ends = !char.IsLower(rest[next]) && !(c == '.' && (NoEnd.Contains(before) || before.Length == 1 && char.IsUpper(before[0])
                                || Regex.IsMatch(before, @"^(?:[A-Za-z]\.)+[A-Za-z]\z") || first && before.Length <= 3 && before.Length > 0 && before.All(char.IsDigit)));
                        }
                    }
                }
                if (!ends && i >= Longest)
                {
                    // No end in sight: at the last comma, or between two words, or right here.
                    string far = rest.ToString(0, i);
                    int at = far.LastIndexOf(", ", StringComparison.Ordinal);
                    if (at < Longest / 2) at = far.LastIndexOf(' ');
                    if (at <= 0) at = i - 1;
                    i = at;
                    ends = true;
                }
                if (!ends) continue;
                string one = rest.ToString(0, i + 1).Trim();
                rest.Remove(0, i + 1);
                i = -1;
                if (one.Any(char.IsLetterOrDigit) || one.StartsWith("```")) found.Add(one);
            }
            looked = Math.Min(i, rest.Length);
            if (over && rest.Length > 0)
            {
                string last = rest.ToString().Trim();
                if (last.Any(char.IsLetterOrDigit) || last.StartsWith("```")) found.Add(last);
                rest.Clear();
                looked = 0;
            }
            return found;
        }
    }
}
