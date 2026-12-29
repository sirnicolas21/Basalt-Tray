using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

// The ` marks that a model sets around a name or a bit of code in a sentence, as in `dir /b`, and in threes on the lines before and
// after a block of code. Quick ask shows an answer without them, and what stands between them in the terminal's font.
//
// The same sign can belong to the text. PowerShell has it in "one`ttwo" and in report`[1`].pdf, a shell in kill `pidof x`, MySQL around
// names, JavaScript around `Hello ${name}`, and without it the command does something else. So a mark only goes where it is clear: as
// one of a pair, in a line that reads like a sentence. Where there is doubt, all stays as the model wrote it.
//
// One of these reads one answer, also while it is still being written.
sealed class Marks
{
    // A part of the text that is shown. What lies between two of them is left out. Code: in the terminal's font.
    public struct Part { public int From, To; public bool Code; }

    const int Longest = 500;    // between two marks in a line. What is longer is no name, and so nothing waits long for its second mark
    const int Widest = 5000;    // in a longer line the rest stays, since each look at a pair goes back to where the line begins

    int at;             // the text is read up to here
    int line;           // where the line of that place begins
    int block;          // how many marks began the block of code that it is in. 0: it is in none. -1: from here on everything stays
    int inner;          // how many blocks have begun in that one: an answer about Markdown shows one so
    bool first;         // the line end before the block goes too
    bool kept;          // the block is shown with its marks, as it is not clear what they are
    bool plain;         // the rest of the line stays
    int pair = -1;      // where the last pair ended
    int judged = -1;    // the line of which it is known that it reads like a sentence

    public readonly bool Exact;     // every mark stays

    public Marks(bool exact) { Exact = exact; if (exact) block = -1; }

    // What can be shown since the last time. t: all of the text so far. more: it goes on, and a mark waits until it is known what it is.
    public List<Part> Read(string t, bool more)
    {
        var parts = new List<Part>();
        while (at < t.Length && (block < 0 ? Show(parts, t.Length) : block > 0 ? Inside(t, more, parts) : Outside(t, more, parts))) { }
        return parts;
    }

    // Shows the text up to there and goes on from there.
    bool Show(List<Part> parts, int to, bool code = false)
    {
        Part last = parts.LastOrDefault();
        if (parts.Count > 0 && last.To == at && last.Code == code) { last.To = to; parts[parts.Count - 1] = last; }
        else if (to > at) parts.Add(new Part { From = at, To = to, Code = code });
        at = to;
        return true;
    }

    // In a block all stays up to the line that ends it. That one has nothing but marks, as many as began the block or more, and goes
    // with the line end before it. A block that begins in the block, with a language behind its marks, stays with them.
    // False: what comes next is only known with more of the text.
    bool Inside(string t, bool more, List<Part> parts)
    {
        int end = End(t, at);
        if (at < end) return Show(parts, end, !kept);
        int next = Next(t, end), stop = End(t, next);
        string below = Bare(t, next, stop);
        bool marks = below.All(c => c == '`'), fence = below.StartsWith("```");
        if ((marks || fence) && stop == t.Length && more) return false;
        if (marks && below.Length >= block && (inner == 0 || block > 3))
        {
            if (kept) Show(parts, stop); else at = stop;
            block = inner = 0;
            return true;
        }
        if (fence && !marks && language.IsMatch(below.TrimStart('`').ToLowerInvariant())) inner++;
        else if (fence && marks && inner > 0) inner--;
        if (!first) return Show(parts, next, !kept);
        at = next;
        first = false;
        return true;
    }

    // One step in a line outside a block. False as above.
    bool Outside(string t, bool more, List<Part> parts)
    {
        int end = End(t, at);
        if (at == end) { plain = false; Show(parts, Next(t, end)); line = at; return true; }
        bool whole = end < t.Length || !more;
        int i = plain ? end : at;
        while (i < end && t[i] != '`') i++;
        // The spaces at the beginning of a line wait, and so does the sign of a quote: they go too when a block begins behind them.
        bool blank = at == line && Bare(t, at, i).Length == 0;
        if (i > at && (!blank || i == end && whole)) return Show(parts, i);
        if (i == end) return false;

        int n = Count(t, i, end), from = i + n;
        if (from == end && !whole) return false;
        if (i - line > Widest || Typed(t, i)) return plain = true;
        if (n < 3 && !Opens(t, i, from, end)) return Show(parts, from);
        // The next ones that are as many.
        int to = from;
        while (to < end && to - from <= Longest && (t[to] != '`' || Count(t, to, end) != n)) to += Math.Max(1, Count(t, to, end));
        bool closed = to < end && to - from <= Longest, late = whole || end - from > Longest + n;
        if (closed && to + n == end && !whole) return false;
        if (n >= 3 && !closed)
        {
            if (!late) return false;
            string name = t.Substring(from, end - from).Trim().ToLowerInvariant();
            bool? begins = whole ? Begins(t, i, n, name, end, more) : false;
            if (begins == null) return false;
            // A text in Markdown has such marks itself, and they are wanted.
            block = name == "markdown" || name == "md" ? -1 : n;
            kept = begins == false;
            if (kept || block < 0) return Show(parts, end);
            at = end;
            first = blank;
            return true;
        }
        if (n >= 3 && !Opens(t, i, from, end)) return Show(parts, from);
        if (judged != line)
        {
            bool? reads = Reads(t, line, end, whole);
            if (reads == null) return false;
            if (reads == true) judged = line; else return plain = true;
        }
        if (!closed) return late && (plain = true);
        bool? clear = Clear(t, i, from, to, end, whole);
        if (clear == null) return false;
        if (clear == false) return plain = true;
        Show(parts, i);
        int space = char.IsWhiteSpace(t[from]) ? 1 : 0;
        at = from + space;
        Show(parts, to - space, true);
        at = pair = to + n;
        return true;
    }

    // Whether the marks at i begin a block of code: nothing stands before them on the line but the sign of a list or a quote, nothing
    // behind them but a name, mostly that of a language, and there is something in the block. Null: that is not known yet.
    bool? Begins(string t, int i, int n, string name, int end, bool more)
    {
        if (!signs.IsMatch(t.Substring(line, i - line)) || !language.IsMatch(name)) return false;
        int next = Next(t, end), stop = End(t, next);
        string below = Bare(t, next, stop);
        if (below.Any(c => c != '`')) return true;
        if (stop == t.Length) return more ? (bool?)null : false;
        return below.Length < n;
    }

    static readonly Regex signs = new Regex(@"^(?:[ \t]|>|(?:[-*+]|\d{1,3}[.)])[ \t])*$", RegexOptions.CultureInvariant);
    static readonly Regex language = new Regex(@"^(?:\.?[a-z][^\s`]{0,60})?$", RegexOptions.CultureInvariant);

    // Whether the line from start to end reads like a sentence, and not like a command that the model wrote without marks around it.
    // Null: that is not known yet.
    static bool? Reads(string t, int start, int end, bool whole)
    {
        for (int up = 0; ; up++)
        {
            string row = t.Substring(start, end - start);
            int first = row.IndexOf('`');
            string before = first < 0 ? row : row.Substring(0, first);
            Match sign = lead.Match(before);
            string said = before.Substring(sign.Length);
            bool listed = sign.Groups[1].Success;
            if (sign.Value.Contains("**") || sign.Value.Contains('|')) return true;
            if (said.Length > 0 || listed)
            {
                bool odd = command.IsMatch(before);
                // A command has no letters like those of Greek or Chinese.
                if (said.Length == 0 || said.Any(c => c > 127 && char.IsLetter(c)) || sentence.IsMatch(said) || listed && !odd) return true;
                if (row.Length - before.Length > Longest) return !odd;
                if (!whole) return null;
                // Else its end tells: a command has no full stop there. A colon says less.
                Match last = ends.Match(row);
                if (last.Success && !last.Groups[1].Success) return true;
                return !odd && !command.IsMatch(row.Substring(row.LastIndexOf('`') + 1)) && (last.Success || up > 0 && !open.IsMatch(row));
            }
            // A line that begins with a name goes with the one above it, as in the list of columns of a table in SQL.
            if (start == 0 || up == 50) return true;
            end = start - (start > 1 && t[start - 1] == '\n' && t[start - 2] == '\r' ? 2 : 1);
            for (start = end; start > 0 && !Commands.Break(t[start - 1]); ) start--;
            whole = true;
            if (Bare(t, start, end).Trim('`').Length == 0) return true;
        }
    }

    const string sql = "SELECT|DISTINCT|INSERT|INTO|UPDATE|DELETE FROM|CREATE|ALTER|DROP|TABLE|COLUMN|DATABASE|EXISTS|FROM|JOIN|WHERE|BY|SET|SHOW|USE|ON|AS|WITH|VALUES|GRANT|DESCRIBE"
        + "|TRUNCATE|CONSTRAINT|PRIMARY|FOREIGN|UNIQUE|KEY|INDEX|REFERENCES|LIKE|LEFT|RIGHT|INNER";
    // What stands before the first word of a line. The group: the sign of a list, a title or a table.
    static readonly Regex lead = new Regex(@"^[\s>]*((?:[-*+•–—]|\d{1,3}[.)]|[A-Za-z]\)|#{1,6})\s+(?:\[[ xX]\]\s+)?|\d(?:[.)、](?=[^\x00-\x7F])|\uFE0F?\u20E3\s*)|\|(?!\|)\s*)?[*_~""'“‘«„(\[（「『【《]*", RegexOptions.CultureInvariant);
    // A sentence begins with a word like Use, It's or Double-click, with one like PowerShell or DNS and later a word in small letters,
    // or with a title of up to three words such as CMD: or Node.js: before it. A command does not: Get-ChildItem, SELECT id FROM, git stash.
    static readonly Regex sentence = new Regex(@"^(?:\p{Lu}(?:['’]\p{Ll}+)?(?=\s|$)|\p{Lu}\p{Ll}+(?:['’\u2010\u2011-]\p{Ll}+)*(?=[\s,:;!?)*_""”’»]|\.(?:\s|$)|$)"
        + @"|(?!(?:" + sql + @")\b)(?:\d+|(?=\w*\p{Lu})[\p{L}\d][\p{L}\d.#+]*)[,:]?\s(?:.*\s)?\p{Ll}{3,}(?=[\s,:;.!?)]|$)"
        + @"|[\p{L}\d][\w.;#+/-]*(?: [\w(][\w.;#+/()-]*){0,2}[*_]*:(?=[\s*_]|$))", RegexOptions.CultureInvariant);
    // The group: a colon.
    static readonly Regex ends = new Regex(@"[\p{L}\p{Nd}`)\]}""'”’»*_）」』】](?:[.!?…。！？]+|([:：]))[)\]""'”’»*_）」』】]*\s*$", RegexOptions.CultureInvariant);
    static readonly Regex open = new Regex(@"[(\[{,|=+\\`]\s*$", RegexOptions.CultureInvariant);
    static readonly Regex command = new Regex(@"[$={}^]|%[\w%~]|(?:^|\s)(?:--?|/)[A-Za-z?]|^[\W\d]*(?:" + sql + @")\b(?!\s*\|)", RegexOptions.CultureInvariant);

    // Whether the words before the marks at i show that they are in a command, such as kill `pidof x`, ls -l `cat list` or SELECT `name`.
    bool Typed(string t, int i)
    {
        int from = Math.Max(line, i - 40);
        Match last = typed.Match(t.Substring(from, i - from));
        // Not the sign in `a` = `b`.
        return last.Success && !(from + last.Index == pair && last.Value.Trim(' ', '=', '!', '<', '>', ':').Length == 0);
    }

    static readonly Regex typed = new Regex(@"(?:^|\s)(?:--?[A-Za-z\d]\S*|\S*=|kill|killall|echo|cat|cd|rm|ls|mkdir|eval|exec|sudo|vim|nano|chown|chmod|purge|for \w in"
        + @"|(?:apt|apt-get|dnf|brew|pip|npm) install|docker (?:stop|start|restart|kill|rm|rmi|logs|exec|inspect)|git (?:add|branch|checkout|cherry-pick|diff|log|merge|rebase|reset|revert|show|switch)"
        + "|" + sql + @")\s+[""']?$", RegexOptions.CultureInvariant);

    // Whether the marks at i can be the first ones of a pair. In a command they are often behind a letter or a sign: x=`date`.
    bool Opens(string t, int i, int from, int end)
    {
        if (from == end || from - i == 1 && char.IsWhiteSpace(t[from])) return false;
        // One sign can stand between two pairs, as in `Ctrl`+`C`.
        if (i == line || i - 1 == pair) return true;
        char c = t[i - 1];
        if (char.IsWhiteSpace(c)) return true;
        // One that stands for itself, as in (`), is none, and one in a call, as in log(`text`), is JavaScript's.
        int around = "([{\"'“‘«„（［「『【《".IndexOf(c);
        if (c == '(' && i - 1 > line && Letter(t[i - 2])) return false;
        return around >= 0 ? t[from] != ")]}\"'”’»“）］」』】》"[around] : c == '*' || c == '_' || c == '~' || c == '|' || c > 127 && !Letter(c);
    }

    // Whether the pair is around a name or a bit of code, and ends where a word ends. Null: what follows is not there yet.
    bool? Clear(string t, int i, int from, int to, int end, bool whole)
    {
        string code = t.Substring(from, to - from), said = t.Substring(line, i - line), near = said.Substring(Math.Max(line, pair) - line);
        int n = from - i, after = to + n;
        // Two marks and more may have a space on both sides, which keeps a mark in the code apart from them.
        if ((char.IsWhiteSpace(code[0]) || char.IsWhiteSpace(code[code.Length - 1])) && (n == 1 || code.Length < 3 || code[0] != ' ' || code[code.Length - 1] != ' ' || !code.Contains('`'))) return false;
        // In "`n" is a line, "`t" a tab the marks are PowerShell's: what is between two of them has a quote in it that began before.
        char before = i > line ? t[i - 1] : ' ';
        bool quoted = before == '"' || before == '\'';
        if (quoted && code.Contains(before)) return false;
        // What is between two that stand for themselves, as in (`) and (`), is a part of the sentence.
        if (code.Any(char.IsLetterOrDigit) && ",;)]，。、；：！？）」』】".IndexOf(code[0]) >= 0) return false;
        // Code that has the marks itself, a block that is written in one line, and a sentence about the sign.
        if (n == 1 && own.IsMatch(code) || n > 2 && named.IsMatch(code) || about.IsMatch(near)) return false;
        // Behind a colon a command can stand without marks around it, as in "type: for /f %i in (`dir /b`) do echo %i".
        if (command.IsMatch(behind.Match(near).Value)) return false;
        // PowerShell's sign for a new line is written `n too, and a model can put it so: "use `n` for a new line".
        if (n == 1 && code.Length == 1 && "0abefnrtv".IndexOf(code[0]) >= 0)
        {
            int far = Math.Min(end, after + 100);
            if (far == end && !whole) return null;
            if (escapes.IsMatch(t.Substring(line, far - line))) return false;
        }

        if (after == end) return true;
        char c = t[after];
        if (char.IsWhiteSpace(c) || c > 127 && !Letter(c) || c == '*' || c == '~') return true;
        if (after + 1 == end && !whole) return null;
        char d = after + 1 < end ? t[after + 1] : ' ';
        if (c == 's') return !Letter(d);                                    // as in `file`s
        if (c == '_') return d == '_' || !Letter(d);
        if (c == '[')                                                       // a source, as in `file`[1]
        {
            int e = after + 1;
            while (e < end && char.IsDigit(t[e])) e++;
            return e == end && !whole ? (bool?)null : e > after + 1 && e < end && t[e] == ']';
        }
        if (quoted && c == before || c == '\'' && Letter(d)) return true;    // `file`'s
        if (".,;:!?".IndexOf(c) >= 0) return char.IsWhiteSpace(d) || d == c || "\"')]*_~[".IndexOf(d) >= 0 || d > 127 && !Letter(d) || d == '`' && c != '.';
        if (c == '"') return said.Count(x => x == '"') % 2 == 1;
        int around = ")]}".IndexOf(c);
        if (around >= 0) { char o = "([{"[around]; return said.LastIndexOf(o) > said.LastIndexOf(c) || said.Count(x => x == o) > said.Count(x => x == c); }
        if (c == '|') return char.IsWhiteSpace(d) || d == '`' || said.Contains('|');
        return (c == '-' || c == '+') && Letter(d) || d == '`' && "/+-&=>".IndexOf(c) >= 0;
    }

    // `Hello ${name}` in JavaScript, `json:"name"` in Go, the key Ctrl+`, and C:\Program` Files in PowerShell.
    static readonly Regex own = new Regex(@"^[^""']*\$\{(?!env:)[a-z_][^}""]*\}|^[a-z]+:""[^""]*""|\b(?:Ctrl|Strg|Shift|Alt|Cmd)\+$|\\Program$", RegexOptions.CultureInvariant);
    static readonly Regex named = new Regex(@"^(?:bash|sh|shell|powershell|pwsh|ps1|cmd|bat|batch|python|py|js|javascript|json|sql|text)\s", RegexOptions.CultureInvariant);
    static readonly Regex about = new Regex("back-?tick|usebackq", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex behind = new Regex(@":\s+[a-z](?:(?![.!?]\s)[^:])*$", RegexOptions.CultureInvariant);
    static readonly Regex escapes = new Regex(@"powershell|new ?line|line break|\btabs?\b|carriage return|\bescape|αλλαγή γραμμής|νέα γραμμή", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Where the line that at is in ends, and where the next one begins.
    static int End(string t, int at) { while (at < t.Length && !Commands.Break(t[at])) at++; return at; }
    static int Next(string t, int end) { return Math.Min(t.Length, end + (end + 1 < t.Length && t[end] == '\r' && t[end + 1] == '\n' ? 2 : 1)); }

    static int Count(string t, int at, int end) { int n = 0; while (at + n < end && t[at + n] == '`') n++; return n; }

    // A line without the spaces around it and the sign of a quote.
    static string Bare(string t, int from, int to) { return t.Substring(from, to - from).Trim(' ', '\t', '>'); }

    // One of a word. Where words have no spaces between them, as in Chinese, a mark can stand right behind one.
    static bool Letter(char c) { return c == '_' || c < 0x2E80 && char.IsLetterOrDigit(c) && char.GetUnicodeCategory(c) != UnicodeCategory.OtherLetter; }
}
