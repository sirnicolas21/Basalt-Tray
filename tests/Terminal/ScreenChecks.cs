using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Reflection; using System.Runtime.CompilerServices; using System.Text; using System.Threading;
// The terminal's screen: what TermScreen makes of the bytes that a console gave. No shell runs here. The bytes are the recorded streams,
// whose list is in Terminal.cs, and pieces that are written here by hand.
static class ScreenChecks
{
    const string N = "00112233445566778899aabbccddeeff";        // the nonce of the recorded streams, and of the marks that are made here
    const string St = "\e\\";
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static bool Begins(this string s, string with) { return s.StartsWith(with, StringComparison.Ordinal); }
    static bool Ends(this string s, string with) { return s.EndsWith(with, StringComparison.Ordinal); }
    static long Room() { return GC.GetTotalMemory(true); }
    // In a method of its own, so that nothing of the megabyte is still held when it is back.
    [MethodImpl(MethodImplOptions.NoInlining)] static TermScreen Long(string head, char one, int times) { return Fed(head + new string(one, times)); }
    static TermScreen New(int columns = 80, int rows = 24) { return new TermScreen(columns, rows) { Nonce = N }; }
    static void Feed(TermScreen s, string text) { byte[] b = Encoding.UTF8.GetBytes(text); s.Feed(b, b.Length); }
    static TermScreen Fed(string text, int columns = 80, int rows = 24) { TermScreen s = New(columns, rows); Feed(s, text); return s; }
    static byte[] Recorded(string name) { return File.ReadAllBytes(T.P(T.Streams, name + ".bin")); }
    static byte[] Part(byte[] b, int from, int length) { var p = new byte[length]; Array.Copy(b, from, p, 0, length); return p; }
    // Where a text begins in the bytes, and where its n-th one ends.
    static int Find(byte[] b, string text, int from = 0)
    {
        byte[] t = Encoding.UTF8.GetBytes(text);
        for (int i = from; i <= b.Length - t.Length; i++) { int k = 0; while (k < t.Length && b[i + k] == t[k]) k++; if (k == t.Length) return i; }
        return -1;
    }
    static int After(byte[] b, string text, int nth = 1)
    {
        int at = -1;
        for (int i = 0; i < nth; i++) { at = Find(b, text, at + 1); if (at < 0) throw new InvalidOperationException("The stream has no " + T.Show(text) + " number " + nth); }
        return at + Encoding.UTF8.GetByteCount(text);
    }

    // A row of the screen as text, counted from its top: -1 is the last line that left it.
    static string Row(TermScreen s, long row) { return s.Text(s.Top + row, 0, s.Top + row, int.MaxValue); }
    static string Rows(TermScreen s, int rows) { return string.Join("|", Enumerable.Range(0, rows).Select(r => Row(s, r))); }
    static string Whole(TermScreen s) { return s.Text(s.Top - s.Kept, 0, s.Top + s.Rows - 1, int.MaxValue); }
    static TermCell Cell(TermScreen s, long row, int column) { var c = new TermCell[s.Columns]; s.Read(s.Top + row, c); return c[column]; }
    static string At(TermScreen s) { return s.CursorX + "," + s.CursorY; }
    static int Count(TermScreen s, Func<TermCell, bool> which)
    {
        var c = new TermCell[s.Columns]; int n = 0;
        for (long l = s.Top - s.Kept; l < s.Top + s.Rows; l++) { s.Read(l, c); n += c.Count(which); }
        return n;
    }
    // What the marks made of it, and all that a screen says, as one text: two screens that got the same say the same.
    static string State(TermScreen s)
    {
        TermBlock k = s.Block();
        return "folder " + s.Folder + " failed " + s.Failed + (s.AtPrompt ? " prompt" : "") + (s.Empty ? " empty" : "") + (s.Running ? " running" : "") + (k == null ? " no block" : " block " + k.Command + "/" + k.Lines + "/" + k.Failed + "/" + k.Text);
    }
    static string Picture(TermScreen s)
    {
        lock (s.Lock)
        {
            var b = new StringBuilder(State(s) + " " + s.Columns + "x" + s.Rows + " at " + At(s) + (s.CursorShown ? " shown" : "") + " top " + s.Top + " kept " + s.Kept + (s.Alternate ? " other" : "") + (s.AppKeys ? " keys" : "") + (s.Bracketed ? " bracketed" : "") + "\n" + Whole(s));
            var c = new TermCell[s.Columns];
            for (long l = s.Top - s.Kept; l < s.Top + s.Rows; l++)
            {
                s.Read(l, c); b.Append('\n').Append(l).Append(':');
                for (int i = 0; i < c.Length; i++) if (c[i].Rune != 0 || c[i].Fore != 0 || c[i].Back != 0 || c[i].Look != 0) b.Append(' ').Append(i).Append('.').Append(c[i].Rune.ToString("x")).Append('.').Append(c[i].Fore).Append('.').Append(c[i].Back).Append('.').Append(c[i].Look);
            }
            return b.ToString();
        }
    }
    // Where two pictures part, for the one who reads a failure.
    static string Parting(string a, string b) { int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; return a == b ? "" : "from " + i + ": " + a.Substring(i, Math.Min(80, a.Length - i)) + " / " + b.Substring(i, Math.Min(80, b.Length - i)); }
    // What is wrong with a screen whatever it was fed, or nothing.
    static string Wrong(TermScreen s)
    {
        lock (s.Lock)
        {
            if (s.Columns < 20 || s.Columns > 300 || s.Rows < 5 || s.Rows > 120) return "size " + s.Columns + "x" + s.Rows;
            if (s.CursorX < 0 || s.CursorX >= s.Columns || s.CursorY < 0 || s.CursorY >= s.Rows) return "cursor " + At(s);
            if (s.Kept < 0 || s.Kept > TermScreen.Most || s.Top < s.Kept) return "kept " + s.Kept + " of " + s.Top;
            var c = new TermCell[s.Columns];
            for (long l = s.Top - s.Kept; l < s.Top + s.Rows; l++)
            {
                if (s.Read(l, c) > s.Columns) return "line " + l + " is too long";
                for (int i = 0; i < c.Length; i++)
                {
                    bool wide = (c[i].Look & TermScreen.Wide) != 0, tail = (c[i].Look & TermScreen.Tail) != 0;
                    if (wide && (i + 1 >= c.Length || (c[i + 1].Look & TermScreen.Tail) == 0) || tail && (i == 0 || (c[i - 1].Look & TermScreen.Wide) == 0) || wide && tail) return "half a character in line " + l + " at " + i;
                    if (c[i].Rune < 0 || c[i].Rune > 0x10FFFF || c[i].Rune >= 0xD800 && c[i].Rune <= 0xDFFF || c[i].Rune > 0 && c[i].Rune < 32) return "no character in line " + l + " at " + i + ": " + c[i].Rune;
                }
            }
            if (s.Read(s.Top - s.Kept - 1, c) != 0 || s.Read(s.Top + s.Rows, c) != 0) return "a line that is not there";
            Whole(s); s.Last(60); State(s);
            return "";
        }
    }

    // A recorded stream through a screen of the size it was recorded in, in pieces of so many bytes. Where the console says that it got a new size,
    // the screen was given it just before.
    static TermScreen Played(string name, Func<int> piece = null)
    {
        byte[] b = Recorded(name); TermScreen s = New(120, 30); int sized = Find(b, "\e[8;30;100t");
        for (int i = 0; i < b.Length; )
        {
            if (i == sized) s.Resize(100, 30);
            int n = Math.Min(piece == null ? b.Length : piece(), (i < sized ? sized : b.Length) - i);
            s.Feed(Part(b, i, n), n); i += n;
        }
        return s;
    }

    // The marks as the shells write them around their prompt.
    static string Ended(string result) { return "\e]133;D;" + result + ";" + N + St; }
    static string Prompt(string result, string folder, string text = "P> ") { return Ended(result) + "\e]9;9;" + folder + St + "\e]133;A;" + N + St + text + "\e]133;B;" + N + St; }

    // Bytes that mean nothing, the same at every run. Much of it is what sequences are made of, and whole ones are among it.
    static byte[] Noise(int seed, int length)
    {
        var r = new Random(seed); var b = new MemoryStream();
        string often = "\e\e\e\e[[[]];;;??0123456789 !\"#$'()<=>@ABCDEFGHJKLMPSTXZ\\^_`cdfhlmnqrsu78\a\b\t\n\n\r\r\x18\x1a\x7f";
        string[] whole = { "\e[?1049h", "\e[?1049l", "\e[2;10r", "\e[r", "\e[3L", "\e[2M", "\e[5@", "\e[4P", "\e[2S", "\e[T", "\e[?7l", "\e[?7h", "\eM", "\eD", "\eE", "\e7", "\e8", "\ec", "\e(0", "\e(B", "\e[H", "\e[2J", "\e[K", "\e[1;31;48;5;200m", "\e[m",
            "\u65e5\u672c\u8a9e", "e\u0301", "\U0001F600", "\u0393\u03b5\u03b9\u03ac", "\r\n", "\r\n", "\r\n", Prompt("1", @"C:\folder"), Ended("0"), "\e]0;title\a" };
        while (b.Length < length)
        {
            int k = r.Next(20);
            if (k < 8) b.WriteByte((byte)often[r.Next(often.Length)]);
            else if (k < 14) b.WriteByte((byte)r.Next(32, 127));
            else if (k < 17) b.WriteByte((byte)r.Next(256));
            else { byte[] w = Encoding.UTF8.GetBytes(whole[r.Next(whole.Length)]); b.Write(w, 0, w.Length); }
        }
        return b.ToArray();
    }

    // The types that the screen is made of, takes and gives.
    static IEnumerable<Type> Made(IEnumerable<Type> own)
    {
        foreach (Type t in own)
        {
            if (t.BaseType != null) yield return t.BaseType;
            foreach (Type i in t.GetInterfaces()) yield return i;
            foreach (FieldInfo f in t.GetFields(Any)) yield return f.FieldType;
            foreach (MethodBase m in t.GetMethods(Any).Cast<MethodBase>().Concat(t.GetConstructors(Any)))
            {
                foreach (ParameterInfo p in m.GetParameters()) yield return p.ParameterType;
                if (m is MethodInfo gives) yield return gives.ReturnType;
            }
        }
    }

    // What stands below the prompt, how many prompts there were, and what a command that runs has shown.
    // Which command was the last one, for a screen that is told what goes to the shell.
    static void Sent()
    {
        string cls = "\e[2J\e[?25l\e[H" + string.Concat(Enumerable.Repeat("\e[K\r\n", 23)) + "\e[K"; TermScreen s;
        // Types a line, as the shell shows it, and presses Enter. And the prompt of cmd.
        Action<TermScreen, string, string> types = (to, line, shows) => { foreach (char c in line) { to.Sent(c.ToString()); Feed(to, c.ToString()); } to.Sent("\r"); Feed(to, "\r\n" + shows); };
        string cmd = Prompt("", @"C:\f"), ps = Prompt("0", @"C:\f"), bad = Prompt("1", @"C:\f"), idle = Prompt("-", @"C:\f"); Func<TermScreen, string> of = x => { var b = x.Block(); return b == null ? "none" : b.Command + ": " + b.Text.Replace("\r\n", "|") + (b.Failed == null ? "" : b.Failed == true ? " (failed)" : " (ok)"); }, on = x => { var b = x.Going(); return b == null ? "none" : b.Command + ": " + b.Text.Replace("\r\n", "|"); };

        // ---- cmd shows its prompt before each command of a loop or of a batch file ----
        s = Fed(cmd); types(s, "ver", "1.0\r\n" + cmd); types(s, "for %i in (1 2) do echo row %i", "\r\n" + cmd + "echo row 1 \r\nrow 1\r\n"); string first = on(s) + " / " + of(s); Feed(s, "\r\n" + cmd + "echo row 2 \r\nrow 2\r\n"); string second = on(s); Feed(s, "\r\n" + cmd); string whole = "for %i in (1 2) do echo row %i: P> for %i in (1 2) do echo row %i||P> echo row 1|row 1";
        T.Check("a loop of cmd, which shows its prompt for each round, is one command with all that it showed, while it runs and when it has ended", first.Begins(whole + " / ") && second == whole + "||P> echo row 2|row 2" && of(s) == second && s.AtPrompt && !s.Running, first + " // " + second + " // " + of(s));
        types(s, "dir", "x\r\n" + cmd); string then = of(s); s.Sent("ty"); Feed(s, "ty"); s.Sent("\x03"); Feed(s, "^C\r\n" + cmd); string half = of(s); s.Sent("\r"); Feed(s, "\r\n" + cmd); string enter = of(s); s.Sent("\x03"); Feed(s, "^C\r\n" + cmd);
        T.Check("        the next command is another one. A line that was dropped with Ctrl+C is none, and an Enter alone is none", then == "dir: P> dir|x" && half == then && enter == then && of(s) == then, then + " // " + half + " // " + enter + " // " + of(s));
        s = Fed(cmd); types(s, "ping", "reply\r\n"); s.Sent("dir\r"); Feed(s, "reply\r\n" + cmd + "dir\r\nx\r\n" + cmd); then = of(s); s.Sent("cd ..\rfor %i in (1 2) do (\recho %i\r)\r"); Feed(s, "cd ..\r\n" + cmd + "for %i in (1 2) do (\r\nMore? echo %i\r\nMore? )\r\n\r\n" + cmd + "(echo 1 )\r\n1\r\n\r\n" + cmd + "(echo 2 )\r\n2\r\n\r\n" + cmd);
        T.Check("        one that was typed while another ran, and each line of a paste, is a command of its own", then == "dir: P> dir|x" && of(s) == "for %i in (1 2) do (: P> for %i in (1 2) do (|More? echo %i|More? )||P> (echo 1 )|1||P> (echo 2 )|2", then + " // " + of(s));
        s = Fed(cmd); types(s, "build.bat", "\r\n" + cmd + "pause\r\nPress any key"); s.Sent("\r"); Feed(s, "\r\n\r\n" + cmd + "echo done\r\ndone\r\n"); s.Resize(70, 20); Feed(s, "\r\n" + cmd);
        TermScreen b = Fed(cmd); b.Sent("a.bat\r"); Feed(b, "a.bat\r\n\r\n"); b.Sent("pause now\r"); Feed(b, cmd + "pause\r\nPress any key"); T.Check("        one that shows how a line begins that was typed ahead runs on", b.Running && !b.AtPrompt && on(b).StartsWith("a.bat: "), b.Running + " " + on(b));
        T.Check("        a batch file too, with an Enter that a program in it asked for, and with a new size meanwhile", of(s) == "build.bat: P> build.bat||P> pause|Press any key||P> echo done|done", of(s));

        // ---- a long line at the bottom of the screen, where the console sends a new line for the row that it goes on in ----
        Action<TermScreen> wraps = to => { to.Sent("echo " + new string('a', 80)); Feed(to, "echo " + new string('a', 72) + "\r\n\e[23;80H" + new string('a', 9)); };
        s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 30)) + ps); wraps(s); s.Resize(90, 24); bool idles = !s.Running && s.Lost; s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 30)) + ps); wraps(s); idles &= !s.Running && s.AtPrompt; s.Sent("\r"); Feed(s, "\r\n" + string.Concat(Enumerable.Repeat("y\r\n", 6000))); string wrapped = s.Going().Command; Feed(s, bad); var full = s.Block();
        T.Check("a long line that goes on in the next row at the bottom is not entered by that, and it is known whole when all that it began with has gone", idles && wrapped == "echo " + new string('a', 80) && full != null && full.Command == wrapped && full.Failed == true && full.Text.StartsWith("P> " + wrapped + "\r\n[… ") && full.Text.EndsWith("\r\ny"), idles + " " + wrapped + " " + (full == null ? "none" : full.Command));
        s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 30)) + ps); s.Sent("echo " + new string('a', 80) + "\r"); Feed(s, "echo " + new string('a', 72) + "\r\n\e[23;80H" + new string('a', 9) + "\r\ny\r\n"); T.Check("        also when it was entered before the console had shown it", s.Going().Command == wrapped && s.Running, s.Going().Command);
        foreach (string p in new[] { ps, cmd })
        {
            // PowerShell writes a line anew with each key, and now and then with a new line of its own in it.
            string begin = "echo " + new string('c', 72), rest = " -d e"; s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 30)) + p); types(s, "one", "1\r\n" + p); s.Sent(begin + rest); Feed(s, begin + "\e[m\r\n" + rest + "\e[K"); bool still = !s.Running && s.AtPrompt && !s.Empty && of(s).StartsWith("one: "); s.Sent("\r"); Feed(s, "\r\nc\r\n"); string all1 = on(s); Feed(s, p); string ran1 = of(s);
            s.Sent(begin + rest + "\r"); Feed(s, begin + "\e[m\r\n" + rest + "\e[K\e[m\r\nc\r\n"); string all2 = on(s); Feed(s, p); s.Sent("sleep\r"); s.Sent(begin + rest + "\r"); Feed(s, "sleep\r\n" + p + begin + "\e[m\r\n" + rest + "\e[K\e[m\r\nc\r\n"); string all3 = on(s);
            T.Check("        nor by one that comes in the middle of it, typed, entered at once, or typed ahead", still && all1.StartsWith(begin + rest + ": ") && ran1.StartsWith(begin + rest + ": ") && all2 == all1 && all3 == all1, still + " " + all1 + " // " + ran1 + " // " + all2 + " // " + all3);
            Feed(s, p); s.Sent("\x02"); Feed(s, begin + "\r\n\e[23;80Hc" + rest); bool fetched = !s.Running && s.AtPrompt && !s.Empty; s.Sent("\r"); Feed(s, "\r\nc\r\n");
            T.Check("        nor is one that a key fetched, as arrow up does", fetched && on(s) == all1, fetched + " " + on(s));
            s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 30)) + p); types(s, "one", "1\r\n" + p); string words = "echo " + new string('b', 71); s.Sent(words + " c"); Feed(s, words + " \r\n\e[23;80H c"); bool typing = !s.Running && s.Going() == null && of(s).StartsWith("one: "); s.Sent("\r"); Feed(s, "\r\nc\r\n"); string goes = on(s); Feed(s, p);
            T.Check("        nor is a line that has a blank at that place, and the command before is not taken for it", typing && goes.StartsWith(words + " c: ") && s.Block().Command == words + " c" && s.Block().Text.EndsWith("\r\nc"), typing + " " + goes + " // " + of(s));
            // Several blanks there, and then a new size while it runs.
            words = "echo " + new string('d', 70); Action again = () => { s.Sent(words + "    e\r"); Feed(s, words + "  \r\n\e[23;80H   e\r\ne\r\n"); }; again(); Feed(s, p); string done = s.Block().Command; again(); goes = s.Going().Command; s.Resize(60, 23); Feed(s, "\e[HP> " + words + "    e\e[K\r\ne\e[K\r\n\e[J"); string later = s.Going() == null ? "none" : s.Going().Command + "/" + s.Going().Text;
            T.Check("        and several blanks there stay as many, also after a new size", goes == words + "    e" && done == goes && later == goes + "/P> " + goes + "\r\ne", goes + " // " + done + " // " + later);
        }

        // ---- PowerShell shows it once more after Ctrl+C and after Ctrl+L, and says that nothing ran ----
        s = Fed(ps); types(s, "ping -t", "reply\r\n"); s.Sent("\x03"); Feed(s, "^C\r\n" + bad); then = of(s); s.Sent("\x03"); Feed(s, "^C\r\n" + idle); half = of(s); s.Sent("ty"); Feed(s, "ty"); s.Sent("\x03"); Feed(s, "^C\r\n" + idle); string open = of(s); s.Sent("if (1) {\r"); Feed(s, "if (1) {\r\n>> "); s.Sent("\x03"); Feed(s, "^C\r\n" + idle);
        T.Check("in PowerShell a Ctrl+C at the prompt is no command either, also behind an input of several lines, and how the last one went stays as it was", then == "ping -t: P> ping -t|reply|^C (failed)" && half == then && open == then && of(s) == then && s.Failed == true, then + " // " + half + " // " + of(s) + " " + s.Failed);
        s.Sent("\x02"); Feed(s, "build\r\nerror\r\n" + bad); string keyed = of(s); s.Sent("hal\x07"); Feed(s, "hal\r" + idle + "hal"); half = of(s) + " " + s.Empty; s.Resize(70, 20); Feed(s, "\e[H\e[2J\e[HP> hal\r\n"); s.Sent("\x02"); Feed(s, "\rP> other\r\n" + ps);
        T.Check("        a line that a key of the user's own enters is one, a key that has the prompt written again changes nothing, and after a new size such a line is not taken for the one before", keyed == "build: P> build|error (failed)" && half == keyed + " False" && of(s) == "none" && s.Failed == false, keyed + " // " + half + " // " + of(s) + " " + s.Failed); s = Fed(ps);
        types(s, "$x = Read-Host", ""); s.Sent("abc\r"); Feed(s, "abc\r\n" + ps); then = of(s); s.Sent("ty"); Feed(s, "ty"); s.Sent("\x03"); Feed(s, "^C\r\n" + idle); half = of(s); s.Sent("dir\t\r"); s.Sent("cd \x1b[D\r"); Feed(s, "dir\r\nx\r\n" + ps + "cd ..\r\n" + ps);
        T.Check("        what a program asked for is no command, one that was typed ahead with other keys than letters is", then == "$x = Read-Host: P> $x = Read-Host|abc (ok)" && half == then && of(s) == "cd ..: P> cd .. (ok)", then + " // " + half + " // " + of(s));
        // The bytes are those of PowerShell 5.1: it marks the prompt where the old one stood, and goes to the top after that.
        s = Fed(ps); types(s, "one", "1\r\n" + ps); s.Sent("ec"); Feed(s, "ec"); s.Sent("\f"); Feed(s, cls + "\e[5;5H\e[?25h\e[?25l" + Ended("-") + "\e]9;9;C:\\f" + St + "\e]133;A;" + N + St + "\e[HP> \e]133;B;" + N + St + "ec\e[?25h"); string cleared = of(s) + " " + s.Failed; types(s, "ho", "error\r\n" + bad);
        T.Check("        after Ctrl+L nothing is given of what was cleared, and the next command counts from its prompt on, at the top", cleared == "none " && of(s) == "echo: P> echo|error (failed)", cleared + " // " + of(s));
        s = Fed(ps); types(s, "work", "1\r\n2\r\n" + cls + "\e[H3\r\n"); string going = on(s); Feed(s, "4\r\n" + ps); T.Check("        of a program that clears the screen, what came since counts, behind the command", going == "work: P> work|3" && of(s) == "work: P> work|3|4 (ok)", going + " // " + of(s));

        // ---- a new size ----
        Func<string, string> two = how => Ended(how) + "\e]9;9;C:\\f" + St + "\e]133;A;" + N + St + "[main]\r\nP> \e]133;B;" + N + St;
        s = Fed(two("0")); types(s, "one", "1\r\n" + two("1")); s.Resize(70, 20); s.Resize(90, 22); Feed(s, "\e[H[main]\e[K\r\nP> one\e[K\r\n1\e[K\r\n[main]\e[K\r\nP> \e[K\e[J\e[5;4H"); then = of(s); s.Sent("\r"); Feed(s, "\r\n" + two("-")); enter = of(s); s.Resize(80, 24); types(s, "two", "2\r\n" + two("0"));
        T.Check("after a new size the last command stays, and the first one that is entered then is known by the prompt that it stands behind, here one of two lines", then == "one: [main]|P> one|1 (failed)" .Replace(" (failed)", " (failed)") && enter == then && of(s) == "two: [main]|P> two|2 (ok)", then + " // " + enter + " // " + of(s));
        s = Fed(two("0") + "x"); s.Sent("\b"); Feed(s, "\b \b"); types(s, "ping 日本", "a\r\n"); s.Resize(70, 20); Feed(s, "\e[H\e[2J\e[H[main]\r\nP> ping 日本\r\na\r\nb\r\n"); going = on(s); Feed(s, "P> ping\r\nc\r\n" + two("0"));
        T.Check("        a command that ran then is found again by its line, also when the screen is cleared for the new one", going == "ping 日本: [main]|P> ping 日本|a|b" && of(s) == "ping 日本: [main]|P> ping 日本|a|b|P> ping|c (ok)", going + " // " + of(s));
        s = Fed(ps); types(s, "less x", "\e[?1049hpage"); going = on(s); Feed(s, "\e[?1049l\e[2J\e[HP> less x\r\n" + ps); T.Check("        and so is a program that drew on the other screen", going == "none" && of(s) == "less x: P> less x (ok)", going + " // " + of(s));

        s = Fed(ps); s.Resize(70, 20); bool early = s.Empty; Feed(s, "\e[HP> \e[K\e[J\e[1;4H"); bool stands = s.Empty; Feed(s, "dir"); bool typed = s.Empty; Feed(s, "\b\b\b\e[K"); bool undone = s.Empty; Feed(s, "\e[1;9H"); bool further = s.Empty; Feed(s, "\e[1;2H"); bool inside = s.Empty; Feed(s, "\e[1;4H\e7\r\nx\e8"); bool below = s.Empty; Feed(s, "\e7\r\n\e[K\e8\e[1;1HQ\e[1;4H"); bool others = s.Empty;
        T.Check("        a line that reads as the prompt did, with nothing more, is that prompt with nothing typed", !early && stands && !typed && undone && further && !inside && !below && !others && s.Lost && !s.Running, string.Join(" ", early, stands, typed, undone, further, inside, below, others));

        // ---- a second run of the same command, and the first one still stands above it ----
        // The console writes its screen once more, with its lines laid out for the new width.
        Func<int, int, string[], string> anew = (columns, rows, lines) =>
        {
            string[] laid = lines.SelectMany(l => l.Length == 0 ? new[] { "" } : Enumerable.Range(0, (l.Length + columns - 1) / columns).Select(i => l.Substring(i * columns, Math.Min(columns, l.Length - i * columns)))).TakeLast(rows).ToArray();
            return "\e[?25l\e[8;" + rows + ";" + columns + "t\e[H" + string.Concat(laid.Select((l, i) => l + (l.Length == columns ? "" : "\e[K" + (i < laid.Length - 1 ? "\r\n" : "")))) + string.Concat(Enumerable.Repeat("\r\n\e[K", rows - laid.Length)) + "\e[" + laid.Length + ";" + (laid.Last().Length + 1) + "H\e[?25h";
        };
        string head = new string('h', 70);
        foreach (string p in new[] { ps, cmd })
        {
            string how = p == ps ? " (ok)" : ""; string[] five = Enumerable.Range(1, 5).Select(i => i + " " + new string('x', 48)).ToArray();
            Func<TermScreen> twice = () => { TermScreen t = Fed(p, 60, 10); types(t, "build", "an old error\r\n" + p); types(t, "echo secret", "secret\r\n" + p); types(t, "other", string.Concat(Enumerable.Range(0, 8).Select(i => "o" + i + "\r\n")) + p); types(t, "build", string.Join("\r\n", five) + "\r\n"); return t; };
            s = twice(); string newer = on(s); s.Resize(52, 10); Feed(s, anew(52, 10, five.Prepend("P> build").Prepend("o7").Append("").ToArray())); string stays = on(s); Feed(s, p); string stayed = of(s), gone = "";
            foreach (int asks in new[] { 0, 1 }) { s = twice(); s.Resize(30, 10); if (asks == 1) on(s); Feed(s, anew(30, 10, five.Append("").ToArray())); gone += on(s) + " "; s.Resize(28, 8); s.Resize(26, 8); if (asks == 1) on(s); Feed(s, anew(26, 8, five.Append("").ToArray())); gone += on(s) + " "; Feed(s, "more\r\n" + p); gone += of(s) + " "; }
            T.Check("a command that ran before too: with a new size nothing of the older run is given, also when the line of the newer one is pushed off the top", newer == "build: P> build|" + string.Join("|", five) && stays == newer && stayed == newer + how && gone == string.Concat(Enumerable.Repeat("none ", 6)), stays + " // " + stayed + " // " + gone);

            // Both are on the screen after the first size, and nobody asks. The second one leaves the older line above the screen and pushes the newer one off.
            s = Fed(p, 60, 10); types(s, "build", "an old error\r\n" + p); types(s, "build", string.Join("\r\n", five) + "\r\n"); s.Resize(52, 10); Feed(s, anew(52, 10, five.Prepend("P> build").Prepend("an old error").Prepend("P> build").Append("").ToArray()));
            s.Resize(30, 8); Feed(s, anew(30, 8, five.Append("").ToArray())); gone = on(s); Feed(s, "more\r\n" + p); gone += " " + of(s);
            T.Check("        also with two sizes, of which only the second one pushes it off", gone == "none none", gone);

            string held = "", then1 = "";
            foreach (string shows in new[] { "\e[2J\e[Hone\r\ntwo\r\n", string.Concat(Enumerable.Range(0, 5600).Select(i => i + "\r\n")) })
            {
                s = Fed(p); types(s, "b.bat", shows + p); string done = of(s); s.Sent("\e[A"); Feed(s, "b.bat"); bool same = of(s) == done; Feed(s, "\b\b\b\b\b\e[K"); same &= of(s) == done; Feed(s, "x"); same &= of(s) == done;
                held += same + " "; then1 += done.Substring(0, Math.Min(20, done.Length)) + " ";
            }
            T.Check("        one whose line is gone, by a cleared screen or as too much came, keeps what it showed when the same command is typed again", held == "True True " && then1.Begins("b.bat: P> b.bat|"), held + then1);

            // At 60 columns the prompt's first line takes two rows, at 90 it takes one.
            string tall = p.Replace("P> ", head + "\r\nP> "), all = "next: " + head + "|P> next|n"; Func<TermScreen> atHead = () => { TermScreen t = Fed(tall, 60, 14); types(t, "echo secret", "secret\r\n" + tall); return t; };
            s = atHead(); s.Resize(90, 14); Feed(s, anew(90, 14, new[] { head, "P> echo secret", "secret", head, "P> " })); types(s, "next", "n\r\n"); string next = on(s); Feed(s, tall); next += " " + of(s);
            s = atHead(); types(s, "next", "n\r\n"); s.Resize(90, 14); Feed(s, anew(90, 14, new[] { head, "P> echo secret", "secret", head, "P> next", "n", "" })); next += " " + on(s); Feed(s, tall); next += " " + of(s);
            T.Check("        a prompt of two lines, of which the first takes fewer rows in the new width, brings no row of the command before", next == all + " " + all + how + " " + all + " " + all + how, next.Replace(head, "HEAD"));
        }
        s = Fed(ps, 40, 10); types(s, "echo secret", string.Concat(Enumerable.Range(0, 30).Select(i => "secret " + i + "\r\n")) + ps); s.Sent("\x0c"); Feed(s, "\e[2J\e[H" + ps); string lastly = s.Last(60) + "/" + of(s); s = Fed(string.Concat(Enumerable.Range(0, 30).Select(i => "secret " + i + "\r\n")) + "\e[H\e[Jhere", 40, 10); lastly += "/" + s.Last(60); int kept = s.Kept; s = Fed("a\r\nb\e[2;1H\e[Jc", 40, 10); lastly += "/" + s.Last(60).Replace("\r\n", "|");
        T.Check("after the screen was cleared nothing from before that is given as the last lines, though the lines above can still be scrolled to", lastly == "P>/none/here/a|c" && kept > 0, lastly + " " + kept);

        s = Fed(string.Concat(Enumerable.Range(0, 30).Select(i => "row " + i + "\r\n")) + "\e[5;1H\e[Jnew", 40, 10); lastly = s.Last(60);
        T.Check("        but one that is cleared from a lower row on keeps what is above that", lastly.Begins("row 0\r\n") && lastly.Ends("\r\nrow 24\r\nnew"), T.Show(lastly));

        // ---- more than is kept ----
        s = Fed(ps); types(s, "big", string.Concat(Enumerable.Range(0, 6000).Select(n => n + "\r\n"))); var b1 = s.Going(); Feed(s, bad); var b2 = s.Block();
        T.Check("of a command that showed more than is kept, the rest is given behind its own line, and how it went is known", b1 != null && b1.Command == "big" && b1.Text.Begins("P> big\r\n[… ") && b1.Text.Ends("\r\n5999") && b2.Text == b1.Text && b2.Failed == true && b2.Lines > 5000, b1 == null ? "none" : T.Show(b1.Text.Substring(0, 80)));
    }

    static void Prompts()
    {
        TermScreen s = Fed(Prompt("0", @"C:\f")); bool clear = s.Empty; Feed(s, "\e7\r\nbck-i-search: _\e8"); bool search = s.Empty; Feed(s, "\e7\r\n\e[K\e8"); bool cleared = s.Empty; Feed(s, "\e7\e[7;1Hold\e8"); bool below = s.Empty;
        T.Check("a prompt with something below it is not empty, as while PowerShell searches its history there. Once that is gone, it is again", clear && !search && cleared && !below && s.AtPrompt && !s.Running, clear + " " + search + " " + cleared + " " + below);
        s = New(); long none = s.Prompts; Feed(s, Prompt("0", @"C:\f")); long one = s.Prompts; Feed(s, "dir\r\nx\r\n" + Prompt("0", @"C:\f")); long two = s.Prompts; Feed(s, Prompt("0", @"C:\f").Replace(N, "00000000000000000000000000000000") + "\e]133;B\a\e]133;B;\a"); long forged = s.Prompts;
        T.Check("the prompts with their marks are counted, and none that a program only printed", none == 0 && one == 1 && two == 2 && forged == 2, none + " " + one + " " + two + " " + forged);
        s = Fed(Prompt("0", @"C:\f")); bool lost0 = s.Lost; s.Resize(70, 24); bool lost1 = s.Lost; Feed(s, "\r\n" + Prompt("0", @"C:\f")); bool lost2 = s.Lost; Feed(s, "ping\r\nreply"); s.Resize(60, 24); bool lost3 = s.Lost;
        T.Check("the marks of a prompt are lost with a new size, until the next one. Those of a command that ran are another matter", !lost0 && lost1 && !lost2 && !lost3 && s.Running, lost0 + " " + lost1 + " " + lost2 + " " + lost3);
        s = Fed(Prompt("0", @"C:\f")); TermBlock idle = s.Going(); Feed(s, "ping -n 3 ::1"); TermBlock typing = s.Going(); Feed(s, "\r\n\r\nReply\r\n"); TermBlock going = s.Going(), same = s.Going(); Feed(s, "Reply\r\n"); TermBlock more = s.Going(); Feed(s, Prompt("0", @"C:\f")); TermBlock over = s.Going();
        T.Check("a command that runs is given from its prompt to the last line it has shown, and none is while nothing runs", idle == null && typing == null && going != null && going.Command == "ping -n 3 ::1" && going.Text == "P> ping -n 3 ::1\r\n\r\nReply" && going.Lines == 3 && ReferenceEquals(going, same) && more.Lines == 4 && over == null && s.Block().Lines == 4,
            going == null ? "none" : T.Show(going.Text) + " " + going.Lines);
    }

    // A line that just fills its row. The console has its cursor in the next one by then and does not say so, and what it sends for the Enter counts from there.
    // These are the bytes that it sent, in a smaller size, and the rows are the ones that it had on its own screen.
    static void Brims()
    {
        const int W = 40, H = 9; string a = new string('a', W - 8), line = "echo " + a, cmd = Prompt("", @"C:\f"), ps = Prompt("0", @"C:\f"), title = "\r\e]0;cmd.exe - echo\a\n\e]0;cmd.exe\a\n";
        Func<string, int, TermScreen> at = (prompt, row) => Fed(string.Concat(Enumerable.Repeat("x\r\n", row)) + prompt, W, H);
        Func<TermScreen, string> seen = to => { var b = to.Block(); return string.Join("|", Enumerable.Range(0, H).Select(r => Row(to, r)).Where(r => r != "x")).TrimEnd('|').Replace(a, "A") + " / " + (b == null ? "none" : b.Command.Replace(a, "A")) + (to.AtPrompt && to.Empty && !to.Running ? "" : " " + State(to)); };
        // The line is shown, and then the Enter comes. Or it is pasted with it.
        Func<string, int, string, string, string> typed = (prompt, row, shown, then) => { TermScreen to = at(prompt, row); to.Sent(line); Feed(to, shown); to.Sent("\r"); Feed(to, then + prompt); return seen(to); }, pasted = (prompt, row, shown, x) => { TermScreen to = at(prompt, row); to.Sent(line + "\r"); Feed(to, shown + prompt); return seen(to); };
        string want = "P> echo A||A||P> / echo A", ink = "\e[?25l\e[93mecho \e[36m" + a;
        string[] all = { typed(cmd, 2, line, "\r\n\e[?25l" + a + "\e[7;1H\e[?25h"), typed(cmd, 7, line, "\n" + a + title), typed(cmd, 8, line + "\r\n\e[8;40Ha\r\n", "\n" + a + title), pasted(cmd, 2, line + "\e[5;1H" + a + "\r\n\n", ""), pasted(cmd, 7, line + "\r\n\n\e[7;40Ha\e[9;1H" + a + title, ""), pasted(cmd, 8, line + "\r\n\e[8;40Ha\r\n\n" + a + title, "") };
        T.Check("a line that just fills its row, in cmd: what it shows stands where the console has it, wherever the prompt is, typed or pasted with its Enter", all.All(r => r == want), string.Join(" // ", all));
        want = "P> echo A||A|P> / echo A";
        all = new[] { typed(ps, 2, ink + "\e[?25h", "\e[m\r\n" + a + "\r\n"), typed(ps, 7, ink + "\e[?25h", "\e[m\n" + a + "\r\n"), typed(ps, 8, ink + "\e[m\r\n\e[?25h", "\n" + a + "\r\n"), pasted(ps, 2, ink + "\e[5;1H\e[?25h\e[m" + a + "\r\n", ""), pasted(ps, 7, ink + "\e[?25h\e[m\r\n\n\e[36m\e[7;40Ha\e[m\e[9;1H" + a + "\r\n", ""), pasted(ps, 8, ink + "\e[m\r\n\e[?25h\n" + a + "\r\n", "") };
        T.Check("        and in PowerShell", all.All(r => r == want), string.Join(" // ", all));

        TermScreen s = at(cmd, 2); s.Sent(line); Feed(s, line); s.Sent("\x03"); Feed(s, "\r\n\r\n" + cmd); string cut = seen(s);
        T.Check("        a Ctrl+C at such a line", cut == "P> echo A|||P> / none", cut);
        string b1 = new string('b', W - 3), asks, asked, prints, printed, c = new string('c', W);
        s = at(cmd, 2); s.Sent("set\r"); Feed(s, "set\r\nn: "); s.Sent(b1); Feed(s, b1); s.Sent("\r"); Feed(s, "\r\n\r\n" + cmd); asks = seen(s); s = at(ps, 2); s.Sent("ask\r"); Feed(s, "ask\r\nn: "); s.Sent(b1); Feed(s, b1); s.Sent("\r"); Feed(s, "\r\nend\r\n" + ps); asked = seen(s);
        string b2 = b1 + new string('b', W); s = at(cmd, 2); s.Sent("set\r"); Feed(s, "set\r\nn: "); s.Sent(b2); Feed(s, b2); s.Sent("\r"); Feed(s, "\r\n\r\n" + cmd); string longer = seen(s);
        T.Check("        an answer to a program that does, also in its second row", asks == "P> set|n: " + b1 + "|||P> / set" && asked == "P> ask|n: " + b1 + "||end|P> / ask" && longer == "P> set|n: " + b1 + "|" + new string('b', W) + "|||P> / set", asks + " // " + asked + " // " + longer);
        s = at(cmd, 1); s.Sent("echo " + c + "\r"); Feed(s, "echo " + c + "\r\n" + c + "\r\n" + c + "\r\nend\r\n\r\n" + cmd); prints = seen(s); s = at(ps, 1); s.Sent("two\r"); Feed(s, "two\r\n" + c + "\r\n" + c + "\r\nend\r\n" + ps); printed = seen(s);
        T.Check("        but not the rows that a program fills, whatever is in them", prints == "P> echo " + c.Substring(8) + "|cccccccc|" + c + "|" + c + "|end||P> / echo " + c && printed == "P> two|" + c + "|" + c + "|end|P> / two", prints + " // " + printed);
        // One letter was taken back, and a blank is where it was. The console sends no new line for the Enter then.
        string less = line.Substring(1); s = at(ps, 2); s.Sent(less + "x"); Feed(s, "\e[93m" + less + "\e[37mx\e[?25h"); s.Sent("\x7f"); s.Sent("\r"); Feed(s, "\e[m\e[?25l\e[93m\e[3;4H" + less + " \e[?25h\e[mout\r\n" + ps); string back = seen(s);
        T.Check("        and one that is a place shorter after a Backspace, where the output comes with no new line", back == "P> " + less.Replace(a, "A") + "|out|P> / " + less.Replace(a, "A"), back);

        // ---- from the Enter on ----
        s = at(ps, 2); s.Sent("dir"); Feed(s, "dir"); bool still = s.AtPrompt && !s.Running && s.Going() == null; s.Sent("\r"); bool runs = s.Running && !s.AtPrompt && !s.Empty && s.Going().Command == "dir"; Feed(s, "\r\n"); runs &= s.Running; Feed(s, "x\r\n" + ps); bool ended = !s.Running && s.AtPrompt; s.Sent("\r"); ended &= !s.Running && s.AtPrompt;
        T.Check("a command runs from its Enter on, also before the shell has shown anything for it. An Enter alone runs none", still && runs && ended, still + " " + runs + " " + ended);

        // ---- the bar of Write-Progress, near the top of the screen ----
        string gap = new string(' ', W), bar = "\e[?25l\e[38;5;11m\e[48;5;6m\e[3;1H" + gap + " work".PadRight(W) + gap + "\e[5;1H\e[?25h", put = "\e[?25l\e[m\e[3;1H" + "P> work".PadRight(W) + "9".PadRight(W), during = "", after = ""; TermBlock g; bool over = true;
        foreach (string keys in new[] { "\e[A", "work" })
        {
            s = Fed("P> echo secret\r\nsecret\r\n" + ps, W, H); s.Sent(keys); Feed(s, "work"); s.Sent("\r"); Feed(s, "\e[m" + bar + "\n"); g = s.Going(); during = g == null ? "none" : g.Command + ": " + g.Text; over &= s.Running && !s.AtPrompt; Feed(s, put + "\e[5;1H\e[?25h" + ps); g = s.Block(); after = g == null ? "none" : g.Command + ": " + g.Text;
            T.Check("a bar over the prompt's own row: the command is still known, and nothing from above it is taken for its own", over && during.Begins("work: P> work\r\n") && !during.Contains("secret") && after == "work: P> work\r\n9" && s.Block().Failed == false, keys.Length + " " + over + " " + T.Show(during) + " // " + T.Show(after) + " // " + Rows(s, H));
        }
        // With a new size the console takes the rows that it put back for one line, with the blanks between them.
        s.Resize(W + 10, H); Feed(s, "\e[?25l\e[HP> echo secret\e[K\r\nsecret\e[K\r\n" + "P> work".PadRight(W) + "9".PadRight(W) + "P> \e[K\r\n\e[K\r\n\e[K\r\n\e[K\e[4;34H\e[?25h"); bool found = s.Lost && s.Empty && !s.Running; string where = At(s) + " " + Row(s, 3); s.Sent("next"); Feed(s, "next"); s.Sent("\r"); Feed(s, "\r\nx\r\n"); g = s.Going(); during = g == null ? "none" : g.Command + ": " + g.Text; Feed(s, ps); g = s.Block(); after = g == null ? "none" : g.Command + ": " + g.Text;
        T.Check("        and a prompt that stands further on in its row after a new size is found there, with the next command", found && during == "next: P> next\r\nx" && after == during, found + " " + where + " " + T.Show(during) + " // " + T.Show(after));

        // The same with a prompt of two lines, of which only the second one is known there.
        Func<string, string> two = how => Ended(how) + "\e]9;9;C:\\f" + St + "\e]133;A;" + N + St + "[main]\r\nP> \e]133;B;" + N + St; s = Fed("old\r\n" + two("0"), W, H); s.Resize(W + 10, H); Feed(s, "\e[H" + new string('z', W + 9) + "\e[K\r\n" + "[main]".PadRight(W) + "P> \e[K\e[?25h\e[J"); s.Sent("next"); Feed(s, "next"); s.Sent("\r"); Feed(s, "\r\nx\r\n" + two("0")); g = s.Block(); after = g == null ? "none" : g.Command + ": " + g.Text;
        T.Check("        also one of two lines, and nothing of the row above comes with it", after == "next: P> next\r\nx", T.Show(after));

        // ---- a program that writes over the prompt's row, and does not put it back ----
        s = Fed(ps, W, H); s.Sent("draw"); Feed(s, "draw"); s.Sent("\r"); Feed(s, "\e[1;1HXXXXXXXXXX\r\nmore\r\n"); g = s.Going(); during = g == null ? "none" : g.Command + ": " + g.Text; Feed(s, ps); g = s.Block(); after = g == null ? "none" : g.Command + ": " + g.Text;
        T.Check("a command that writes over its own line stays known, and its line is put before what it shows", during == "draw: P> draw\r\nXXXXXXXXXX\r\nmore" && after == during, T.Show(during) + " // " + T.Show(after));
        s = Fed(ps, W, H); s.Sent("draw"); Feed(s, "draw"); s.Sent("\r"); Feed(s, "\r\n\e[1;1HXXXXXXXXXX\e[2;1Hmore\r\n" + ps); g = s.Block(); after = g == null ? "none" : g.Command + ": " + g.Text; s = Fed(ps + "draw\e[1;1HXXXXXXXXXX\e[2;1Hmore", W, H); bool runs2 = s.Running; g = s.Going();
        T.Check("        also when it does so later, and where nobody said what was typed, nothing false is given", after == during && runs2 && g == null, T.Show(after) + " // " + runs2 + " " + (g == null ? "none" : g.Command));

        // ---- a box that a key opens at the prompt, F7 in cmd ----
        s = Fed(cmd, W, H); s.Sent("echo one\r"); Feed(s, "echo one\r\none\r\n\r\n" + cmd); s.Sent("\e[18~"); Feed(s, "\e[?25l\e[1;3H\u250c" + new string('\u2500', 12) + "\u2510" + string.Concat(Enumerable.Range(2, 4).Select(r => "\e[" + r + ";3H\u2502" + (r == 2 ? "\e[7m0: echo one \e[27m" : new string(' ', 12)) + "\u2502")) + "\e[6;3H\u2514" + new string('\u2500', 12) + "\u2518\e[m"); bool open = !s.AtPrompt && !s.Empty;
        s.Sent("\r"); Feed(s, "\e[1;3H echo one\e[5X\e[2;3He\e[13X\e[3;3H\e[14X\e[4;3H echo one\e[5X\e[5;3H\e[14X\e[6;3H\e[14X\e[5;1H\e[?25hone\e[7;1H" + cmd); string chosen = seen(s); g = s.Block();
        T.Check("the Enter in a box over the prompt enters what it chose, as a command of its own", open && chosen == "P> echo one|one||P> echo one|one||P> / echo one" && g.Text == "P> echo one\r\none", open + " " + chosen + " // " + (g == null ? "none" : T.Show(g.Text)));

        // ---- typed ahead with a correction ----
        s = Fed(cmd); s.Sent("ping\r"); Feed(s, "ping\r\nreply\r\n"); s.Sent("echo twoo\U0001f600"); s.Sent("\x7f"); s.Sent("\x7f"); s.Sent("\r"); Feed(s, "\r\n" + cmd + "echo two\r\ntwo\r\n\r\n" + cmd); g = s.Block();
        T.Check("a line that was typed ahead and corrected with Backspace is known for what it is", g != null && g.Command == "echo two" && g.Text == "P> echo two\r\ntwo", g == null ? "none" : g.Command + ": " + T.Show(g.Text));
        string gaps = "echo " + new string('d', 28) + "      e"; s = Fed(cmd, W, H); s.Sent("ping\r"); Feed(s, "ping\r\nreply\r\n"); s.Sent(gaps + "\r"); Feed(s, "\r\n" + cmd + gaps + "\e[6;1Hout\r\n\r\n" + cmd); g = s.Block();
        T.Check("        also with blanks where it goes on in the next row", g != null && g.Command == gaps && g.Text == "P> " + gaps + "\r\nout", g == null ? "none" : g.Command + ": " + T.Show(g.Text));

        // ---- a long line after a new size, at the bottom, where nobody says that a row goes on in the next one ----
        foreach (string p in new[] { ps, cmd })
        {
            string words = "echo " + new string('d', 100), first = words.Substring(0, 33), second = words.Substring(33, 36), third = words.Substring(69); s = Fed(string.Concat(Enumerable.Repeat("x\r\n", 12)) + p, W, H); s.Resize(36, H); Feed(s, "\e[?25l\e[H" + string.Concat(Enumerable.Repeat("x\e[K\r\n", H - 1)) + "P> \e[K\e[?25h");
            s.Sent(words); Feed(s, first + "\r\n\e[8;36Hd\r\n" + second + "\r\n\e[8;36Hd\r\n" + third); bool waits = s.Lost && !s.Running && !s.Empty; s.Sent("\r"); Feed(s, "\r\nout\r\n"); g = s.Going(); during = g == null ? "none" : g.Command; Feed(s, p); g = s.Block();
            T.Check("a line of three rows that is typed after a new size is known whole", waits && during == words && g != null && g.Command == words && g.Text == "P> " + words + "\r\nout", waits + " " + during + " // " + (g == null ? "none" : T.Show(g.Text)));
            words = "echo " + new string('d', 64); s = Fed(p, W, H); s.Resize(36, H); Feed(s, "\e[?25l\e[HP> \e[K\e[?25h"); s.Sent(words); Feed(s, words); waits = s.Lost && !s.Running && !s.Empty; s.Sent("\r"); Feed(s, "\r\nout\r\n" + p); g = s.Block();
            T.Check("        and one that just fills its last row", waits && g != null && g.Command == words && g.Text == "P> " + words + "\r\n\r\nout", waits + " " + (g == null ? "none" : T.Show(g.Text)));
        }
    }

    // The bytes are those of the real shells, in a small size.
    static void Rarer()
    {
        const int W = 40, H = 9; string cmd = Prompt("", @"C:\f"), ps = Prompt("0", @"C:\f"), line = "echo aaaaaaaaaa bbbbbbbbbb cccccccccc dddddddddd"; TermScreen s;
        Func<string, int, TermScreen> at = (prompt, row) => Fed(string.Concat(Enumerable.Repeat("x\r\n", row)) + prompt, W, H);
        Func<TermBlock, string> said = b => b == null ? "none" : b.Command + ": " + b.Text.Replace("\r\n", "|"); Func<TermScreen, string> of = x => said(x.Block()), on = x => said(x.Going());

        // ---- cmd: the Enter in the upper row of a line of two ----
        s = at(cmd, 1); s.Sent(line); Feed(s, line); s.Sent("\e[H"); Feed(s, "\e[2;4H"); s.Sent("\r"); Feed(s, "\e[?25l\e[4;1H\e[?25h"); string high = on(s); Feed(s, "out\r\ntwo\r\n\r\n" + cmd); high += " // " + of(s);
        s = at(cmd, 7); s.Sent("\e[A"); Feed(s, line); s.Sent("\e[H"); Feed(s, "\e[8;4H"); s.Sent("\r"); Feed(s, "\r\n\n"); string low = on(s); Feed(s, "out\r\ntwo\r\n\r\n" + cmd); low += " // " + of(s);
        T.Check("an Enter while the cursor stands in the upper row of a long line, in cmd: the command is known whole, and what it shows begins below it, near the top and at the bottom", high == line + ": P> " + line + " // " + line + ": P> " + line + "|out|two" && low == high, high + " /// " + low);
        string rest = string.Join(" ", "bcdefg".Select(c => new string(c, 10))); s = at(cmd, 1); s.Sent("\e[A"); Feed(s, "echo aaaaaaaaaa " + rest); s.Sent("\e[H"); Feed(s, "\e[2;4H"); s.Sent("\e[C\e[C\e[C\e[C\e[C"); Feed(s, "\e[2;9H"); s.Sent("\e[3~"); Feed(s, "\e[?25l" + rest + new string(' ', 11) + "\e[2;9H\e[?25h");
        s.Sent("\r"); Feed(s, "\e[?25l\e[4;1H\e[?25h"); Feed(s, "out\r\ntwo\r\n\r\n" + cmd); T.Check("        also where the line had a row more before it was edited", of(s) == "echo " + rest + ": P> echo " + rest + "|out|two", of(s));
        s = at(cmd, 1); s.Sent("one"); Feed(s, "one"); s.Sent("\r"); Feed(s, "\r\n1\r\n\r\n" + cmd); s.Sent("dir nope"); Feed(s, "dir nope"); s.Sent("\e"); s.Sent("\r"); Feed(s, "\e[?25l\e[5;4H        \e[5;4H\e[?25h\r\n" + cmd);
        T.Check("        a line that Esc took away just before the Enter is no command", of(s) == "one: P> one|1" && !s.Running, of(s));

        // ---- PowerShell takes an Enter in a line that is not whole for a new row of it ----
        s = at(ps, 0); s.Sent("if (1) {"); Feed(s, "if (1) {"); s.Sent("\r"); Feed(s, "\e[m\e[?25l\e[37m\r\n>> \e[?25h"); bool open = s.Running; s.Sent("\e"); Feed(s, "\e[m\e[?25l\e[1;4H        \r\n   \e[1;4H\e[?25h"); s.Sent("echo two"); Feed(s, "echo two"); s.Sent("\r"); Feed(s, "\e[m\r\n"); string given = on(s); Feed(s, "two\r\n" + ps); given += " // " + of(s);
        s.Sent("echo 'op"); Feed(s, "echo 'op"); s.Sent("\r"); Feed(s, "\e[m\e[?25l\e[37m\r\n>> \e[?25h"); s.Sent("\x7f"); Feed(s, "\e[m\e[?25l\e[93m\e[3;4Hecho \e[36m'op\e[m\r\n   \e[3;12H\e[?25h"); s.Sent("en'"); Feed(s, "en'"); s.Sent("\r"); Feed(s, "\e[m\r\nopen\r\n" + ps); string mended = of(s);
        T.Check("an input that was not whole at its Enter, in PowerShell: given up with Esc or mended with Backspace, the line of the next Enter is the command", open && given == "echo two: P> echo two // echo two: P> echo two|two" && mended == "echo 'open': P> echo 'open'|open", open + " " + given + " // " + mended);

        s = at(ps, 0); s.Sent("if (1) {"); Feed(s, "if (1) {"); s.Sent("\r"); Feed(s, "\r\n>> "); s.Sent("1 }"); Feed(s, "1 }"); s.Sent("\e[A"); Feed(s, "\e[1;8H"); s.Sent("2"); Feed(s, "\e[?25l21) {\e[1;9H\e[?25h"); s.Sent("\e[B"); Feed(s, "\e[2;7H"); s.Sent("\r"); Feed(s, "\r\n1\r\n" + ps);
        T.Check("        one of several rows whose first one was changed before the last Enter is known as it was run", of(s) == "if (21) {: P> if (21) {|>> 1 }|1", of(s));

        // ---- a program that clears the screen, for which the console writes all rows anew and says nothing else ----
        Func<string[], string> all = rows => "\e[?25l\e[H" + string.Join("\r\n", rows.Concat(Enumerable.Repeat("", H - rows.Length)).Select(r => r + "\e[K")) + "\e[" + (rows.Length + 1) + ";1H\e[?25h";
        foreach (string p in new[] { ps, cmd })
        {
            Func<string[], string> menu = rows => { s = at(p, 12); s.Sent("menu\r"); Feed(s, "menu\r\nold\r\n" + all(rows)); string now = (s.Last(60).Split("\r\n").Length > H ? "" : "all new: ") + on(s); Feed(s, "three\r\n" + p); return now + " // " + of(s); }; string cleared = menu(new[] { "one", "two" }), same = menu(new[] { "x", "x", "x", "x", "x", "x", "P> menu", "old" });
            T.Check("a program that clears the screen as Console.Clear does: all that it showed since is given, from the first row on. Rows that are only written once more change nothing", cleared == "all new: menu: P> menu|one|two // menu: P> menu|one|two|three" && same == "menu: P> menu|old // menu: P> menu|old|three", cleared + " /// " + same);
        }

        // ---- a command that just fills its row, when the console writes its rows anew: it does not say where that row ends ----
        string fill = "echo " + new string('a', W - 8); s = at(ps, 0); s.Sent(fill); Feed(s, fill); s.Sent("\r"); Feed(s, "\r\nout\r\n"); Feed(s, "\e[?25l\e[HP> " + fill + "out\e[K\r\n" + string.Join("\r\n", Enumerable.Repeat("\e[K", H - 2)) + "\e[3;1H\e[?25h"); string full = on(s); Feed(s, "two\r\n" + ps); full += " // " + of(s);
        T.Check("a command that just fills its row, after the console wrote all rows anew: what it shows still begins below it", full == fill + ": P> " + fill + "|out // " + fill + ": P> " + fill + "|out|two", full);

        // ---- a program that gives the console another size ----
        s = at(ps, 0); s.Sent("one\r"); Feed(s, "one\r\n1\r\n" + ps); bool own = !s.Strayed(); Feed(s, "\e[8;9;40t"); own &= !s.Strayed() && s.AtPrompt; Feed(s, "\e[8;30;100t"); bool strayed = s.Lost && s.Strayed() && !s.Strayed();
        T.Check("when the console says that it has another size than the box, that is told once, and the marks are dropped as with any new size. Its own size is no news", own && strayed && of(s) == "one: P> one|1", own + " " + strayed + " " + of(s));
    }

    public static void Run()
    {
        // ---- the recorded streams: cmd ----
        TermScreen s = Played("pty-cmd-ctrlfix"); string all = Whole(s);
        T.Check("cmd as it was recorded: its lines stand on the screen as it wrote them, and the earlier ones are kept above",
            s.Columns == 100 && s.Rows == 30 && s.Kept == 134 && s.Top == 134 && Row(s, -134).Begins("Microsoft Windows [Version ") && Row(s, -131) == @"C:\Windows\System32\drivers\etc>echo hello" && Row(s, -130) == "hello" && Row(s, -129) == ""
            && Row(s, -119) == "exit=1" && Row(s, -116) == "name: Maria" && Row(s, -104) == "line 1" && Row(s, -25) == "line 80" && Row(s, 6) == "line 29" && Row(s, 8) == @"C:\Windows\System32\drivers\etc>cd /d C:\Windows" && Row(s, 20) == "Control-C" && Row(s, 21) == "^C"
            && Row(s, 22) == @"C:\Windows>echo after-ctrlc" && Row(s, 23) == "after-ctrlc" && Row(s, 28) == @"C:\Windows>exit" && Row(s, 29) == "", s.Kept + " kept\n" + all);
        T.Check("        the cursor is where cmd left it, and is shown", At(s) == "0,29" && s.CursorShown, At(s));
        T.Check("        Greek and a sign beyond it are whole characters", Row(s, -111) == @"C:\Windows\System32\drivers\etc>echo Γειά σου κόσμε ✓" && Row(s, -110) == "Γειά σου κόσμε ✓" && Cell(s, -110, 0).Rune == 'Γ' && Cell(s, -110, 15).Rune == '✓', Row(s, -110));
        T.Check("        what more wrote over is gone, and cmd used no colour and no mark", !all.Contains("More") && Count(s, c => c.Fore != 0 || c.Back != 0 || c.Look != 0) == 0 && State(s) == "folder  failed  no block", State(s));
        s = Played("pty-cmd-cc-ctrlfix");
        T.Check("        a program that Ctrl+C ended", Row(s, 3) == @"C:\Windows\System32\drivers\etc>ping -n 30 127.0.0.1" && Row(s, 14) == "Control-C" && Row(s, 15) == "^C" && Row(s, 17) == "after-ctrlc" && Row(s, 22) == @"C:\Windows\System32\drivers\etc>exit" && At(s) == "0,23", Rows(s, 24));
        s = Played("pty-cmd-gr");
        T.Check("        Greek that cmd echoed", Row(s, 14) == @"C:\Windows\System32\drivers\etc>echo Γειά σου κόσμε & echo [Γειά]" && Row(s, 15) == "Γειά σου κόσμε" && Row(s, 16) == "[Γειά]", Rows(s, 20));
        s = Played("pty-cmd-cc-ctrlfix-nostdflag");
        T.Check("        a console that only asks and says nothing shows nothing", Whole(s) == string.Concat(Enumerable.Repeat("\r\n", 29)) && At(s) == "0,0" && s.CursorShown, T.Show(Whole(s)));

        // ---- the recorded streams: PowerShell ----
        byte[] b = Recorded("pty-ps-pty-ctrlfix"); s = New(120, 30); int pos = 0, sized = Find(b, "\e[8;30;100t");
        Action<int> upTo = end => { if (pos < sized && end > sized) { s.Feed(Part(b, pos, sized - pos), sized - pos); pos = sized; s.Resize(100, 30); } s.Feed(Part(b, pos, end - pos), end - pos); pos = end; };
        upTo(After(b, "\e[48;5;6m") + 1000); int bar = Count(s, c => c.Back == 7 && c.Fore == 12);
        upTo(b.Length); all = Whole(s);
        T.Check("PowerShell as it was recorded: the text", s.Kept == 47 && Row(s, -47) == @"PS C:\Windows\System32\drivers\etc> echo hello" && Row(s, -46) == "hello" && Row(s, -36) == "native exit=3 ok=False" && Row(s, -34) == "name: Maria" && Row(s, -30) == "Γειά σου κόσμε ✓"
            && Row(s, -27) == "cp out=437 in=437 OE=us-ascii" && Row(s, -20) == "key=x" && Row(s, 10) == "29" && Row(s, 13) == @"@@END|True|0|C:\Windows@@" && Row(s, 25) == "Control-C" && Row(s, 28) == @"PS C:\Windows> exit" && At(s) == "0,29", s.Kept + " kept\n" + all);
        T.Check("        the colours that PSReadLine gave what was typed, and red for an error and for Write-Host", Cell(s, -47, 0).Fore == 0 && Cell(s, -47, 36).Fore == 12 && Cell(s, -47, 41).Fore == 8 && Cell(s, 28, 15).Fore == 11 && Cell(s, -44, 0).Fore == 10 && Cell(s, -44, 0).Rune == 'G' && Cell(s, -25, 0).Fore == 10 && Row(s, -25) == "red" && Cell(s, -24, 0).Fore == 0,
            Cell(s, -47, 36).Fore + " " + Cell(s, -47, 41).Fore + " " + Cell(s, 28, 15).Fore + " " + Cell(s, -44, 0).Fore + " " + Cell(s, -25, 0).Fore);
        T.Check("        the bar of Write-Progress was painted over the lines, and they came back", bar > 200 && Count(s, c => c.Back != 0) == 0, bar + " then " + Count(s, c => c.Back != 0));
        T.Check("        rows that the console put back in one piece after the bar are still lines of their own", all.Contains("PS C:\\Windows\\System32\\drivers\\etc> Get-Item C:\\nope-nope\r\nGet-Item : Cannot find path 'C:\\nope-nope' because it does not exist.\r\nAt line:1 char:1\r\n+ Get-Item C:\\nope-nope\r\n+ ~~~~~~~~~~~~~~~~~~~~~\r\n    + CategoryInfo "), all);
        T.Check("        a line that is longer than the screen is wide goes on in the next row, and is one line as text", all.Contains("PS C:\\Windows\\System32\\drivers\\etc> \"cp out=$([Console]::OutputEncoding.CodePage) in=$([Console]::InputEncoding.CodePage) OE=$($OutputEncoding.WebName)\"\r\ncp out=437"), all);
        s = Played("pty-ps-gr-pty");
        T.Check("        Greek from PowerShell and from cmd under it", Row(s, 2) == "len=4 cp out=437 in=437" && Row(s, 10) == @"PS C:\Windows\System32\drivers\etc> 'Γειά σου.txt'" && Row(s, 11) == "Γειά σου.txt" && Row(s, 20) == "Γειά από cmd" && At(s) == "0,22", Rows(s, 23));

        // ---- the recorded streams: sequences that a program wrote ----
        b = Recorded("pty-ps-vt-ctrlfix"); s = New(120, 30); pos = 0; sized = -1;
        upTo(Find(b, "\e[?1049l")); T.Check("the other screen, as recorded: it begins empty, takes what is written, and keeps no lines", s.Alternate && Row(s, 0) == "" && Row(s, 2) == "ALT" && At(s) == "3,2" && s.Kept == 0, Rows(s, 4) + " at " + At(s));
        upTo(After(b, "\e[?2004h")); T.Check("        back from it the screen is as it was, and a program's wish for marked pastes is known", !s.Alternate && s.Bracketed && Row(s, 0).Begins(@"PS C:\Windows\System32\drivers\etc> $e=[char]27; [Console]::Write(") && Row(s, 2) == "", Rows(s, 3));
        upTo(After(b, "\e[?2004l")); string before = Picture(s); upTo(After(b, "\e]7777;custom" + St));
        T.Check("        a cursor shape and a sequence with a name that nobody knows change nothing", !s.Bracketed && Picture(s) == before, Parting(before, Picture(s)));
        upTo(After(b, "\e[27m")); T.Check("        a colour of its own, bold and reverse", Row(s, 0).Begins("|||T||BRndows") && Cell(s, 0, 3).Fore == TermScreen.Own + 0x010203 && Cell(s, 0, 3).Look == 0 && Cell(s, 0, 4).Fore == 0 && Cell(s, 0, 6).Look == TermScreen.Bold && Cell(s, 0, 7).Look == TermScreen.Inverse && Cell(s, 0, 8).Look == 0,
            Row(s, 0) + " " + Cell(s, 0, 3).Fore + " " + Cell(s, 0, 6).Look + " " + Cell(s, 0, 7).Look);
        upTo(b.Length); T.Check("        and the rest of that stream", s.Kept == 5 && Row(s, 12) == @"PS C:\Windows\System32\drivers\etc> Get-ChildItem" && Row(s, 25).Ends(" services") && Row(s, 28) == @"PS C:\Windows\System32\drivers\etc> exit" && At(s) == "0,29" && !Whole(s).Contains("custom"), Rows(s, 30));

        // ---- the recorded streams: the marks of PowerShell ----
        string mark = "\e]133;B;" + N + St, etc = @"C:\Windows\System32\drivers\etc", drivers = @"C:\Windows\System32\drivers"; TermBlock k;
        b = Recorded("pty-ps-mark-ctrlfix"); s = New(120, 30); pos = 0;
        upTo(After(b, mark, 1)); T.Check("PowerShell's first prompt, as recorded with its marks: the folder is known, the shell waits and nothing is typed", State(s) == "folder " + etc + " failed  prompt empty no block" && At(s) == "36,0", State(s) + " at " + At(s));
        upTo(After(b, "hello")); string typed = State(s); upTo(pos + 2);
        T.Check("        something is typed there, and after Enter a command runs", typed == "folder " + etc + " failed  prompt no block" && State(s) == "folder " + etc + " failed  running no block", typed + " / " + State(s));
        upTo(After(b, mark, 2)); k = s.Block();
        T.Check("        the next prompt: it went well, and the command with what it showed is a block", s.AtPrompt && s.Empty && !s.Running && s.Failed == false && k != null && k.Command == "echo hello" && k.Text == "PS " + etc + "> echo hello\r\nhello" && k.Lines == 2 && k.Failed == false, State(s));
        upTo(After(b, mark, 3)); k = s.Block(); T.Check("        after cd the folder is the new one, and a command that showed nothing is a block of one line", s.Folder == drivers && k.Command == "cd " + drivers && k.Lines == 1 && k.Text == "PS " + etc + "> cd " + drivers && k.Failed == false, State(s));
        upTo(After(b, mark, 4)); k = s.Block(); T.Check("        a program that ended with 5 failed", s.Failed == true && s.AtPrompt && k.Command == "cmd /c exit 5" && k.Failed == true && k.Lines == 1, State(s));
        upTo(After(b, mark, 5)); k = s.Block(); T.Check("        a command that failed with an error: the block has the error", s.Failed == true && k.Command == @"Get-Item C:\nope-nope" && k.Failed == true && k.Lines == 7 && k.Text.Begins("PS " + drivers + "> Get-Item C:\\nope-nope\r\nGet-Item : Cannot find path") && k.Text.Ends("Microsoft.PowerShell.Commands.GetItemCommand"), State(s));
        upTo(After(b, mark, 6)); k = s.Block(); T.Check("        and one that went well after it", s.Failed == false && k.Command == "Get-ChildItem | Select-Object -First 3" && k.Failed == false && k.Lines == 11 && k.Text.Contains("\r\n    Directory: " + drivers + "\r\n") && k.Text.Ends(" en-US"), State(s));
        upTo(b.Length); T.Check("        exit: a command runs, and the last block is still the one before", s.Running && !s.AtPrompt && !s.Empty && s.Block().Command == k.Command && s.Folder == drivers && At(s) == "0,26" && Row(s, 25) == "PS " + drivers + "> exit", State(s));
        T.Check("        the colours of that stream", Cell(s, 0, 36).Fore == 12 && Cell(s, 0, 41).Fore == 8 && Cell(s, 3, 44).Fore == 16 && Cell(s, 5, 0).Fore == 10 && Cell(s, 12, 62).Fore == 9 && Cell(s, 25, 32).Fore == 11 && Cell(s, 20, 0).Fore == 0 && Count(s, c => c.Back != 0 || c.Look != 0) == 0,
            Cell(s, 0, 36).Fore + " " + Cell(s, 0, 41).Fore + " " + Cell(s, 3, 44).Fore + " " + Cell(s, 5, 0).Fore + " " + Cell(s, 12, 62).Fore + " " + Cell(s, 25, 32).Fore);

        // ---- the recorded streams: the marks of cmd ----
        b = Recorded("pty-cmd-mark-ctrlfix"); s = New(120, 30); pos = 0;
        upTo(After(b, mark, 1)); T.Check("cmd's first prompt, as recorded with its marks: the title, which holds the marks as text, is not taken for them", State(s) == "folder " + etc + " failed  prompt empty no block" && At(s) == "32,1" && Row(s, 1) == etc + ">", State(s) + " at " + At(s));
        upTo(After(b, mark, 2)); k = s.Block(); T.Check("        a command of cmd is a block, without the empty line before the next prompt, and cmd does not say how it went", s.AtPrompt && s.Empty && s.Failed == null && k.Command == "echo hello" && k.Text == etc + ">echo hello\r\nhello" && k.Lines == 2 && k.Failed == null, State(s));
        upTo(After(b, mark, 4)); k = s.Block(); T.Check("        a program that ended with 5 there", s.Folder == drivers && s.Failed == null && k.Command == "cmd /c exit 5" && k.Lines == 1 && k.Failed == null, State(s));
        upTo(b.Length); k = s.Block(); string raw = Encoding.UTF8.GetString(b); int listed = raw.IndexOf("dir /b\r\n", StringComparison.Ordinal) + 8;
        string[] names = T.Plain(raw.Substring(listed, raw.LastIndexOf("\e]133;D;", StringComparison.Ordinal) - listed)).Split('\n').Where(l => l.Length > 0).ToArray(), lines = k.Text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        T.Check("        a command that showed far more than the screen holds: its block has every line, from the kept ones on", s.Kept == 502 && names.Length == 520 && k.Command == "dir /b" && k.Lines == 521 && lines[0] == drivers + ">dir /b" && lines.Skip(1).SequenceEqual(names) && s.Running && Row(s, 26) == names[519] && Row(s, 28) == drivers + ">exit",
            s.Kept + " kept, " + names.Length + " names, " + k.Lines + " lines");

        // ---- the same in pieces ----
        var parts = new List<string>(); var random = new Random(1);
        foreach (string name in Directory.GetFiles(T.Streams, "*.bin").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal))
        {
            string whole = Picture(Played(name)), single = Picture(Played(name, () => 1)), some = Picture(Played(name, () => random.Next(1, 40)));
            if (whole != single || whole != some) parts.Add(name + " " + Parting(whole, whole != single ? single : some));
            if (Wrong(Played(name)) != "") parts.Add(name + " " + Wrong(Played(name)));
        }
        T.Check("every recorded stream gives the same screen when it comes byte by byte, and in pieces of any length", parts.Count == 0 && Directory.GetFiles(T.Streams, "*.bin").Length >= 12, string.Join("\n", parts));

        // ---- what moves the cursor ----
        s = Fed("ab\rc\nd\bef\tg\a"); T.Check("return, new line, backspace and tab move the cursor, and the bell does nothing", Rows(s, 3) == "cb| ef     g|" && At(s) == "9,1", Rows(s, 3) + " at " + At(s));
        s = Fed("\e[5;10Ha\e[2Ab\e[3Bc\e[4Dd\e[2Ce\e[Hf\e[3;1Hg\e[2Eh\e[1Fi\e[7Gj\e[4dk\e[2;3fl");
        T.Check("the sequences that move it: to a place, up, down, right, left, to the lines after and before, to a column, to a row", Rows(s, 7) == "f|  l|g         b|i     jk|h        a|        d  e|" && At(s) == "3,1", Rows(s, 7) + " at " + At(s));
        s = Fed("\e[99999;99999H"); string far = At(s); Feed(s, "\e[999999999A\e[999999999D"); string near = At(s); Feed(s, "\e[99999999999999999999999999999999999999B\e[99999999999999999999999999999999999999C");
        T.Check("no number moves it off the screen, however long it is", far == "79,23" && near == "0,0" && At(s) == "79,23", far + " " + near + " " + At(s));
        s = Fed("\e[3;5H\e[31m\e7\e[10;10H\e[0mx\e8y\e[5;5H\e[s\e[H\e[uZ"); T.Check("the cursor is put aside and taken back with its colour, in both ways", Row(s, 2) == "    y" && Cell(s, 2, 4).Fore == 2 && Row(s, 4) == "    Z" && Row(s, 9) == "         x" && Cell(s, 9, 9).Fore == 0, Rows(s, 10));
        s = Fed("ab\eDc\eEd\eMe"); string index = Rows(s, 3); s = Fed("top\e[H\eMnew");
        T.Check("down, to the next line and up by ESC; up from the first row moves the rows down", index == "ab| ec|d" && Rows(s, 3) == "new|top|" && s.Kept == 0, index + " / " + Rows(s, 3));

        // ---- what erases and moves text ----
        string three = "abcdefghij\r\nabcdefghij\r\nabcdefghij";
        s = Fed(three + "\e[2;4H\e[K\e[1;4H\e[1K\e[3;4H\e[2K"); T.Check("a row is emptied from the cursor on, up to it, and whole", Rows(s, 3) == "    efghij|abc|" && At(s) == "3,2", Rows(s, 3));
        s = Fed(three + "\e[2;4H\e[J"); string below = Rows(s, 3); s = Fed(three + "\e[2;4H\e[1J"); string above = Rows(s, 3); s = Fed(three + "\e[2;4H\e[2J");
        T.Check("the screen is emptied below the cursor, above it, and whole, and the cursor stays", below == "abcdefghij|abc|" && above == "|    efghij|abcdefghij" && Rows(s, 3) == "||" && At(s) == "3,1", below + " / " + above + " / " + Rows(s, 3));
        s = Fed("abcdefghij\e[1;3H\e[4X"); string some4 = Row(s, 0) + " at " + At(s); var clock = Stopwatch.StartNew(); Feed(s, "\e[999999999X");
        T.Check("so many places are emptied, and ESC[999999999X empties only to the end of the row, at once", some4 == "ab    ghij at 2,0" && Row(s, 0) == "ab" && At(s) == "2,0" && clock.ElapsedMilliseconds < 1000, some4 + " / " + Row(s, 0) + " in " + clock.ElapsedMilliseconds + " ms");
        s = Fed("abcdef\e[1;3H\e[2@"); string room = Row(s, 0); Feed(s, "\e[3P"); string closed = Row(s, 0); Feed(s, "\e[999999999@"); string none = Row(s, 0); Feed(s, "xyz\e[1;2H\e[999999999P");
        T.Check("places are put in and taken out of a row, never more than it has", room == "ab  cdef" && closed == "abdef" && none == "ab" && Row(s, 0) == "a", room + " / " + closed + " / " + none + " / " + Row(s, 0));
        s = Fed("1\r\n2\r\n3\r\n4\r\n5\e[2;1H\e[2L"); string put = Rows(s, 8); Feed(s, "\e[1;1H\e[3M"); string taken = Rows(s, 5); Feed(s, "\e[999999999L"); string emptied = Whole(s).Trim(); Feed(s, "x\e[999999999M");
        T.Check("rows are put in and taken out, and none of them is kept", put == "1|||2|3|4|5|" && taken == "2|3|4|5|" && emptied == "" && Whole(s).Trim() == "" && s.Kept == 0, put + " / " + taken + " / " + emptied);
        s = Fed("1\r\n2\r\n3\r\n4\r\n5\e[2S"); string up = Rows(s, 4) + " " + s.Kept; Feed(s, "\e[1T"); string down = Rows(s, 5) + " " + s.Kept; Feed(s, "\e[999999999T"); string gone = Whole(s).Trim(); Feed(s, "\e[999999999S");
        T.Check("the screen rolls up, where its first rows are kept, and down, by no more than its rows", up == "3|4|5| 2" && down == "|3|4|5| 2" && gone == "1\r\n2" && s.Kept == 26 && s.Top == 26, up + " / " + down + " / " + T.Show(gone) + " / " + s.Kept);
        s = Fed("r1\r\nr2\r\nr3\r\nr4\r\nr5\r\nr6\e[2;4r"); string home = At(s); Feed(s, "\e[4;1H\n"); string rolled = Rows(s, 6) + " " + s.Kept; Feed(s, "\e[2;1H\eM"); string back = Rows(s, 6);
        Feed(s, "\e[5;3r\e[1;99r\e[7;7r"); int first = T.Get<int>(s, "top"), last = T.Get<int>(s, "bottom"); Feed(s, "\e[r");
        T.Check("only the rows that were named roll, and what leaves them is not kept; rows that are not there or in the wrong order are not taken", home == "0,0" && rolled == "r1|r3|r4||r5|r6 0" && back == "r1||r3|r4|r5|r6" && first == 1 && last == 3 && T.Get<int>(s, "top") == 0 && T.Get<int>(s, "bottom") == 23, home + " " + rolled + " / " + back + " / " + first + "-" + last);

        // ---- colours and look ----
        Func<string, string> pen = how => { TermCell c = Cell(Fed(how + "x"), 0, 0); return c.Fore + "." + c.Back + "." + c.Look; };
        T.Check("the sixteen colours, for the writing and behind it, and back to the usual ones", Enumerable.Range(0, 8).All(i => pen("\e[" + (30 + i) + "m") == i + 1 + ".0.0" && pen("\e[" + (40 + i) + "m") == "0." + (i + 1) + ".0" && pen("\e[" + (90 + i) + "m") == i + 9 + ".0.0" && pen("\e[" + (100 + i) + "m") == "0." + (i + 9) + ".0")
            && pen("\e[31;42;39m") == "0.3.0" && pen("\e[31;42;49m") == "2.0.0" && pen("\e[31;42m\e[m") == "0.0.0" && pen("\e[31;42;0m") == "0.0.0", pen("\e[31m") + " " + pen("\e[42m") + " " + pen("\e[97m") + " " + pen("\e[100m") + " " + pen("\e[31;42;39m"));
        T.Check("the 256 colours and those with their own red, green and blue", pen("\e[38;5;196m") == "197.0.0" && pen("\e[48;5;0m") == "0.1.0" && pen("\e[38;5;255;48;5;16m") == "256.17.0" && pen("\e[38;2;1;2;3m") == TermScreen.Own + 0x010203 + ".0.0" && pen("\e[48;2;255;128;0m") == "0." + (TermScreen.Own + 0xFF8000) + ".0"
            && TermScreen.Mixed(16) == 0 && TermScreen.Mixed(196) == 0xFF0000 && TermScreen.Mixed(231) == 0xFFFFFF && TermScreen.Mixed(67) == 0x5F87AF && TermScreen.Mixed(232) == 0x080808 && TermScreen.Mixed(255) == 0xEEEEEE, pen("\e[38;5;196m") + " " + pen("\e[38;2;1;2;3m") + " " + TermScreen.Mixed(67).ToString("x"));
        T.Check("bold, underline and reverse, each on and off", pen("\e[1m") == "0.0.1" && pen("\e[4m") == "0.0.2" && pen("\e[7m") == "0.0.4" && pen("\e[1;4;7m") == "0.0.7" && pen("\e[1;4;7;22m") == "0.0.6" && pen("\e[1;4;7;24m") == "0.0.5" && pen("\e[1;4;7;27m") == "0.0.3" && pen("\e[1;4;7;0m") == "0.0.0", pen("\e[1;4;7;22m"));
        T.Check("a number that is not known is passed over, and a colour that is cut short or out of range changes nothing", pen("\e[3;31;53;5m") == "2.0.0" && pen("\e[31;38;5m") == "2.0.0" && pen("\e[38;2;1;2m") == "0.0.0" && pen("\e[38;5;300m") == "0.0.0" && pen("\e[38;2;1;2;300;1m") == "0.0.0" && pen("\e[38:2::1:2:3m") == "0.0.0" && pen("\e[38;7;1m") == "0.0.0",
            pen("\e[3;31;53;5m") + " " + pen("\e[31;38;5m") + " " + pen("\e[38;5;300m") + " " + pen("\e[38:2::1:2:3m"));
        s = Fed("\e[44mab\e[1;1H\e[K\e[2;1H\e[41m\e[2X\e[m\e[3;1H\e[45m\n", 20, 5); Feed(s, "\e[5;1H\n");
        T.Check("what is emptied, and a row that comes in at the bottom, has the colour that is behind the writing then", Cell(s, -1, 0).Back == 5 && Cell(s, -1, 19).Back == 5 && Cell(s, 0, 0).Back == 2 && Cell(s, 0, 1).Back == 2 && Cell(s, 0, 2).Back == 0 && Cell(s, 4, 7).Back == 6 && Whole(s).Trim() == "",
            Cell(s, -1, 0).Back + " " + Cell(s, 0, 0).Back + " " + Cell(s, 0, 2).Back + " " + Cell(s, 4, 7).Back);

        // ---- what a program asks for ----
        s = Fed("\e[?1h\e[?2004h\e[?25l"); string on = s.AppKeys + " " + s.Bracketed + " " + s.CursorShown; Feed(s, "\e[?1l\e[?2004l\e[?25h"); string off = s.AppKeys + " " + s.Bracketed + " " + s.CursorShown; Feed(s, "\e[?1;2004;25h");
        T.Check("the other arrow keys, marked pastes and a hidden cursor, one by one and several at once", on == "True True False" && off == "False False True" && s.AppKeys && s.Bracketed && s.CursorShown, on + " / " + off);
        s = Fed("abcdefghijklmnopqrstuvwxy", 20, 5); string wrapped = Rows(s, 2) + " at " + At(s); s = Fed("\e[?7labcdefghijklmnopqrstuvwxy", 20, 5); string held = Rows(s, 2) + " at " + At(s); Feed(s, "\e[?7h\rabcdefghijklmnopqrstuvwxy");
        T.Check("a row that is full goes on in the next one, unless a program turned that off", wrapped == "abcdefghijklmnopqrst|uvwxy at 5,1" && held == "abcdefghijklmnopqrsy| at 19,0" && Rows(s, 2) == "abcdefghijklmnopqrst|uvwxy", wrapped + " / " + held + " / " + Rows(s, 2));
        s = Fed("abcdefghijklmnopqrst", 20, 5); string full = At(s); Feed(s, "\r\nx"); string next = Rows(s, 3); s = Fed("abcdefghijklmnopqrst\bX", 20, 5);
        T.Check("the row goes on only when the next character comes: a new line after a full row leaves none empty", full == "19,0" && next == "abcdefghijklmnopqrst|x|" && Row(s, 0) == "abcdefghijklmnopqrXt", full + " " + next + " " + Row(s, 0));
        s = Fed("\e(0lqqk\e(Bqx\r\n\e(0x\e(B  \e(0x"); T.Check("the line drawing set, and back to letters", Rows(s, 2) == "┌──┐qx|│  │", Rows(s, 2));

        // ---- characters ----
        s = Fed("日本x"); TermCell[] cells = Enumerable.Range(0, 5).Select(i => Cell(s, 0, i)).ToArray();
        T.Check("a character of East Asia takes two places", Row(s, 0) == "日本x" && At(s) == "5,0" && cells[0].Rune == '日' && cells[0].Look == TermScreen.Wide && cells[1].Rune == 0 && cells[1].Look == TermScreen.Tail && cells[2].Rune == '本' && cells[3].Look == TermScreen.Tail && cells[4].Rune == 'x' && cells[4].Look == 0, Row(s, 0) + " at " + At(s));
        s = Fed("日本\e[1;2Hx\e[1;3Hy"); string halves = Row(s, 0); s = Fed("日本語\e[1;2H\e[2X"); string erased = Row(s, 0); s = Fed("a日b\e[1;3H\e[P"); string shifted = Row(s, 0); s = Fed("aaaaaaaaaaaaaaaaaaa日", 20, 5);
        T.Check("        half of one is never left: what is written, emptied or moved over a half takes the whole", halves == " xy" && erased == "    語" && shifted == "a b" && Rows(s, 2) == "aaaaaaaaaaaaaaaaaaa|日" && Wrong(s) == "", halves + "/" + erased + "/" + shifted + "/" + Rows(s, 2) + " " + Wrong(s));
        s = Fed("✅⚡⭐🚀🛒"); string pictures = At(s); s = Fed("⚠✓❤🛠│…"); T.Check("        so do the signs that the console draws as pictures, and those that look alike but are text to it take one", pictures == "10,0" && At(s) == "6,0", pictures + " " + At(s));
        s = Fed("😀!"); T.Check("        a picture beyond the first 65536 characters is one character of two places", Cell(s, 0, 0).Rune == 0x1F600 && Cell(s, 0, 0).Look == TermScreen.Wide && Row(s, 0) == "😀!" && At(s) == "3,0", Row(s, 0) + " at " + At(s));
        s = Fed("e\u0301 \u03b1\u0301 x\u0301 a\u200bb\u202ec\u200d"); T.Check("an accent after its letter makes one character with it where there is one, and signs without a width are left out", Row(s, 0) == "\u00e9 \u03ac x abc" && At(s) == "9,0", Row(s, 0) + " at " + At(s));
        s = New(); s.Feed(new byte[] { 0x41, 0xFF, 0x42, 0xC3, 0x28, 0xC0, 0x80, 0xED, 0xA0, 0x80, 0x43, 0xE2, 0x82 }, 13); string broken = Row(s, 0) + "#"; s.Feed(new byte[] { 0xAC, 0xF0, 0x9F }, 3); s.Feed(new byte[] { 0x98, 0x80, 0xF4, 0x90, 0x80, 0x80, 0x44 }, 7);
        T.Check("bytes that are no UTF-8 become the sign for that, and a character whose bytes come in two pieces is whole", broken == "A\uFFFDB\uFFFD(\uFFFD\uFFFD\uFFFDC#" && Row(s, 0) == "A\uFFFDB\uFFFD(\uFFFD\uFFFD\uFFFDC€😀\uFFFDD", T.Show(Row(s, 0)));

        // ---- what is swallowed ----
        string plain = Picture(Fed("ab")); var shown = new List<string>();
        foreach (string q in new[] { "\e[6n", "\e[5n", "\e[c", "\e[>c", "\e[=c", "\e[?9001h", "\e[?1004h", "\e[?1000h", "\e[?1003;1006h", "\e[?47h", "\e[4h", "\e[2 q", "\e[8;30;100t", "\e[18t", "\e[!p", "\e[1;2;3z", "\e[?6n", "\e[>0q", "\e]52;c;aGk=\a", "\e]8;;http://example.com" + St, "\e]8;;" + St,
            "\e]0;title\a", "\e]2;title" + St, "\e]4;1;?\a", "\e]10;?\a", "\e]11;?" + St, "\e]7;file://host/C:/" + St, "\e]9;4;1;50" + St, "\e]1337;File=name:" + St, "\eP1$r0m" + St, "\eP+q544e" + St, "\e_app" + St, "\e^pm" + St, "\eXsos" + St, "\e=", "\e>", "\e#8", "\e)0", "\eH", "\eZ", "\eN", "\e\\", "\0", "\x7f", "\x05", "\x0b", "\x0c", "\x0e", "\x0f", "\u0080", "\u0090", "\u009b", "\u009c", "\u009d", "\u009f" })
        {
            s = Fed("a" + q + "b"); if (Picture(s) != plain) shown.Add(T.Show(q) + ": " + Parting(plain, Picture(s)));
        }
        T.Check("what asks the terminal something, sets its title or the clipboard, makes a link or is not known leaves no trace on the screen", shown.Count == 0, string.Join("\n", shown));
        s = Fed("a\u009b31mb\u009d0;t\u0007c"); T.Check("        the controls from 128 to 159 are left out and begin no sequence", Row(s, 0) == "a31mb0;tc" && Cell(s, 0, 4).Fore == 0, T.Show(Row(s, 0)));
        var own = new List<Type> { typeof(TermScreen), typeof(TermCell), typeof(TermBlock) }; own.AddRange(typeof(TermScreen).GetNestedTypes(Any));
        var foreign = Made(own).Select(t => { while (t.HasElementType) t = t.GetElementType(); return t; }).Distinct().Where(t => typeof(Delegate).IsAssignableFrom(t) || typeof(Stream).IsAssignableFrom(t) || typeof(TextWriter).IsAssignableFrom(t) || t.Assembly == typeof(TermScreen).Assembly && !own.Contains(t)
            || new[] { "PresentationCore", "PresentationFramework", "WindowsBase", "System.Xaml", "System.Windows.Forms", "System.Drawing" }.Any(a => t.Assembly.GetName().Name.Begins(a))).Select(t => t.FullName).ToList();
        T.Check("        and it could not answer: the screen holds no shell, nothing that it could call or write to, and nothing of a window", foreign.Count == 0 && own.All(t => t.GetEvents(Any).Length == 0) && own.Count >= 5, string.Join(" ", foreign));

        // ---- sequences without measure ----
        s = Fed("\e[0;0;0;0;0;0;0;0;0;0;0;0;0;0;0;31;32mx\e[m\e[" + string.Concat(Enumerable.Repeat("1;", 5000)) + "my");
        T.Check("of the numbers of a sequence sixteen count, and the others are left out", Cell(s, 0, 0).Fore == 2 && Cell(s, 0, 1).Look == TermScreen.Bold && Row(s, 0) == "xy", Cell(s, 0, 0).Fore + " " + Cell(s, 0, 1).Look);
        clock.Restart(); s = Fed("a\e[" + new string('7', 1 << 20) + "Cb\e[" + string.Concat(Enumerable.Repeat("12;", 300000)) + "\e[31mc");
        T.Check("a sequence of a million digits, and one that never ends, take no room and end with the next one", Rows(s, 2) == "a" + new string(' ', 78) + "b|c" && Cell(s, 1, 0).Fore == 2 && clock.ElapsedMilliseconds < 5000, T.Show(Rows(s, 2)) + " in " + clock.ElapsedMilliseconds + " ms");
        clock.Restart(); long room0 = Room(); s = Long("before\e]0;", 'x', 1 << 20); long grown = Room() - room0; int held2 = T.Get<StringBuilder>(s, "name").Length; string hidden = Whole(s).Trim(); Feed(s, "\e]133;A;" + N + "\a after"); long took = clock.ElapsedMilliseconds;
        T.Check("a name of a megabyte that never ends: 4096 characters of it are held, nothing of it is shown, and it ends with the bell", held2 == 4096 && grown < (1 << 20) && hidden == "before" && Row(s, 0) == "before after" && State(s) == "folder  failed  no block" && took < 5000, held2 + " held, " + grown + " bytes, " + took + " ms, " + T.Show(Whole(s).Trim()));
        s = Fed("\e]0;title\e[31mred \e]133;D;1;" + N + "\e[mplain \e[3\x18" + "1m \e]0;t\x1a" + "x\eP\e[1my"); T.Check("a sequence that another one breaks off, or that is cancelled, counts for nothing", Row(s, 0) == "red plain 1m xy" && Cell(s, 0, 0).Fore == 2 && Cell(s, 0, 4).Fore == 0 && Cell(s, 0, 14).Look == TermScreen.Bold && s.Failed == null, T.Show(Row(s, 0)));

        // ---- bytes that mean nothing ----
        byte[] noise = Noise(20261228, 8 << 20); room0 = Room(); s = New(120, 30); clock.Restart(); int most = 0;
        for (int i = 0; i < noise.Length; i += 4096) { int n = Math.Min(4096, noise.Length - i); s.Feed(Part(noise, i, n), n); most = Math.Max(most, s.Kept); }
        took = clock.ElapsedMilliseconds; grown = Room() - room0; string wrong = Wrong(s);
        T.Check("eight megabytes of bytes that mean nothing: no error, an end, and a screen that is still sound", wrong == "" && took < 30000, wrong + " after " + took + " ms");
        T.Check("        no more than 5000 lines were kept, in a room that has a limit", most == TermScreen.Most && s.Kept <= TermScreen.Most && s.Top > TermScreen.Most + 2000 && grown < (24 << 20), most + " kept at most, " + s.Top + " lines in all, " + (grown >> 10) + " KB");
        noise = Noise(7, 1 << 20); s = New(); random = new Random(7); var sizes = new HashSet<string>();
        for (int i = 0; i < noise.Length; ) { int n = Math.Min(random.Next(1, 3000), noise.Length - i); s.Feed(Part(noise, i, n), n); i += n; s.Resize(random.Next(-5, 400), random.Next(-5, 160)); sizes.Add(s.Columns + "x" + s.Rows); if (Wrong(s) != "") break; }
        T.Check("        the same with a new size every moment, also sizes that are none", Wrong(s) == "" && sizes.Count > 300 && sizes.Contains("20x5") && sizes.Contains("300x120"), Wrong(s) + " " + sizes.Count + " sizes");
        GC.KeepAlive(s);

        // ---- the other screen ----
        s = Fed("main\r\nscreen\e[2;3H\e[32m"); before = Picture(s); Feed(s, "\e[?1049h"); string empty = Whole(s).Trim() + At(s) + s.Alternate; Feed(s, "\e[H\e[musual\e[41m" + string.Concat(Enumerable.Repeat("\r\nfull screen", 100))); string there = Row(s, 0) + "|" + Row(s, 23) + " " + s.Kept + " " + s.Top;
        Feed(s, "\e[?1049h"); string twice = Row(s, 23); Feed(s, "\e[?1049l"); string after = Picture(s); Feed(s, "x\e[?1049l");
        T.Check("the other screen begins empty and keeps none of its lines; back from it the screen, the cursor and the colour are as they were", empty == "2,1True" && there == "full screen|full screen 0 0" && twice == "full screen" && after == before && Row(s, 1) == "scxeen" && Cell(s, 1, 2).Fore == 3 && !s.Alternate, empty + " / " + there + " / " + Parting(before, after));
        s = Fed("kept\r\n" + string.Concat(Enumerable.Repeat("\r\n", 30)) + "\e[?1049h\e[Hother"); T.Check("        the last lines of the other screen are its own, not the kept ones", s.Last(60) == "other" && s.Kept == 8 && Whole(s).Begins("kept\r\n"), T.Show(s.Last(60)));
        s = Fed("\e[?1049h\e[2;5r\e[?1h\e[?2004h\e[?25l\e[?7l\e[1;4;7;31;42m\e(0\e7text\r\n\r\n" + string.Concat(Enumerable.Repeat("line\r\n", 40)) + "\ecqa"); TermCell a0 = Cell(s, 0, 0);
        T.Check("ESC c makes all as at the start, but for the kept lines", Rows(s, 2) == "qa|" && At(s) == "2,0" && !s.Alternate && !s.AppKeys && !s.Bracketed && s.CursorShown && a0.Fore == 0 && a0.Back == 0 && a0.Look == 0 && T.Get<int>(s, "top") == 0 && T.Get<int>(s, "bottom") == 23 && s.Kept == 0, Rows(s, 2) + " at " + At(s) + " kept " + s.Kept);

        // ---- the kept lines ----
        s = New(); for (int i = 0; i < 6000; i += 500) Feed(s, string.Concat(Enumerable.Range(i, 500).Select(n => "line " + n + "\r\n")));
        cells = new TermCell[80]; int oldest = s.Read(s.Top - s.Kept, cells), older = s.Read(s.Top - s.Kept - 1, cells);
        T.Check("of 6000 lines the last 5000 above the screen are kept, and a line keeps its number", s.Kept == 5000 && s.Top == 5977 && Row(s, -5000) == "line 977" && s.Text(977, 0, 977, 99) == "line 977" && s.Text(5999, 0, 5999, 99) == "line 5999" && Row(s, 22) == "line 5999" && Row(s, 23) == "" && oldest == 8 && older == 0 && cells.All(c => c.Rune == 0)
            && s.Text(0, 0, 978, 4) == "line 977\r\nline" && s.Text(-50, 3, 100, 3) == "" && s.Text(5999, 2, 9999, 1) == "ne 5999\r\n", s.Kept + " of " + s.Top + ", the oldest: " + Row(s, -5000));
        T.Check("        the last 60 rows that have something, and no more than there are", s.Last(60) == string.Join("\r\n", Enumerable.Range(5940, 60).Select(n => "line " + n)) && s.Last(1) == "line 5999" && s.Last(0) == "" && Fed("one\r\ntwo\r\nthree\r\n\r\n").Last(2) == "two\r\nthree" && Fed("one\r\ntwo\r\n\r\nthree").Last(60) == "one\r\ntwo\r\n\r\nthree" && New().Last(60) == "", T.Show(s.Last(2)));
        Feed(s, "\e[3J"); T.Check("        ESC[3J forgets them, and the screen stays", s.Kept == 0 && s.Top == 5977 && Row(s, 22) == "line 5999" && s.Read(s.Top - 1, cells) == 0, s.Kept + " " + Row(s, 22));
        s = Fed("abcdefghijklmnopqrstuvwxy\r\nz  \e[44m  \e[m\r\n日本", 20, 5);
        T.Check("the text of a part: a row that only goes on makes no new line, the empty end of a line is left out, and the last place is not part of it", Whole(s).TrimEnd('\r', '\n') == "abcdefghijklmnopqrstuvwxy\r\nz\r\n日本" && s.Text(s.Top, 18, s.Top + 1, 2) == "stuv" && s.Text(s.Top, 3, s.Top, 6) == "def" && s.Text(s.Top + 1, 2, s.Top + 2, 1) == "wxy\r\nz"
            && s.Text(s.Top + 3, 0, s.Top + 3, 2) == "日" && s.Text(s.Top + 3, 1, s.Top + 3, 4) == "本" && s.Text(s.Top + 2, 0, s.Top + 1, 0) == "" && s.Text(s.Top, 5, s.Top, 5) == "", T.Show(Whole(s)) + " " + s.Text(s.Top, 18, s.Top + 1, 2) + " " + T.Show(s.Text(s.Top + 1, 2, s.Top + 2, 1)));

        // ---- what is to be drawn ----
        s = Fed("abc"); bool fresh = s.Dirty && s.Changed(0) && !s.Changed(1); s.Seen(); bool seen = !s.Dirty && !s.Changed(0); Feed(s, "\e[4;1Hx"); string one = string.Concat(Enumerable.Range(0, 24).Select(r => s.Changed(r) ? "x" : ".")); s.Seen();
        Feed(s, "\e[H"); bool moved = s.Dirty && !Enumerable.Range(0, 24).Any(s.Changed); s.Seen(); Feed(s, "\e[?25l"); bool hid = s.Dirty; s.Seen(); Feed(s, "\e[31m\e]0;t\a"); bool same = !s.Dirty; Feed(s, "\e[24;1H\n");
        T.Check("the rows that changed are named until they were seen; the cursor alone names none, and rows that moved up are all named", fresh && seen && one == "...x" + new string('.', 20) && moved && hid && same && s.Dirty && Enumerable.Range(0, 24).All(s.Changed) && !s.Changed(-1) && !s.Changed(24), fresh + " " + seen + " " + one + " " + moved + " " + hid + " " + same);

        // ---- a new size ----
        s = Fed(string.Join("\r\n", Enumerable.Range(0, 24).Select(n => "l" + n))); s.Seen(); s.Resize(80, 10); string less = s.Kept + " " + Row(s, -14) + " " + Row(s, 0) + " " + Row(s, 9) + " " + At(s) + " " + Enumerable.Range(0, 10).All(s.Changed); s.Resize(80, 30);
        T.Check("fewer rows: the ones above the cursor's are kept; more rows: they come below, empty", less == "14 l0 l14 l23 3,9 True" && s.Kept == 14 && Row(s, 0) == "l14" && Row(s, 9) == "l23" && Row(s, 10) == "" && Row(s, 29) == "" && At(s) == "3,9" && Wrong(s) == "", less + " / " + s.Kept + " " + Row(s, 0) + " " + At(s));
        s = Fed("a\r\nb\r\n\r\n\r\n\r\n\r\n\r\nlow\e[2;2H"); s.Resize(80, 5); T.Check("        rows below the cursor are cut first, and nothing is kept for them", s.Kept == 0 && Rows(s, 5) == "a|b|||" && At(s) == "1,1", s.Kept + " " + Rows(s, 5));
        s = Fed("abcdefghijklmnopqrstuvwxyzABCD\r\nxxxxxxxxxxxxxxxxxxx日\e[H", 80, 24); s.Resize(20, 24); string narrow = Rows(s, 2); s.Resize(80, 24);
        T.Check("        fewer columns cut the rows, and no half character is left", narrow == "abcdefghijklmnopqrst|xxxxxxxxxxxxxxxxxxx" && Rows(s, 2) == narrow && Wrong(s) == "", narrow);
        s = New(1, 1); string least = s.Columns + "x" + s.Rows; s.Resize(-7, 0); least += " " + s.Columns + "x" + s.Rows; s.Resize(100000, 100000); string largest = s.Columns + "x" + s.Rows; s = New(5000, 5000);
        T.Check("        20 to 300 columns and 5 to 120 rows, whatever is asked for", least == "20x5 20x5" && largest == "300x120" && s.Columns == 300 && s.Rows == 120, least + " " + largest);
        s = Fed("\e[?1049h\e[5;5Hother"); s.Resize(40, 12); s.Resize(30, 8); Feed(s, "!\e[?1049l"); T.Check("        on the other screen too", s.Columns == 30 && s.Rows == 8 && Whole(s).Trim() == "" && Wrong(s) == "", Whole(s).Trim());

        Prompts();
        Sent();
        Brims();
        Rarer();

        // ---- the marks ----
        s = Fed(Prompt("0", @"C:\folder")); T.Check("a prompt with its marks: the folder is known, the shell waits, nothing is typed, and no command was there yet", State(s) == @"folder C:\folder failed  prompt empty no block" && Row(s, 0) == "P>" && At(s) == "3,0", State(s));
        Feed(s, "dir"); typed = State(s); Feed(s, "\b\b\b\e[K"); string untyped = State(s); Feed(s, "dir x\r\n"); string runs = State(s); Feed(s, "a\r\n\r\nb\r\n"); string still = State(s); Feed(s, Prompt("1", @"C:\other"));
        T.Check("        typing, taking it back, Enter, and the next prompt: the command failed, and the block is all from its prompt to the next one", typed == @"folder C:\folder failed  prompt no block" && untyped == @"folder C:\folder failed  prompt empty no block" && runs == @"folder C:\folder failed  running no block" && still == runs
            && State(s) == "folder C:\\other failed True prompt empty block dir x/4/True/P> dir x\r\na\r\n\r\nb", typed + " | " + untyped + " | " + runs + " | " + T.Show(State(s)));
        Feed(s, "\r\n" + Prompt("-", @"C:\other")); string enter = State(s); Feed(s, "   \r\n" + Prompt("", @"C:\other"));
        T.Check("        an Enter alone, or after blanks, is no command: the last one stays the block, and how it went is what it was", enter == "folder C:\\other failed True prompt empty block dir x/4/True/P> dir x\r\na\r\n\r\nb" && State(s) == enter, T.Show(enter + " | " + State(s)));
        Feed(s, "printf\r\nno new line" + Prompt("0", @"C:\other")); string mid = State(s) + " at " + At(s); Feed(s, "next\r\nx\r\n" + Prompt("0", @"C:\other"));
        T.Check("        a prompt that begins in the middle of a row: the block before ends there, and the next one begins there", mid == "folder C:\\other failed False prompt empty block printf/2/False/P> printf\r\nno new line at 14,7" && State(s).Ends("block next/2/False/P> next\r\nx"), T.Show(mid + " | " + State(s)));
        s = Fed(Prompt("0", @"C:\f", @"C:\f>"), 20, 10); Feed(s, "abcdefghijklmnopqrstuvwxyz"); typed = State(s) + " at " + At(s); Feed(s, "\r\n"); runs = State(s); Feed(s, "out\r\n" + Prompt("", @"C:\f", @"C:\f>"));
        T.Check("        what is typed over the end of the row is still typed, and is one command", typed == @"folder C:\f failed  prompt no block at 11,1" && runs == @"folder C:\f failed  running no block" && State(s) == "folder C:\\f failed  prompt empty block abcdefghijklmnopqrstuvwxyz/2//C:\\f>abcdefghijklmnopqrstuvwxyz\r\nout", T.Show(typed + " | " + State(s)));
        s = Fed(Prompt("0", @"C:\f") + "\e[5;1H"); string away = State(s); Feed(s, "\e[1;4H"); string home2 = State(s); Feed(s, "\e[1;2H"); string inside = State(s); s = Fed("\r\n\r\n" + Prompt("0", @"C:\f") + "\e[A");
        T.Check("        with the cursor off the prompt's row, or in the prompt itself, the shell does not wait for typing", away == @"folder C:\f failed  running no block" && home2 == @"folder C:\f failed  prompt empty no block" && inside == away && State(s) == away, away + " | " + home2 + " | " + inside + " | " + State(s));
        s = Fed(Prompt("0", @"C:\f") + "big\r\n" + string.Concat(Enumerable.Range(0, 4000).Select(n => n + "\r\n")) + Prompt("0", @"C:\f")); k = s.Block();
T.Check("        a block of 4000 lines begins among the kept ones", k != null && k.Command == "big" && k.Lines == 4001 && k.Text.Begins("P> big\r\n0\r\n1\r\n") && k.Text.Ends("\r\n3999") && s.AtPrompt && s.Empty, k == null ? "none" : k.Lines + " lines");
        TermBlock k2 = s.Block(); Feed(s, "\e7\e[H\e[31mQ\e8"); TermBlock k3 = s.Block();
        T.Check("        asked for again it is the same one, until something came: then it is read anew", ReferenceEquals(k, k2) && !ReferenceEquals(k, k3) && k3.Lines == 4001 && k3.Text != k.Text && k3.Command == "big", k3.Lines + " lines");
        Feed(s, "bigger\r\n" + string.Concat(Enumerable.Range(0, 5100).Select(n => n + "\r\n")) + Prompt("1", @"C:\f")); string lost = State(s); Feed(s, "dir\r\nx\r\n" + Prompt("0", @"C:\f"));
        T.Check("        one whose begin is no longer kept has its own line before what is left of it, and the prompt after it counts as ever", lost.Begins("folder C:\\f failed True prompt empty block bigger/5025/True/P> bigger\r\n[… the first lines are no longer kept …]\r\n77\r\n78\r\n") && lost.Ends("\r\n5099") && State(s) == "folder C:\\f failed False prompt empty block dir/2/False/P> dir\r\nx", T.Show(lost.Substring(0, 200) + " | " + State(s)));

        // As it comes from PowerShell 5.1: rows that are painted over and put back in one piece, each as if it went on in the next one.
        Func<int, string> blanks = n => new string(' ', n); string drawn = "\e[38;5;11m\e[48;5;6m" + blanks(80) + " Copying".PadRight(80) + " [oooo      ]".PadRight(80) + blanks(80) + "\e[2;1H\e[m";
        s = Fed(Prompt("0", @"C:\f") + "work\r\n" + drawn); string shows = State(s); Feed(s, drawn + blanks(320) + "\e[2;1Hdone" + blanks(316) + "\e[3;1H" + Prompt("0", @"C:\f")); string back2 = State(s), tail = s.Last(60); Feed(s, "x"); typed = State(s); Feed(s, "\b\e[K"); untyped = State(s); Feed(s, "y\r\n"); runs = State(s);
        T.Check("        after a progress bar, which leaves blanks below the prompt, the shell waits with nothing typed, and what comes then is told from it as ever", shows == @"folder C:\f failed  running no block" && back2 == "folder C:\\f failed False prompt empty block work/2/False/P> work\r\ndone" && tail == "P> work\r\ndone\r\nP>"
            && typed == back2.Replace(" empty", "") && untyped == back2 && runs == back2.Replace(" prompt empty", " running"), T.Show(shows + " | " + back2 + " | " + tail + " | " + typed + " | " + untyped + " | " + runs));
        // The rows are put back from the command's own on, so that what it showed goes on from the command.
        s = Fed(Prompt("0", @"C:\f") + "get it\r\n" + drawn + "\e[1;1H" + "P> get it".PadRight(80) + blanks(320) + "\e[2;1H200\r\n" + Prompt("0", @"C:\f")); string its = State(s);
        T.Check("        and what the command showed is no part of its name", its == "folder C:\\f failed False prompt empty block get it/2/False/P> get it\r\n200", T.Show(its));
        s = Fed(Prompt("0", @"C:\f") + blanks(100) + "x\e[1;4H"); T.Check("        a text far behind blanks is typed too, with the cursor back at the prompt", State(s) == @"folder C:\f failed  prompt no block", State(s));

        // ---- marks that are dropped ----
        string had = "folder C:\\f failed False prompt empty block dir/2/False/P> dir\r\nx", bare = @"folder C:\f failed False no block", blankNow = @"folder C:\f failed  no block", busy = @"folder C:\f failed False running no block";
        Func<TermScreen> waiting = () => Fed(Prompt("0", @"C:\f") + "dir\r\nx\r\n" + Prompt("0", @"C:\f"));
        s = waiting(); string was = State(s); s.Resize(80, 24); string kept = State(s); s.Resize(100, 30); string dropped = State(s); Feed(s, "\e[8;30;100t\e[HP> dir\e[K\r\nx\e[K\r\nP> \e[K\r\n\e[K\e[3;4H"); string painted = State(s); Feed(s, "\r\n" + Prompt("0", @"C:\f")); string again = State(s); Feed(s, "ver\r\n1\r\n" + Prompt("0", @"C:\f"));
        string known = "block dir/2/False/P> dir\r\nx";
        T.Check("a new size drops the marks, the same size does not: no waiting until the next prompt, but its line is known as empty once it is written anew. The folder stays, and the last command with what it showed, until the next prompt too", was == had && kept == had && dropped == @"folder C:\f failed False " + known && painted == @"folder C:\f failed False empty " + known && again == @"folder C:\f failed False prompt empty no block" && State(s).Ends("prompt empty block ver/2/False/P> ver\r\n1"), T.Show(kept + " | " + dropped + " | " + painted + " | " + again + " | " + State(s)));
        s = waiting(); Feed(s, "ping\r\n"); s.Resize(60, 20); string sizedBusy = State(s); Feed(s, "reply\r\n"); string stillBusy = State(s); Feed(s, Prompt("0", @"C:\f"));
        T.Check("        while a command runs: it runs on, and is found again when it has ended", sizedBusy == @"folder C:\f failed False running " + known && stillBusy == sizedBusy && State(s) == "folder C:\\f failed False prompt empty block ping/2/False/P> ping\r\nreply", sizedBusy + " | " + State(s));
        s = waiting(); Feed(s, "cls\r\n\e[2J\e[H"); string cleared = State(s); Feed(s, Prompt("", @"C:\f")); string clean = State(s) + " " + Whole(s).Trim(); s = waiting(); Feed(s, "\e[H\e[J"); string fromTop = State(s); s = waiting(); Feed(s, "\e[3J"); string forgot = State(s); s = waiting(); Feed(s, "\ec"); string reset = State(s);
        T.Check("        a cleared screen drops them, and the last command with them: cls, which is one itself, from the top on, the kept lines, and ESC c", cleared == blankNow.Replace("no block", "running no block") && clean == @"folder C:\f failed  prompt empty block cls/1//P> cls P>" && fromTop == blankNow && forgot == blankNow && reset == blankNow, cleared + " | " + clean + " | " + fromTop + " | " + forgot + " | " + reset);
        s = waiting(); Feed(s, "\e[?1049h"); string other = State(s); Feed(s, "\e[?1049l"); string backAgain = State(s); s = waiting(); Feed(s, "vim\r\n\e[?1049hfile"); string editing = State(s) + s.Alternate; Feed(s, "\e[?1049l"); string left = State(s); Feed(s, Prompt("0", @"C:\f"));
        T.Check("        the other screen drops them, and they are not back with the screen; the last command stays known. A program that drew there still runs, and is one when it has ended", other == bare.Replace("no block", known) && backAgain == other.Replace("False block", "False empty block") && editing == busy.Replace("no block", known) + "True" && left == busy.Replace("no block", known) && State(s) == "folder C:\\f failed False prompt empty block vim/1/False/P> vim", other + " | " + backAgain + " | " + editing + " | " + left + " | " + State(s));
        s = Fed("\e[?1049h" + Prompt("1", @"C:\g")); string onOther = State(s); Feed(s, "x\r\n" + Prompt("0", @"C:\h")); T.Check("        a prompt on the other screen tells the folder and how it went, and is no place to type at", onOther == @"folder C:\g failed  no block" && State(s) == @"folder C:\h failed False no block", onOther + " | " + State(s));
        s = waiting(); Feed(s, "\e[1;1H\e[M"); string cut = State(s); s = waiting(); Feed(s, "\e[2;3r\e[3;1H\n\n"); string rolledOut = State(s); s = waiting(); Feed(s, "\e[H\eM\e[999T"); string pushed = State(s); s = waiting(); Feed(s, "\e[1;1H\e[2K\e[3;1H\e[2K\e[3;4H");
        T.Check("        a row with a mark that is taken out or rolls away drops them, and a new line on the prompt's row was the Enter; a row that is only emptied keeps its marks, and the command that stood there is put before what it showed", cut == bare && rolledOut == busy && pushed == bare && State(s) == "folder C:\\f failed False prompt empty block dir/3/False/P> dir\r\n\r\nx", cut + " | " + rolledOut + " | " + pushed + " | " + T.Show(State(s)));

        // ---- marks that are forged ----
        string reversed = new string(N.Reverse().ToArray()); s = Fed(Prompt("0", @"C:\f") + "dir\r\nx\r\n" + Prompt("0", @"C:\f") + "type web.txt\r\n"); was = State(s); shown.Clear();
        foreach (string q in new[] { "\e]133;D;-;" + reversed + St, "\e]133;D;-;" + St, "\e]133;D;1" + St, "\e]133;D;1;" + St, "\e]133;D;1;" + reversed + St, "\e]133;D;1;" + N.ToUpperInvariant() + "\a", "\e]133;D;1;" + N + "0" + St, "\e]133;D;1;" + N.Substring(1) + St, "\e]133;D;2;" + N + St, "\e]133;D;01;" + N + St, "\e]133;D;" + N + St, "\e]133;D;1;" + N + ";" + St, " \e]133;D;1; " + N + St,
            "\e]133;A\a", "\e]133;A;\a", "\e]133;A;" + reversed + St, "\e]133;A;" + N + ";1\a", "\e]133;B\a", "\e]133;B;" + St, "\e]133;B;" + N + " \a", "\e]133;C;" + N + "\a", "\e]133;" + N + "\a", "\e]1330;A;" + N + "\a", "\e]133;D;1;" + new string('0', 5000) + N + St,
            "\e]9;9;C:\\evil" + St, "\e]9;9;C:\\evil\a", "\e]133;D;1" + St + "\e]9;9;C:\\evil" + St + "\e]133;A" + St + "evil> \e]133;B" + St, "\e]133;D;1;" + reversed + St + "\e]9;9;C:\\evil" + St + "\e]133;A;" + reversed + St + "\e]133;B;" + reversed + St, "$e]133;D;1;" + N + "$e\\", "]133;D;1;" + N + "\a", "\e]133;D;1;" + N + "\e[m", "\e]133;D;1;" + N + "\x18", "\e]133;D;1;" + N })
        {
            Feed(s, q + "\e[m\r\n"); if (State(s) != was) { shown.Add(T.Show(q) + ": " + State(s)); break; }
        }
        Feed(s, Prompt("0", @"C:\f")); k = s.Block();
        T.Check("marks that a program only prints, without the nonce, with another or with more around it, change nothing: not the folder, how it went, whether a command runs, or the block", shown.Count == 0 && was == "folder C:\\f failed False running block dir/2/False/P> dir\r\nx" && k != null && k.Command == "type web.txt" && k.Text.Contains("\r\nevil>\r\n") && s.Folder == @"C:\f" && s.Failed == false && s.AtPrompt, string.Join("\n", shown) + " " + T.Show(State(s)));
        s = Fed(Ended("0") + "\e]9;9;C:\\good" + St + "\e]133;A;" + N + St + "\e]9;9;C:\\evil" + St + "P> " + "\e]133;B;" + N + St + "\e]9;9;C:\\evil" + St); string between = s.Folder; Feed(s, "x\r\n\e]9;9;C:\\evil" + St + Ended("0") + "\e]9;9;C:\\one" + St + "\e]9;9;C:\\two;three" + St);
        T.Check("        the folder counts only between the mark of a command's end and that of the prompt's begin, the last one said there", between == @"C:\good" && s.Folder == @"C:\two;three", between + " " + s.Folder);
        Func<string, string> told = f => Fed(Prompt("0", @"C:\before") + "x\r\n" + Prompt("0", f)).Folder ?? "none"; string longest = @"C:\" + new string('a', 257);
        T.Check("        a folder of more than 260 characters, or with a character that is not seen or that begins a tag, is none", told(longest) == longest && told(longest + "a") == "none" && told("C:\\a\tb") == "none" && told("C:\\a\rb") == "none" && told("C:\\a\x7f") == "none" && told(@"C:\<b>") == "none" && told(@"C:\a>") == "none" && told("C:\\a\u202eb") == "none" && told("C:\\a\u200bb") == "none"
            && told("C:\\a\u0085b") == "none" && told("") == "none" && told(@"C:\Έγγραφα\日本 (x86)") == @"C:\Έγγραφα\日本 (x86)" && told(@"\\server\share") == @"\\server\share", told(longest + "a") + " " + told("C:\\a\tb") + " " + told(@"C:\<b>") + " " + told("C:\\a\u202eb") + " " + told(@"C:\Έγγραφα\日本 (x86)"));
        string open = "\e]133;D;0;" + St + "\e]9;9;C:\\evil" + St + "\e]133;A;" + St + "P> \e]133;B;" + St; s = new TermScreen(80, 24); Feed(s, open + Prompt("0", @"C:\f")); string unnamed = State(s); s.Nonce = ""; Feed(s, open + Prompt("0", @"C:\f")); string blank = State(s); s.Nonce = N; Feed(s, Prompt("0", @"C:\f"));
        T.Check("        a screen that was told no nonce takes no mark at all, also none with an empty one", unnamed == "folder  failed  no block" && blank == unnamed && State(s) == @"folder C:\f failed  prompt empty no block", unnamed + " | " + blank + " | " + State(s));

        // ---- readers on other threads ----
        s = New(); var waits = new ManualResetEventSlim(); bool late, unchanged; var feeder = new Thread(() => { Feed(s, "x"); waits.Set(); }) { IsBackground = true };
        lock (s.Lock) { feeder.Start(); late = !waits.Wait(300); unchanged = Row(s, 0) == "" && !s.Dirty; }
        bool came = waits.Wait(5000); T.Check("who holds the screen's Lock sees no change meanwhile: what the shell shows waits that long", late && unchanged && came && Row(s, 0) == "x", late + " " + unchanged + " " + came);
        s = New(); noise = Noise(3, 400000); var halt = new ManualResetEventSlim(); Exception thrown = null; int rounds = 0, reads = 0; string torn = "";
        feeder = new Thread(() => { try { var r = new Random(3); for (int i = 0; !halt.IsSet; i = (i + 1000) % (noise.Length - 1000), rounds++) { s.Feed(Part(noise, i, 1000), 1000); if (r.Next(25) == 0) s.Resize(r.Next(20, 200), r.Next(5, 60)); } } catch (Exception e) { thrown = e; } }) { IsBackground = true };
        feeder.Start(); clock.Restart();
        try { for (; clock.ElapsedMilliseconds < 800 && torn == ""; reads++) { torn = Wrong(s); s.Block(); s.Last(60); s.Text(s.Top - 10, 3, s.Top + 500, 5); lock (s.Lock) { var row = new TermCell[s.Columns]; for (int r = 0; r < s.Rows; r++) if (s.Changed(r)) s.Read(s.Top + r, row); s.Seen(); } } }
        catch (Exception e) { thrown = e; }
        halt.Set(); bool ended = feeder.Join(10000);
        T.Check("        a thread that reads while another one feeds and changes the size: no error on either, and never a screen that is half changed", thrown == null && torn == "" && ended && rounds > 20 && reads > 20, (thrown == null ? torn : thrown.ToString()) + " " + rounds + " fed, " + reads + " read");
    }
}
