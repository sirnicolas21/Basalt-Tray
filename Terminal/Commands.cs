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
        public string[] Lines;      // each command, cleaned, as it may be typed at the prompt. None when the block is only to copy
        public bool Long;           // above the limits
        public bool Whole;          // one command over several lines, such as a loop: a single line of it would not run, or not as meant
        public bool Cleaned;        // hidden characters were removed
        public bool Risky;
        public string Came = "";    // what stood between the commands of a block that shows prompts, and is none
    }

    // A line ends here. The rare ones count too, since a text box breaks the line at some of them: what looks like two commands is two.
    public static bool Break(char c) { return c == '\n' || c == '\r' || c == '\v' || c == '\f' || c == '\u0085' || c == '\u2028' || c == '\u2029'; }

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

    // The blocks of commands in an answer that has ended, in their order. A line that is only ``` begins one, also with one word
    // behind it, as in ```powershell, and behind the sign of a list, as in 1. ```. The next line that is only ``` ends it. Spaces
    // around a fence do not count. A block without an end or without a command is no card.
    //
    // Whenever one cannot tell where a block ends, there is no card, so that no sentence of the answer comes to stand in one:
    // - A block in which a new one begins had no end. It is left out, and the new one counts.
    // - After any other line with a ``` that has no second one, such as ```` or a sentence that ends with it, the rest of the answer
    //   has none: it can begin a block or end one. With a second one it is a command inside a sentence, and no fence.
    //
    // The lines are cleaned before anything else: a fence counts as the user sees it.
    //
    // cmd: the commands are for the Command Prompt, and not for PowerShell. folder: where the shell is, or null.
    public static List<Card> Split(string answer, bool cmd = false, string folder = null)
    {
        var cards = new List<Card>();
        List<string> block = null;
        string word = "";
        int from = 0;
        bool hidden = false;
        foreach (var row in Rows(answer ?? ""))
        {
            bool some;
            string line = Clean(row.Value, out some), bare = line.Trim(), item = listed.Replace(bare, "");
            bool begins = item.StartsWith(Fence) && item.Skip(3).All(c => c < 128 && (char.IsLetterOrDigit(c) || "+#._-".IndexOf(c) >= 0));
            if (!begins && (Fences(bare) % 2 == 1 || block != null && bare.StartsWith(Fence))) break;
            if (block != null && bare == Fence)
            {
                Card c = Make(block, word, hidden | some, cmd, folder);
                if (c != null) { c.At = from; c.End = row.Key + row.Value.Length; cards.Add(c); }
                block = null;
                if (cards.Count == MostCards) break;
            }
            else if (begins) { block = new List<string>(); word = item.Substring(3).ToLowerInvariant(); from = row.Key; hidden = some; }
            else if (block != null) { block.Add(line); hidden |= some; }
        }
        return cards;
    }

    // The sign of a list before a fence.
    static readonly Regex listed = new Regex(@"^(?:[-*+]|\d{1,3}[.)])\s+(?=```)", RegexOptions.CultureInvariant);

    static int Fences(string line)
    {
        int n = 0;
        for (int at = 0; (at = line.IndexOf(Fence, at, StringComparison.Ordinal)) >= 0; at += 3) n++;
        return n;
    }

    // What a block for a shell is named. Any other name is the one of a language or of a kind of text, and so is no command.
    static readonly string[] shells = { "", "powershell", "pwsh", "posh", "ps", "ps1", "powershell5", "powershell7", "cmd", "bat", "batch", "dos", "shell", "sh", "bash", "zsh", "console", "terminal" };

    // The card for the lines between two fences, or null when no command is among them. Empty lines and lines that only explain are
    // no commands. Copy gets the lines as they stand below each other, without the margin that they share.
    static Card Make(List<string> block, string word, bool hidden, bool cmd, string folder)
    {
        bool shell = Array.IndexOf(shells, word) >= 0, written = Written(block, cmd).Any(x => x);
        if (shell) block = Pulled(Here(block, word, cmd), cmd);
        // A line with a prompt before it shows how it looks when it runs. Then the others are what came, and the prompt is no
        // part of the command: cmd would write into the file that is named behind its >. The first line that is no remark says
        // which prompt it is, or else one with a folder further down, behind what a shell says when it starts. Any other > or $ is
        // none, but part of a text that the command writes, or before the file that its output goes to. All of it stays then.
        var bare = block.Select(l => { char s; string rest = Unprompted(l, cmd, folder, out s); return new { Rest = rest, Sign = s }; }).ToList();
        int lead = block.FindIndex(l => l.Trim().Length > 0 && !Explains(l.TrimStart()));
        char sign = lead >= 0 && bare[lead].Rest != null ? bare[lead].Sign : !written && bare.Any(l => l.Sign == 'f') ? 'f' : '\0';
        bool shows = sign != '\0';
        var came = new List<string>();
        if (shows)
        {
            // Without a prompt, a line belongs to the command before it as long as that goes on.
            var typed = new List<string>();
            string one = null;
            bool goes = false;
            for (int i = 0; i < block.Count; i++)
            {
                bool more = bare[i].Sign == '+' && sign != '$', prompted = bare[i].Sign == sign || more;
                string own = prompted ? bare[i].Rest : block[i];
                if (!prompted && !goes)
                {
                    if (own.Trim().Length > 0 && Unprompted(own.TrimEnd() + " x", cmd, folder, out _) != "x") came.Add(own.TrimEnd());
                    continue;
                }
                typed.Add(own);
                one = one == null || prompted && !more ? own : Added(one, " " + own, cmd);
                goes = Goes(one, cmd, out _) || !Closed(one, cmd, out _);
            }
            block = shell ? Pulled(typed, cmd) : typed;
        }
        var lines = block.Select(l => l.TrimEnd()).Where(l => !Explains(l.TrimStart())).ToList();
        int count = lines.Count(l => l.Length > 0);
        if (count == 0) return null;
        int first = block.FindIndex(l => l.Trim().Length > 0), last = block.FindLastIndex(l => l.Trim().Length > 0);
        var kept = block.GetRange(first, last - first + 1);
        int margin = kept.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        // A remark that only the other shell knows gets this one's sign before it. As it stands it would run, and a > in it empties a file.
        bool other = !shell || word == "console" && !shows;
        var stands = Written(kept, cmd);
        string text = string.Join("\r\n", kept.Select((l, i) => l.Trim().Length == 0 ? "" : (!other && !stands[i] && (cmd ? remark : remarkCmd).IsMatch(l) ? cmd ? "rem " : "# " : "") + l.Substring(margin).TrimEnd()));
        bool big = text.Length > MostText || count > MostLines;
        lines = Joined(lines, cmd);
        int end;
        bool whole = !big && !other && lines.Count > 1 && (!lines.All(l => Closed(l, cmd, out end)) || lines.Skip(1).Any(l => half.IsMatch(l)));
        return new Card { Text = text, Lines = big || other || whole ? new string[0] : lines.ToArray(), Long = big && !other, Whole = whole, Cleaned = hidden,
            Risky = Risky(text, cmd) || !other && lines.Append(whole ? string.Join(" ; ", lines.Select(l => Said(l, cmd))) : "").Any(l => Risky(l, cmd)), Came = string.Join("\n", came) };
    }

    // A line that only explains, in either shell.
    static readonly Regex explains = new Regex(@"^(?:#|::|rem(?:\s|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static bool Explains(string line) { return explains.IsMatch(line); }
    static readonly Regex remark = new Regex(@"^\s*#", RegexOptions.CultureInvariant), remarkCmd = new Regex(@"^\s*(?:::|rem(?:\s|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Which lines of a block stand in a text of several lines, @' or @", that a command of PowerShell's writes somewhere. They are meant
    // to stand there as they are.
    static bool[] Written(List<string> block, bool cmd)
    {
        var all = new bool[block.Count];
        string end = null;
        for (int i = 0; i < all.Length && !cmd; i++)
        {
            string l = block[i].Trim();
            if (end != null && l.StartsWith(end, StringComparison.Ordinal)) end = null;
            all[i] = end != null;
            if (end == null) end = l.EndsWith("@'", StringComparison.Ordinal) ? "'@" : l.EndsWith("@\"", StringComparison.Ordinal) ? "\"@" : null;
        }
        return all;
    }

    // A line of a Unix shell goes on in the next one behind a \, for which this shell has a sign of its own. Elsewhere a \ at the end is
    // one of a folder, as in cd \, unless an option begins the next line.
    static readonly Regex unix = new Regex(@"(?<=\s)\\\s*$", RegexOptions.CultureInvariant), option = new Regex(@"^\s*--?[a-z]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static List<string> Here(List<string> block, string word, bool cmd)
    {
        bool all = word == "bash" || word == "sh" || word == "zsh";
        return block.Select((l, i) => all || i + 1 < block.Count && option.IsMatch(block[i + 1]) ? unix.Replace(l, cmd ? "^" : "`") : l).ToList();
    }

    // An else, a catch or the like that begins a line, as scripts have it, goes up behind the bracket before it, and what only explains
    // between the two is left out. At the prompt the if has run by then, and no shell takes an else alone. So does the while of a do:
    // that is one with nothing to do itself.
    static readonly Regex late = new Regex(@"^(?:else|elseif|catch|finally|until)(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), lateCmd = new Regex(@"^else(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static List<string> Pulled(List<string> block, bool cmd)
    {
        var all = new List<string>();
        var stands = Written(block, cmd);
        int before = -1;            // the last line that has a command
        for (int i = 0; i < block.Count; i++)
        {
            string bare = block[i].Trim();
            bool ends = !cmd && loop.IsMatch(bare) && Said(bare, cmd).TrimEnd(' ', ';').EndsWith(')')
                && !block.Skip(i + 1).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !Explains(l), "").StartsWith('{');
            if (before >= 0 && !stands[i] && (ends || (cmd ? lateCmd : late).IsMatch(bare)) && Said(all[before], cmd).TrimEnd().EndsWith(cmd ? ')' : '}'))
            {
                all[before] = Said(all[before], cmd).TrimEnd() + " " + bare;
                all.RemoveRange(before + 1, all.Count - before - 1);
                continue;
            }
            if (bare.Length > 0 && (stands[i] || !Explains(bare))) before = all.Count;
            all.Add(block[i]);
        }
        return all;
    }
    static readonly Regex loop = new Regex(@"^while\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The second half of a command that began on the line before, and that no shell takes alone: such an else, the { of an if, or .Count.
    static readonly Regex half = new Regex(@"^(?:(?:else|elseif|catch|finally|until)(?![\w-])|\{|\.[a-z]+\s*(?:\(|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A prompt as it stands before a command: PS C:\folder>, PS>, C:\folder>, $ or > with a space, and of a further line PowerShell's >>
    // and cmd's More?. One of Python's environments may stand before it, as in (.venv) PS C:\folder>.
    static readonly Regex prompt = new Regex(@"^\s*(?:\([\w.-]+\)\s+)?(?:(?<f>PS\s+(?:[a-z]\w*:|\\\\|~|/)[^<>|""?*]*>)\s*|(?<p>PS>)\s*|(?<d>\$)\s+|(?<m>>>|More\?)\s+|(?<o>>)\s+|(?<at>[a-z]:\\[^<>|""?*/]*)(?<!\s)>(?!>)\s*)(?=\S)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The line without the prompt before it, or null when it has none. C:\folder> alone can also be a program whose output goes into a
    // file: it is a prompt when it is the shell's own folder, or when its last name has neither a dot nor an option behind it. A > at
    // the begin is cmd's own. sign: f for a prompt with a folder, p for PS>, $, >, or + for >>.
    static string Unprompted(string line, bool cmd, string folder, out char sign)
    {
        Match m = prompt.Match(line);
        sign = m.Groups["p"].Success ? 'p' : m.Groups["d"].Success ? '$' : m.Groups["m"].Success ? '+' : m.Groups["o"].Success ? '>' : 'f';
        bool there = m.Success && !(cmd && sign == '>') && (sign != '+' || cmd == m.Groups["m"].Length > 2);
        if (there && m.Groups["at"].Success)
        {
            string at = m.Groups["at"].Value.TrimEnd('\\'), name = at.Substring(at.LastIndexOf('\\') + 1);
            there = string.Equals(at, (folder ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || !name.Contains('.') && !name.Contains(" -");
        }
        if (!there) sign = '\0';
        return there ? line.Substring(m.Length) : null;
    }

    // The commands, each on one line, also one that was written over several. It goes on in the next line behind a | or two & or |,
    // behind PowerShell's ` and there also behind a comma or an operator, and behind cmd's ^, which joins two halves of a word when
    // there is no space. A line that begins with a | or two & goes on from the one before. A remark at the end of a line that goes on
    // is left out: on one line it would take the rest of the command with it. An empty line is where a ` or a ^ goes on to, and so
    // ends the command. Behind a | it is read over.
    static List<string> Joined(List<string> lines, bool cmd)
    {
        var all = new List<string>();
        bool on = false, tight = false, sign = false;
        foreach (string l in lines)
        {
            string line = l, bare = l.Trim(), end;
            if (bare.Length == 0) { on &= !sign; continue; }
            bool cut, more = Goes(line, cmd, out cut);
            if (cut) line = line.Substring(0, line.Length - 1);
            else if (more) line = Said(line, cmd);
            end = line.TrimEnd();
            if (all.Count > 0 && (on || bare.StartsWith('|') || bare.StartsWith("&&", StringComparison.Ordinal))) all[all.Count - 1] = Added(all[all.Count - 1], (tight && !char.IsWhiteSpace(line[0]) ? "" : " ") + line.Trim(), cmd).Trim();
            else all.Add(line.Trim());
            tight = cut && cmd && end.Length == line.Length;
            sign = cut;
            on = more;
        }
        return all;
    }

    // A command with what goes on from it. One that is longer than what is read grows no more: it has its warning by then, and to read
    // it anew with each line would take its time.
    static string Added(string line, string more, bool cmd) { return line.Length > MostLine ? line : Said(line, cmd) + more; }

    // Whether a line goes on in the next one. cut: by the sign for that at its end, which is no part of the command then.
    static bool Goes(string line, bool cmd, out bool cut)
    {
        string code = Said(line, cmd), end = code.TrimEnd(), bare = line.TrimEnd();
        char sign = cmd ? '^' : '`';
        cut = code.Length == line.Length && bare.Length > 1 && bare[bare.Length - 1] == sign && bare[bare.Length - 2] != sign;
        int from;
        Closed(end, cmd, out _, out from);
        return cut || end.EndsWith('|') || end.EndsWith("&&", StringComparison.Ordinal) || !cmd && (end.EndsWith(',') || unfinished.IsMatch(end.Substring(from)));
    }

    // An expression of PowerShell's that ends with an operator, as $a -and or $x = 1 +. A command goes on behind none, also when what it
    // gives goes to a variable: it can end with a *, as $x = Get-ChildItem * does, or with an option of the same name, as -NotMatch. Nor
    // is each that begins with a digit an expression: 7z is a program.
    static readonly Regex unfinished = new Regex(@"^[\s;]*(?>(?:(?:\[[\w.\[\]]+\]\s*)?\$[^=\s""'(]+\s*[-+*/%]?=\s*){0,3})(?:(?<==)|(?:[$(\[""'@!]|\d[\d.]*(?:[kmgtp]b)?(?![\w.])).*\s(?:[-+*/%]|-(?:and|or|xor|b(?:and|or|xor)|sh[lr]|f|is(?:not)?|as|join|[ic]?(?:eq|ne|[gl][te]|(?:not)?(?:like|match|contains|in)|replace|split))))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The line without the remark at its end.
    static string Said(string line, bool cmd)
    {
        int at;
        Closed(line, cmd, out at);
        return at == line.Length ? line : line.Substring(0, at).TrimEnd();
    }

    // Whether all that a line opens is closed in it: brackets, and quotes. A text of several lines, @' or @", is not. In cmd a quote ends
    // with its line, and a ) that closes nothing is a letter like others. remark: where PowerShell's # begins what only explains, or the
    // end of the line. from: where the last command of the line begins, with the sign that stands before it.
    static bool Closed(string line, bool cmd, out int remark) { return Closed(line, cmd, out remark, out _); }
    static bool Closed(string line, bool cmd, out int remark, out int from)
    {
        remark = line.Length;
        from = 0;
        bool even = cmd || !line.Contains("<#") || line.Contains("#>");
        int deep = 0;
        char quote = '\0';
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (cmd ? c == '^' && quote == '\0' : c == '`' && quote != '\'') { i++; continue; }
            // PowerShell takes the curly quotes for plain ones.
            if (!cmd && "\u2018\u2019\u201a\u201b".IndexOf(c) >= 0) c = '\'';
            if (!cmd && "\u201c\u201d\u201e".IndexOf(c) >= 0) c = '"';
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c == '"' || c == '\'' && !cmd) quote = c;
            else if (c == '#' && !cmd && (i == 0 || " ;(){}|,".IndexOf(line[i - 1]) >= 0)) { remark = i; break; }
            else if (c == '(' || !cmd && (c == '{' || c == '[')) deep++;
            else if (c == ')' ? deep > 0 || !cmd : !cmd && (c == '}' || c == ']')) { if (--deep < 0) even = false; }
            else if (deep == 0 && (c == ';' || c == '|' || c == '&')) from = i;
        }
        return even && deep == 0 && (cmd || quote == '\0');
    }

    // A line as it may be typed at the prompt, and whether something was removed from it. Removed is what cannot be seen and what a
    // shell or a reader takes for more than a letter:
    // - CR, LF and every other control character. So nothing in the line presses Enter, Tab or Esc, or begins an escape sequence.
    // - The line and paragraph separators.
    // - The characters that say in which direction a text runs. With them a command reads differently from what it is.
    // - The characters without width, and the others that Unicode says are not to be shown.
    // - Half of a pair, which is no character.
    // - An accent that makes no character with its letter. The terminal shows the letter without it.
    // A tab and any of the other spaces become a plain space. That is not counted as removed: the line reads as before.
    public static string Clean(string line, out bool removed)
    {
        removed = false;
        var b = new StringBuilder();
        int letter = 0;             // the one before, with the accents that it got
        for (int i = 0; i < (line ?? "").Length; i++)
        {
            bool pair = char.IsHighSurrogate(line[i]) && i + 1 < line.Length && char.IsLowSurrogate(line[i + 1]);
            int code = pair ? char.ConvertToUtf32(line[i], line[i + 1]) : line[i];
            UnicodeCategory kind = CharUnicodeInfo.GetUnicodeCategory(code);
            bool accent = Accent(code);
            int both = accent && letter != 0 ? TermScreen.Together(letter, code) : 0;
            if (code == '\t' || kind == UnicodeCategory.SpaceSeparator) { b.Append(' '); letter = 0; }
            else if (kind == UnicodeCategory.Control || kind == UnicodeCategory.Format || kind == UnicodeCategory.LineSeparator
                || kind == UnicodeCategory.ParagraphSeparator || kind == UnicodeCategory.Surrogate || Unseen(code) || accent && both == 0) removed = true;
            else { b.Append(line, i, pair ? 2 : 1); letter = accent ? both : code; }
            if (pair) i++;
        }
        return b.ToString();
    }

    // An accent for the letters of any script. Those that belong to one script, as the vowels of Thai, are left as they are.
    static bool Accent(int c)
    {
        return c >= 0x300 && c <= 0x36F || c >= 0x1AB0 && c <= 0x1AFF || c >= 0x1DC0 && c <= 0x1DFF || c >= 0x20D0 && c <= 0x20FF || c >= 0xFE20 && c <= 0xFE2F;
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
    const string Shells = "powershell|pwsh|cmd|sh|bash|zsh", Deletes = "remove-item|rm|rmdir|rd|ri|del|erase", Keys = Deletes + "|remove-itemproperty|rp|clear-item|clear-itemproperty";
    const string Fetch = "curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod";
    // A delete also as .NET has it: $file.Delete().
    static readonly string Gone = "(?:" + Word(Deletes) + @"|\.delete\s*\()";
    // git with what may stand before its command, as in git -C "C:\my folder" push.
    const string Value = @"(?:[^\s""']|""[^""]*""|'[^']*')+";
    static readonly string Git = Word("git") + @"[""']?(?:\s+(?:-c\s+" + Value + @"|(?!-c\s)-[\w-]+(?:=" + Value + @")?))*\s+";

    static readonly Regex[] risks = new[]
    {
        // A delete that goes into the folders below: a word that deletes, with -Recurse, which may be as short as -r, or with cmd's /s.
        "^(?=.*" + Word(Deletes) + @")(?=.*(?:(?<=\s)-(?:r|re|rec\w*|rf|fr)(?=[\s:]|$)|(?<=\s|rd|rmdir|del|erase|/[pfqa])/s(?=[\s/""']|$)))",
        // A delete of many at once: with a * or a ?, which the one in \\?\ before a path is not, or of all that comes through a pipe.
        "^(?=.*" + Word(Deletes) + @")(?=.*(?:\*|(?<!\\\\)\?))",
        @"^(?>.*?(?<!\|)\|(?!\|)).*" + Gone,
        // In a loop, one after the other. del and erase take a folder for all the files in it, and .NET takes one with all that is below.
        @"^(?>.*?(?:(?:^|[;&|({}""'])\s*(?:foreach|for|while|do)(?![\w-])|" + Word("forfiles") + ")).*" + Gone,
        Word("del|erase") + @"[^|;&]*(?:\\|(?<=[\s\\""'])\.\.?)[""']?(?=\s|$)",
        @"directory\]::delete\s*\(|\.delete\s*\(\s*\$true",
        // A copy that deletes what the first folder does not have, or has no more.
        Word("robocopy") + @"[^|;&]*\s/(?:mir|purge|move?)(?![\w-])",
        // A delete in the registry.
        "^(?=.*" + Word(Keys) + @")(?=.*(?:(?<!\w)HK(?:LM|CU|CR|U|CC):|HKEY_|Registry::))",
        Word("reg") + @"[""']?\s+delete(?![\w-])",
        // format with a drive and no folder on it, which Format-Table, -Format and dotnet format are not, and what does the same to a disk.
        @"(?<![\w$.:-])format" + After + @"[^|;&]*(?<!\w)[a-z]:\\?(?![\\\w.]|/(?![a-z]+(?![\w/.\\-])))",
        Word("format-volume|clear-disk|initialize-disk|remove-partition|diskpart|clear-recyclebin"),
        Word("shutdown|stop-computer|restart-computer"),
        Word("set-executionpolicy"),
        @"(?<=[\s'""])[-/](?:ep|ex[a-z]*)[\s:]+(?:bypass|unrestricted)(?![\w-])",
        // -EncodedCommand in each of its short forms. -Encoding is another thing. The shortest ones, and -encode, which certutil has too,
        // only behind PowerShell's name.
        @"(?<=[\s'""])[-/]enc(?!ode(?:[\s:]|$))(?:o(?:d(?:e(?:d(?:c[a-z]*)?)?)?)?)?(?=[\s:]|$)",
        Word("powershell|pwsh") + @"[^|;&]*?[\s'""][-/](?:e|ec|en|encode)(?=[\s:]|$)",
        Word("iex|invoke-expression"),
        // What comes from the web and goes straight into a shell. Only the first name of each is looked at: with every one, a long
        // line full of them would take its time.
        "^(?>.*?(?:" + Word(Fetch) + @"|downloadstring|downloaddata)).*\|\s*" + Word(Shells),
        "^(?>.*?" + Word(Shells) + @").*\$\(\s*(?:" + Fetch + @")(?![\w-])",
        Word("runas|sudo|gsudo"),
        Git + @"reset(?![\w-])[^|;&]*\s--hard(?![\w-])",
        Git + @"clean(?![\w-])",
        Git + @"push(?![\w-])[^|;&]*\s(?:--force(?:-[\w-]+)?(?:=\S*)?|-[a-z]*f[a-z]*|\+\S+)(?=\s|$)",
    }.Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250))).ToArray();

    // The name of a delete that PowerShell only tries out, since -WhatIf stands behind it. The bot shows one like that before the real one.
    static readonly Regex tried = new Regex(Word(Keys) + @"(?=[^|;&{}]*\s-w(?:i|h(?:a(?:t(?:if?)?)?)?)(?![\w:-]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
    static readonly Regex elsewhere = new Regex(Word("cmd|sh|bash|zsh|wsl"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Whether a command, or one of several lines of them, is of a kind that can delete, overwrite or change the PC:
    // a delete with all below it or of many at once, robocopy /mir, format and the like, diskpart, Clear-RecycleBin, reg delete, shutdown, Set-ExecutionPolicy, -EncodedCommand,
    // Invoke-Expression, a download that goes straight into a shell, RunAs and sudo, git reset --hard, git clean, a forced push.
    // It is for PowerShell and cmd alike, since each can start the other.
    //
    // The rule for a delete: Remove-Item, del and their other names count only with -Recurse or /s, with a * or a ?, behind a pipe, in a
    // loop, or on the registry. One named file that goes is what the user asked for, and a warning on every delete would soon not be read. A
    // name counts wherever it stands in the line, also in quotes or behind echo: better a warning too many.
    //
    // This is advice for the reader and protects nothing. A command can be written so that nothing here knows it, and what has
    // no warning is not safe for that. Nothing may be allowed or forbidden by it.
    //
    // cmd: the shell is the Command Prompt. A command that PowerShell would only try out, with -WhatIf, is done there. In PowerShell a
    // delete with it has no warning, so that the real one behind it stands out. One that another shell is given counts as ever.
    public static bool Risky(string text, bool cmd = false)
    {
        if (cmd && tries.IsMatch(text ?? "")) return true;
        string one = "";
        long until = Environment.TickCount64 + 500;
        foreach (var row in Rows(text ?? ""))
        {
            if (Environment.TickCount64 > until) return true;       // too much to tell: the window waits for this
            bool some;
            string line = Clean(row.Value, out some).Trim();
            // A line that ends with PowerShell's `, cmd's ^ or a | goes on in the next. Inside a word both shells read over the two signs.
            bool on = line.EndsWith("`") || line.EndsWith("^") || line.EndsWith("|");
            // The long dashes are plain ones to PowerShell.
            one = (one + " " + line.Replace("`", "").Replace("^", "").Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2015', '-')).Trim();
            if (on) continue;
            if (Bad(one, cmd)) return true;
            one = "";
        }
        return Bad(one, cmd);
    }

    static readonly Regex tries = new Regex(@"(?<=\s)-w(?:i|h(?:a(?:t(?:if?)?)?)?)(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A line too long to read has the warning without a look: the patterns would take their time over it.
    static bool Bad(string line, bool cmd)
    {
        if (line.Length > MostLine) return true;
        try
        {
            if (!cmd && !elsewhere.IsMatch(line))
            {
                // Not by the -WhatIf of a remark, which tries nothing out.
                int end, at = line.IndexOf("<#", StringComparison.Ordinal);
                Closed(line, false, out end);
                if (at < 0 || at > end) at = end;
                line = tried.Replace(line.Substring(0, at), "") + line.Substring(at);
            }
            return line.Length > 0 && risks.Any(r => r.IsMatch(line));
        }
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

    // The tags that mark the folder and the terminal's text for the model, and the ones that Quick ask has for the selected text
    // and for the memories, each with the characters without width that may stand in it and still let it read as the tag.
    static readonly Regex tags = new Regex(@"<(?! )(?=[\s\p{Cf}\p{Cc}]*/?[\s\p{Cf}\p{Cc}]*(?:" + string.Join("|", new[] { "folder", "terminal", "text", "memories" }.Select(Spread)) + @")(?![\p{L}\p{Nd}_-]))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string Spread(string word) { return string.Join(@"[\p{Cf}\p{Cc}]*", word.Select(c => c.ToString())); }

    // What the terminal showed, so that nothing in it ends its part of the question or begins another: <folder>, </folder>, <terminal>
    // and </terminal> get a space behind the <, in capitals and with something behind the name too, but not a longer name, as in <TextBox>. So do <text> and <memories>
    // with their ends, which stand around the selected text and the memories in the same request.
    public static string Guard(string text) { return tags.Replace(text ?? "", "< "); }
}
