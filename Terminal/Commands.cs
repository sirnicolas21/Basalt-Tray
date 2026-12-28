using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// The texts between the terminal bot and its terminal: the commands in an answer, a line as it may be typed at the prompt, the warning
// about a command, and what the terminal showed as the model is given it. Only texts: nothing here knows the shell, the screen or a
// window, and nothing here writes anywhere.
static class Commands
{
    public const int MostText = 2000, MostLines = 20;       // a block above either is only to copy
    public const int MostCards = 20;                        // what an answer has beyond them stays text
    public const int First = 1500, Last = 4500;             // what Clip keeps of a long text

    const int MostLine = 8000;                              // a longer line gets the warning unread
    const string Fence = "```";

    // A block of commands in an answer.
    public sealed class Card
    {
        public int At, End;         // where the block stands in the answer, from its first fence to the end of its last
        public string Text;         // the commands, cleaned: what Copy takes
        public string[] Lines;      // each command, cleaned, as it may be typed at the prompt. None when the block is long
        public bool Long;           // above the limits: Copy alone
        public bool Cleaned;        // hidden characters were removed
        public bool Risky;
    }

    // A line ends here. The rare ones count too, since a text box breaks the line at some of them: what looks like two commands is two.
    static bool Break(char c) { return c == '\n' || c == '\r' || c == '\v' || c == '\f' || c == '\u0085' || c == '\u2028' || c == '\u2029'; }

    // The lines of a text with where each begins, the line ends left out.
    static IEnumerable<KeyValuePair<int, string>> Rows(string text)
    {
        for (int at = 0; at < text.Length; )
        {
            int end = at;
            while (end < text.Length && !Break(text[end])) end++;
            yield return new KeyValuePair<int, string>(at, text.Substring(at, end - at));
            at = end + (end + 1 < text.Length && text[end] == '\r' && text[end + 1] == '\n' ? 2 : 1);
        }
    }

    // The blocks of commands in an answer that has ended, in their order. A line that is only ``` begins one, also with a word of
    // letters and digits behind it, as in ```powershell. The next line that is only ``` ends it. Spaces around a fence do not count,
    // and a ``` inside a line is no fence. A block without an end or without a command is no card.
    //
    // Whenever one cannot tell where a block ends, there is no card, so that no sentence of the answer comes to stand in one:
    // - A block in which a new one begins had no end. It is left out, and the new one counts.
    // - After any other line that begins with ``` and is no fence, such as ```` or ``` with two words, the rest of the answer has none.
    //
    // The lines are cleaned before anything else: a fence counts as the user sees it.
    public static List<Card> Split(string answer)
    {
        var cards = new List<Card>();
        List<string> block = null;
        int from = 0;
        bool hidden = false;
        foreach (var row in Rows(answer ?? ""))
        {
            bool some;
            string line = Clean(row.Value, out some), bare = line.Trim();
            bool begins = bare.StartsWith(Fence) && bare.Skip(3).All(c => c < 128 && char.IsLetterOrDigit(c));
            if (bare.StartsWith(Fence) && !begins) break;
            if (block != null && bare == Fence)
            {
                Card c = Make(block, hidden | some);
                if (c != null) { c.At = from; c.End = row.Key + row.Value.Length; cards.Add(c); }
                block = null;
                if (cards.Count == MostCards) break;
            }
            else if (begins) { block = new List<string>(); from = row.Key; hidden = some; }
            else if (block != null) { block.Add(line); hidden |= some; }
        }
        return cards;
    }

    // The card for the lines between two fences, or null when no command is among them. Empty lines are no commands. Copy gets the
    // lines as they stand below each other, without the margin that they share.
    static Card Make(List<string> block, bool hidden)
    {
        var lines = block.Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length == 0) return null;
        int first = block.FindIndex(l => l.Trim().Length > 0), last = block.FindLastIndex(l => l.Trim().Length > 0);
        var kept = block.GetRange(first, last - first + 1);
        int margin = kept.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        string text = string.Join("\r\n", kept.Select(l => l.Trim().Length == 0 ? "" : l.Substring(margin).TrimEnd()));
        bool big = text.Length > MostText || lines.Length > MostLines;
        return new Card { Text = text, Lines = big ? new string[0] : lines, Long = big, Cleaned = hidden, Risky = Risky(text) };
    }

    // A line as it may be typed at the prompt, and whether something was removed from it. Removed is what cannot be seen and what a
    // shell or a reader takes for more than a letter:
    // - CR, LF and every other control character. So nothing in the line presses Enter, Tab or Esc, or begins an escape sequence.
    // - The line and paragraph separators.
    // - The characters that say in which direction a text runs. With them a command reads differently from what it is.
    // - The characters without width, and the others that Unicode says are not to be shown.
    // - Half of a pair, which is no character.
    // A tab and any of the other spaces become a plain space. That is not counted as removed: the line reads as before.
    public static string Clean(string line, out bool removed)
    {
        removed = false;
        var b = new StringBuilder();
        for (int i = 0; i < (line ?? "").Length; i++)
        {
            bool pair = char.IsHighSurrogate(line[i]) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1]);
            int code = pair ? char.ConvertToUtf32(line[i], line[i + 1]) : line[i];
            UnicodeCategory kind = CharUnicodeInfo.GetUnicodeCategory(code);
            if (code == '\t' || kind == UnicodeCategory.SpaceSeparator) b.Append(' ');
            else if (kind == UnicodeCategory.Control || kind == UnicodeCategory.Format || kind == UnicodeCategory.LineSeparator
                || kind == UnicodeCategory.ParagraphSeparator || kind == UnicodeCategory.Surrogate || Unseen(code)) removed = true;
            else b.Append(line, i, pair ? 2 : 1);
            if (pair) i++;
        }
        return b.ToString();
    }

    // Not to be shown, by Unicode's list of what is ignored by default, and not among the format characters: the joiner of
    // graphemes, the fillers of Hangul, two Khmer vowels, the selectors of variants, and all of the block of the tags.
    static bool Unseen(int c)
    {
        return c == 0x34F || c == 0x115F || c == 0x1160 || c == 0x17B4 || c == 0x17B5 || c >= 0x180B && c <= 0x180F || c == 0x3164
            || c >= 0xFE00 && c <= 0xFE0F || c == 0xFFA0 || c >= 0xFFF0 && c <= 0xFFF8 || c >= 0xE0000 && c <= 0xE0FFF;
    }

    // ---- the warning ----

    // A name as a command or a word of one: not inside a longer name, not a variable, with .exe or without.
    const string Before = @"(?<![\w$-])", After = @"(?:\.exe|\.com)?(?![\w-])(?!\.\w)";
    static string Word(string names) { return Before + "(?:" + names + ")" + After; }
    const string Shells = "powershell|pwsh|cmd|sh|bash|zsh", Fetch = "curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod";
    // git with what may stand before its command, as in git -C folder push.
    static readonly string Git = Word("git") + @"(?:\s+(?:-c\s+\S+|--?[\w-]+(?:=\S+)?))*\s+";

    static readonly Regex[] risks = new[]
    {
        // A delete that goes into the folders below: a word that deletes, with -Recurse, which may be as short as -r, or with cmd's /s.
        "^(?=.*" + Word("remove-item|rm|rmdir|rd|ri|del|erase") + @")(?=.*(?:(?<=\s)-(?:r|re|rec\w*|rf|fr)(?=[\s:]|$)|(?<=\s|rd|rmdir|del|erase|/[pfqa])/s(?=[\s/""']|$)))",
        // A delete in the registry.
        "^(?=.*" + Word("remove-item|remove-itemproperty|rm|rmdir|rd|ri|rp|del|erase|clear-item|clear-itemproperty") + @")(?=.*(?:(?<!\w)HK(?:LM|CU|CR|U|CC):|HKEY_|Registry::))",
        Word("reg") + @"\s+delete(?![\w-])",
        // format with a drive, which Format-Table and -Format are not, and what does the same to a disk.
        @"(?<![\w$.:-])format" + After + @"[^|;&]*(?<!\w)[a-z]:",
        Word("format-volume|clear-disk|initialize-disk|remove-partition|diskpart"),
        Word("shutdown|stop-computer|restart-computer"),
        Word("set-executionpolicy"),
        @"(?<=[\s'""])[-/](?:ep|ex[a-z]*)[\s:]+(?:bypass|unrestricted)(?![\w-])",
        // -EncodedCommand in each of its short forms. -Encoding is another thing. The shortest ones only behind PowerShell's name.
        @"(?<=[\s'""])[-/]enc(?:o(?:d(?:e(?:d(?:c[a-z]*)?)?)?)?)?(?=[\s:]|$)",
        Word("powershell|pwsh") + @"[^|;&]*?[\s'""][-/](?:e|ec|en)(?=\s|$)",
        Word("iex|invoke-expression"),
        // What comes from the web and goes straight into a shell.
        "(?:" + Word(Fetch) + @"|downloadstring|downloaddata).*\|\s*" + Word(Shells),
        Word(Shells) + @".*\$\(\s*(?:" + Fetch + @")(?![\w-])",
        Word("runas|sudo|gsudo"),
        Git + @"reset(?![\w-])[^|;&]*\s--hard(?![\w-])",
        Git + @"clean(?![\w-])",
        Git + @"push(?![\w-])[^|;&]*\s(?:--force(?:-[\w-]+)?(?:=\S*)?|-[a-z]*f[a-z]*|\+\S+)(?=\s|$)",
    }.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250))).ToArray();

    // Whether a command, or one of several lines of them, is of a kind that can delete, overwrite or change the PC:
    // a delete with all below it, format and the like, diskpart, reg delete, shutdown, Set-ExecutionPolicy, -EncodedCommand,
    // Invoke-Expression, a download that goes straight into a shell, RunAs and sudo, git reset --hard, git clean, a forced push.
    // It is for PowerShell and cmd alike, since each can start the other.
    //
    // The rule for a delete: Remove-Item, del and their other names count only with -Recurse or /s, or on the registry. One named
    // file that goes is what the user asked for, and a warning on every delete would soon not be read. A name counts wherever it
    // stands in the line, also in quotes or behind echo: better a warning too many.
    //
    // This is advice for the reader and protects nothing. A command can be written so that nothing here knows it, and what has
    // no warning is not safe for that. Nothing may be allowed or forbidden by it.
    public static bool Risky(string text)
    {
        string one = "";
        foreach (var row in Rows(text ?? ""))
        {
            bool some;
            string line = Clean(row.Value, out some).Trim();
            // A line that ends with PowerShell's `, cmd's ^ or a | goes on in the next. Inside a word both shells read over the two signs.
            bool on = line.EndsWith("`") || line.EndsWith("^") || line.EndsWith("|");
            one = (one + " " + line.Replace("`", "").Replace("^", "")).Trim();
            if (on) continue;
            if (Bad(one)) return true;
            one = "";
        }
        return Bad(one);
    }

    // A line too long to read has the warning without a look: the patterns would take their time over it.
    static bool Bad(string line)
    {
        try { return line.Length > MostLine || line.Length > 0 && risks.Any(r => r.IsMatch(line)); }
        catch (RegexMatchTimeoutException) { return true; }     // too tangled to tell
    }

    // ---- what the model is given of the terminal ----

    // A long text without its middle: an error is mostly at the end, and the command at the beginning.
    public static string Clip(string text)
    {
        text = text ?? "";
        if (text.Length <= First + Last) return text;
        int a = First, b = text.Length - Last;
        // A pair is not cut in two.
        if (char.IsLowSurrogate(text[a]) && char.IsHighSurrogate(text[a - 1])) a--;
        if (char.IsLowSurrogate(text[b]) && char.IsHighSurrogate(text[b - 1])) b++;
        return text.Substring(0, a) + "\n[… " + (b - a).ToString(CultureInfo.InvariantCulture) + " characters left out …]\n" + text.Substring(b);
    }

    // The four tags that mark the folder and the terminal's text for the model, each with the characters without width that may
    // stand in it and still let it read as the tag.
    static readonly Regex tags = new Regex(@"<(?! )(?=[\s\p{Cf}\p{Cc}]*/?[\s\p{Cf}\p{Cc}]*(?:" + Spread("folder") + "|" + Spread("terminal") + "))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string Spread(string word) { return string.Join(@"[\p{Cf}\p{Cc}]*", word.Select(c => c.ToString())); }

    // What the terminal showed, so that nothing in it ends its part of the question or begins another: <folder>, </folder>, <terminal>
    // and </terminal> get a space behind the <, in capitals and with something behind the name too.
    public static string Guard(string text) { return tags.Replace(text ?? "", "< "); }
}
