using System; using System.Collections.Generic; using System.Linq; using System.Text.RegularExpressions;
// The ` marks that an answer is shown without, and the ones that are part of it.
static class MarksChecks
{
    // The text as it is shown, with « and » around what is code.
    public static string Shown(string t, bool signs = true) { return string.Concat(new Marks(false).Read(t, false).Select(p => signs && p.Code ? "«" + t.Substring(p.From, p.To - p.From) + "»" : t.Substring(p.From, p.To - p.From))); }

    // rows: what the model wrote, and how it is shown
    static void All(Action<string, bool, object> check, string what, params string[][] rows)
    {
        var wrong = rows.Where(r => Shown(r[0]) != r[1]).Select(r => r[0] + " -> " + Shown(r[0])).ToArray();
        check(what, wrong.Length == 0, wrong.Length == 0 ? null : string.Join(" ;; ", wrong).Replace("\r", "\\r").Replace("\n", "\\n"));
    }
    static string[] R(string wrote, string shown) { return new[] { wrote, shown }; }
    static string[] Same(string t) { return new[] { t, t }; }

    // A text of random pieces, with many marks in it.
    static readonly string[] bits = { "`", "`", "`", "``", "```", "```", "\n```\n", "\n```ps\n", "\n> ", "\r\n", "\n", " ", " ", "dir", "a", "s", "Use ", "The x ", "\"", "(", ")", ". ", ": ", "\n- ", "1. ", "é", "用", ";" };
    public static string Any(Random r) { return string.Concat(Enumerable.Range(0, r.Next(3, 30)).Select(i => bits[r.Next(bits.Length)])); }

    public static void Run(Action<string, bool, object> check)
    {
        All(check, "a name or a bit of code in a sentence is shown without its ` marks", R("`dir /b`", "«dir /b»"), R("Use `dir /b` to list.", "Use «dir /b» to list."), R("The folder is `temp2`.", "The folder is «temp2»."), R("(`Remove-Item`), \"`x`\" and **`y`**.", "(«Remove-Item»), \"«x»\" and **«y»**."),
            R("Type `a`, `b` or `c`", "Type «a», «b» or «c»"), R("The `file`s here", "The «file»s here"), R("`x`\r\n`y`", "«x»\r\n«y»"), R("Press `Ctrl`+`C`.", "Press «Ctrl»+«C»."), R("`$env:PATH` or `echo \"hi\"`", "«$env:PATH» or «echo \"hi\"»"), R("使用`dir`命令，或`cls`。", "使用«dir»命令，或«cls»。"), R("Το `temp2`;", "Το «temp2»;"),
            R("- `-Recurse`: goes into the folders\n- `-File`: files only", "- «-Recurse»: goes into the folders\n- «-File»: files only"), R("| `dir` | lists |", "| «dir» | lists |"), R("you can use `dir` here.", "you can use «dir» here."), R("Step 1: Run `npm install`", "Step 1: Run «npm install»"), R("The sign `\"` ends it", "The sign «\"» ends it"), R("The line `if (a) {` begins it, `} else {` goes on.", "The line «if (a) {» begins it, «} else {» goes on."));
        All(check, "        also behind a title, a colon, an acronym and the sign of a list", R("PowerShell: `dir -Force`", "PowerShell: «dir -Force»"), R("**1. Use `netstat`**", "**1. Use «netstat»**"), R("URL: `http://a`, Node.js: `node a.js`", "URL: «http://a», Node.js: «node a.js»"), R("DNS problems go with `ipconfig /flushdns`", "DNS problems go with «ipconfig /flushdns»"), R("Two ways: use `copy a b /y` in cmd, or `cp a b`.", "Two ways: use «copy a b /y» in cmd, or «cp a b»."), R("1) close it (`exit`)", "1) close it («exit»)"), R("`gs` = `git status`", "«gs» = «git status»"), R("| a | -b | `c` |", "| a | -b | «c» |"), R("1.打开`cmd`", "1.打开«cmd»"), R("It looks for files in `C:\\T`.", "It looks for files in «C:\\T»."));
        All(check, "        two marks and more keep one that is in the code itself", R("Use ``a`tb`` here.", "Use «a`tb» here."), R("The sign is `` ` ``.", "The sign is «`»."), R("Use ``` `n ``` for a line.", "Use «`n» for a line."), R("Type ```dir```.", "Type «dir»."));
        All(check, "        a mark that stands for itself stays, and so do PowerShell's", Same("The sign ` goes last."), Same("The backtick (`) ends a line (`)."), Same("The sign (` ` `) marks code, three of them (` ``` `) a block."), Same("A \"`\" or a '`' does it."), R("Press Ctrl+` twice, then type `dir`. Ctrl+` closes it.", "Press Ctrl+` twice, then type «dir». Ctrl+` closes it."), Same("It has \"`n\" for a line, \"`t\" for a tab and \"`\"\" for a quote."),
            Same("Write it as `$5, with a backtick (`) in front."), Same("Remove-Item 'C:\\x\\report `[1`].pdf'"), Same("Write-Host \"The file is:`n`\"$path`\"\""), Same("In PowerShell type: git stash apply stash@`{0`}"), Same("Copy-Item a `\n  -Force `\n  -Verbose"), Same("For a new line in PowerShell use `n` in a text"), Same("Go to `cd C:\\Program` Files\\Git`."), Same("Press `Ctrl+` to open it, `Ctrl+J` to close it."));
        All(check, "        a command without marks around it keeps its own, whatever it is for", Same("kill `pidof nginx`"), Same("Stop it with kill `pidof nginx`."), Same("sudo apt purge linux-headers-`uname -r`"), Same("To remove them, run: docker rm `docker ps -aq`"), Same("At the prompt type: for /f \"usebackq\" %i in (`dir /b`) do @echo %i"), Same("for n in `cat list.txt`; do echo $n; done"),
            Same("SELECT `id`, `name` FROM `users`;"), Same("Take the names with SELECT `name` FROM `users`"), Same("CREATE TABLE `users` (\n  `id` INT,\n  `name` TEXT\n);"), Same("const s = `Hello ${name}`;"), Same("Write `Hello ${name}` there."), Same("Its key is set by `json:\"id\"` here."), R("Use console.log(`text`) there, not `print`.", "Use console.log(`text`) there, not «print»."), Same("Use docker stop `docker ps -q` for all."), Same("Stop it with kill -9 `pidof x`."), Same("In Git Bash, run eval \"`ssh-agent -s`\" first."), Same("|| x = f(/a/, `/com/host`, 6)"), Same("rm -r `cat list`"), Same("The folder is found with grep -l `cat words` and nothing else."));
        All(check, "        what is no clear pair stays, with the rest of its line", Same("Use `open, and no end"), Same("One `one\ntwo`"), Same("Type `cd ` and `dir`."), Same("Use `)a` and `g`"), Same("`"), Same("```"), Same(""), R("Use `)a` or `b`.\nThen `c`.", "Use `)a` or `b`.\nThen «c»."));
        All(check, "a block of code is shown without the lines that have only the marks and its language, and all else in it stays", R("See:\n```powershell\necho `x` ``y``\n```\nand `z`.", "See:\n«echo `x` ``y``»\nand «z»."), R("```\r\n  a\r\n\r\n  b\r\n```", "«  a\r\n\r\n  b»"),
            R("1. Do:\n   ```py\n   for x in y:\n       go(x)\n   ```\n2. Look", "1. Do:\n«   for x in y:\n       go(x)»\n2. Look"), R("> ```\n> dir\n> ```\n> Done", "«> dir»\n> Done"), R("- ```ps1\n  dir\n  ```\n- `b`", "- «\n  dir»\n- «b»"), R("````\n```\ndir\n```\n````\nEnd", "«```\ndir\n```»\nEnd"),
            R("So:\n```\n```py\nx\n```\n```\nThe `py` is its name.", "So:\n«```py\nx\n```»\nThe «py» is its name."), R("```c++\nint a;\n```\n\n```\nb\n```", "«int a;»\n\n«b»"), R("```powershell\ndir", "«dir»"));
        All(check, "        one that begins in another way is shown with its marks, and a text in Markdown with all of them", R("Run this: ```powershell\necho `x`\n```\nThen `x`.", "Run this: ```powershell\necho `x`\n```\nThen «x»."), Same("```yaml title=\"a\"\nb: c\n```"), R("Use `x`.\n```\n```\nThen `y`.", "Use «x».\n```\n```\nThen «y»."), Same("```markdown\n# A\n```\nnpm i\n```\n```\nThen `x`."));

        // Whatever is written: only marks go, and the lines around a block. And however it comes in pieces, it is shown like the whole.
        var r1 = new Random(1); string lost = null, other = null;
        for (int n = 0; n < 40000 && lost == null && other == null; n++)
        {
            string t = Any(r1); var once = Joined(new Marks(false).Read(t, false)); int at = 0;
            foreach (var p in once.Append(new Marks.Part { From = t.Length, To = t.Length })) { if (p.From < at || !Regex.IsMatch(t.Substring(at, p.From - at), "^(?:`+ ?| ?`+| ?`+`+ ?|(?:\r\n|\n)?[ >]*`{3,}[ >]*|[ >]*`{3,} *(?:\\.?[A-Za-z][^\\s`]*)? *(?:\r\n|\n)?(?:[ >]*`{3,}[ >]*)?)*$")) lost = t; at = p.To; }
            var marks = new Marks(false); var got = new List<Marks.Part>(); for (int i = 0; i < t.Length; ) { i = Math.Min(t.Length, i + r1.Next(1, 6)); got.AddRange(marks.Read(t.Substring(0, i), true)); }
            got.AddRange(marks.Read(t, false)); if (!Joined(got).SequenceEqual(once)) other = t;
        }
        check("        of any text only the marks and those lines are not shown", lost == null, lost == null ? null : lost.Replace("\r", "\\r").Replace("\n", "\\n") + " -> " + Shown(lost).Replace("\r", "\\r").Replace("\n", "\\n"));
        check("        and one that comes in pieces is shown as it is at once", other == null, other == null ? null : other.Replace("\r", "\\r").Replace("\n", "\\n"));
    }

    // Parts that follow each other and look the same, as one.
    static List<Marks.Part> Joined(IEnumerable<Marks.Part> parts)
    {
        var all = new List<Marks.Part>();
        foreach (var p in parts) if (all.Count > 0 && all[^1].To == p.From && all[^1].Code == p.Code) all[^1] = new Marks.Part { From = all[^1].From, To = p.To, Code = p.Code }; else all.Add(p);
        return all;
    }
}
