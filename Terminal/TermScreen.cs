using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// One place of the terminal's screen. Rune is the character there, 0 where nothing stands. A colour is 0 for the usual one,
// 1 to 256 for one of the palette, and from TermScreen.Own on it carries its own red, green and blue. Of the palette, 1 to 8
// are black, red, green, yellow, blue, magenta, cyan and white, 9 to 16 the bright ones of these, and TermScreen.Mixed tells
// the others. Look holds TermScreen.Bold and the like.
struct TermCell
{
    public int Rune, Fore, Back;
    public byte Look;
}

// A command that has ended, with what stood on the screen from its prompt to the next one.
sealed class TermBlock
{
    public string Command;      // what was typed at the prompt
    public string Text;         // the prompt's line with it, and all that came until the next prompt
    public int Lines;
    public bool? Failed;        // null: the shell does not say how it went, as cmd
}

// What a shell shows, as a screen of cells. It takes the bytes that a console without a window gives, UTF-8 text with escape
// sequences, and keeps the rows with their colours, the cursor, the 5000 lines that left the top last, and the other screen that
// full-screen programs draw on.
//
// It only reads. It knows no shell and no window, and it never answers: a sequence that asks the terminal something, that would
// set the title or the clipboard, or that makes a link is swallowed like every one that is not known here.
//
// Feed and Resize change it, all else reads, on any thread: each takes Lock by itself. A reader that needs several answers that
// fit together, such as the rows that changed and the cursor, holds Lock around them.
//
// Lines are numbered from the shell's start on, and a line keeps its number while it moves up: Top is the number of the screen's
// first row, and the Kept lines before it are the ones that left the top.
//
// The marks around the shell's prompt (their list is at TermSession.Command) say where the shell is, whether it waits, and where
// the last command began and ended. A mark counts only with the nonce of this shell. That keeps text which a program only prints,
// from a file or a web page, from passing for a mark. It does not guard against a program in the shell: that can read the nonce
// there. A mark stays with the line it came on, also when the line moves up. Where lines get lost or the text is laid out anew
// (a new size, a cleared screen, the other screen) all marks are dropped, and then nothing is said of the prompt until the next
// one. The last command stays known with a new size, since what it showed was read before, and one that runs then is found again by
// how its line reads.
//
// A shell shows its prompt also when no command ran: once more after Ctrl+C, PowerShell also with Ctrl+L, and cmd before each command
// of a loop or of a batch file. PowerShell says with the mark whether one ran. For cmd, and for the command that runs now, the one who
// writes to the shell says here what goes there (Sent).
sealed class TermScreen
{
    public const int Most = 5000;               // lines that are kept after they left the top of the screen
    public const int Own = 1 << 24;             // a colour from here on is this plus red * 65536 + green * 256 + blue
    public const byte Bold = 1, Underline = 2, Inverse = 4;
    public const byte Wide = 8, Tail = 16;      // a character that takes two places: the first one has Wide, the second one is its Tail
    const int LongestName = 4096, LongestFolder = 260, MostParts = 16, Highest = 9999, MostAhead = 1000;
    const int Plain = 0, Esc = 1, EscMore = 2, Csi = 3, Osc = 4, OscEnd = 5, Other = 6, OtherEnd = 7;       // where the reader is in a sequence
    const int Prompting = 1, Waiting = 2;       // by the marks: a prompt is being written, the shell waits for a line. 0: nothing yet
    // The line drawing set, for ` to ~.
    const string Boxes = "\u25c6\u2592\u2409\u240c\u240d\u240a\u00b0\u00b1\u2424\u240b\u2518\u2510\u250c\u2514\u253c\u23ba\u23bb\u2500\u23bc\u23bd\u251c\u2524\u2534\u252c\u2502\u2264\u2265\u03c0\u2260\u00a3\u00b7";

    public readonly object Lock = new object();
    // What the marks of this shell carry. Without it no mark counts. The session knows it from the shell's start on, so the one
    // who feeds can set it before each piece.
    public string Nonce { get; set; }

    sealed class Line
    {
        public TermCell[] Cells;
        public bool Joined;         // it goes on from the row above, which was full
    }

    struct Spot { public int X, Y; public TermCell Pen; public bool Boxes; }

    int cols, rows;
    Line[] main, other, grid;       // the screen, the other screen, and the one of the two that is written on
    readonly Line[] kept = new Line[Most];      // the lines above the screen, in a ring
    int first, count;               // the oldest of them, and how many there are
    long passed;                    // how many ever left the top
    long cleared;                   // the first line since the screen was cleared last
    int x, y, top, bottom;          // the cursor, and the rows that roll
    bool over;                      // the last place of the row is written, and the next character begins a new row
    bool edge;                      // it was so until a CR, and nothing came since
    int sweep = -1;                 // the row that comes next while the console writes all of them anew, from the first one on
    bool strayed;                   // a program gave the console another size than this one
    TermCell pen;                   // the colours and the look of what is written next
    bool boxes, wrap = true, shown = true, appKeys, bracketed;
    readonly Spot[] spot = new Spot[2];     // the cursor that was put aside, for each of the two screens
    bool[] changed;
    bool dirty;

    int state, need, code, least;   // the reader: where it is, and a character of several bytes that is not whole yet
    readonly int[] part = new int[MostParts];       // the numbers of a sequence
    int parts, lead, mid;
    bool some, bad;
    readonly StringBuilder name = new StringBuilder();
    bool tooLong;

    int phase;
    bool ended;                     // a command's end was marked, and the prompt's begin not yet: the folder is told in between
    bool entered;                   // a new line came while the cursor stood in what was typed at the prompt: the Enter
    bool ran;                       // the marks were dropped while a command ran
    long prompts;
    bool? failed;
    string folder;
    bool tells;                     // the shell says how a command went, as PowerShell, and so shows no prompt within one
    Line asked, prompt;             // the lines where the prompt of now begins, and where it ends
    int askedAt, typedAt;
    bool fresh;                     // the prompt's begin was marked, and nothing written since
    string words = "";              // the line that the prompt ends in, as it reads up to there
    int above, left;                // how many rows further down than the prompt's begin that one is, and the place in its row where it begins
    string heads = "";              // what stands in these rows, without the blanks

    // A command of the user's, from its prompt on.
    sealed class Order
    {
        public Line At, End;        // where its prompt begins, and the next one. At is null when that has to be looked for
        public int Column, EndColumn;
        public string Typed, Row, Heads;    // what was typed, the whole line with it, and what stands above that line, as of the prompt
        public int Above, Left;     // that line, as of the prompt
        public long Since = -1;     // its line is gone, by a cleared screen or as too much came since: all from this one on is what it showed
        public long Least = -1;     // its place was lost, as by a new size: it is this line or a later one. What reads the same above is older
        public bool? Went;
        public TermBlock Was;       // as it was read before a new size
    }
    Order now, last;                // the one that runs, from its Enter on, and the last one that ended. The same one, while a loop of cmd goes on

    bool told;                      // somebody says what goes to the shell
    bool mine, dropped;             // at the prompt of now that was an Enter, or a Ctrl+C
    bool late;                      // something was written since that Enter
    Line foot;                      // the last row of the line that it entered, while the cursor goes down to that from an upper one
    string entry;                   // the line that the Enter was for. Null: keys that are no letters were in it
    string given;                   // the line that was entered last, at the prompt or to a program, until a new line comes from there
    readonly List<string> ahead = new List<string>();       // the lines that went there before a prompt for them was seen. Null: keys that are no letters were in it
    readonly StringBuilder sent = new StringBuilder();      // and the one that has no Enter yet
    bool odd;
    long oddAt;                     // the prompt at which that began, 0 when a program had the keys

    long pieces, lostAt;            // how many came from the shell, and how many had come when the marks were lost
    long fed;                       // counts what changed the screen: the block that was asked for last is good until the next
    long blockAt = -1;
    TermBlock block;
    long goingAt = -1;
    TermBlock going;                // the same for the command that runs

    public TermScreen(int columns, int rows)
    {
        cols = Math.Max(20, Math.Min(300, columns));
        this.rows = Math.Max(5, Math.Min(120, rows));
        main = new Line[this.rows];
        other = new Line[this.rows];
        for (int r = 0; r < this.rows; r++) { main[r] = Fresh(); other[r] = Fresh(); }
        grid = main;
        bottom = this.rows - 1;
        changed = new bool[this.rows];
    }

    public int Columns { get { lock (Lock) return cols; } }
    public int Rows { get { lock (Lock) return rows; } }
    public long Top { get { lock (Lock) return passed; } }
    public int Kept { get { lock (Lock) return count; } }
    // A full-screen program draws on the other screen. The kept lines are not its own.
    public bool Alternate { get { lock (Lock) return grid == other; } }
    public int CursorX { get { lock (Lock) return x; } }
    public int CursorY { get { lock (Lock) return y; } }
    public bool CursorShown { get { lock (Lock) return shown; } }
    // A program asked for the arrow keys in their other form: ESC O A in place of ESC [ A.
    public bool AppKeys { get { lock (Lock) return appKeys; } }
    // A program asked for what is pasted to come between ESC [ 200 ~ and ESC [ 201 ~.
    public bool Bracketed { get { lock (Lock) return bracketed; } }

    // Whether anything is to be drawn anew since Seen was called: a row that Changed names, the cursor, or the lines moved up.
    public bool Dirty { get { lock (Lock) return dirty; } }
    public bool Changed(int row) { lock (Lock) return row >= 0 && row < rows && changed[row]; }
    public void Seen() { lock (Lock) { Array.Clear(changed, 0, changed.Length); dirty = false; } }
    // Whether a program gave the console another size since this was asked last, as mode con does. The size is the box's here, so the
    // console has to be told that one again.
    public bool Strayed() { lock (Lock) { bool was = strayed; strayed = false; return was; } }

    // The folder that the shell said it is in at its last prompt. Null when it did not say, or said what cannot be one.
    public string Folder { get { lock (Lock) return folder; } }
    // How the last command went. Null when the shell does not say, as cmd, before the first one, and after the screen was cleared.
    public bool? Failed { get { lock (Lock) return failed; } }
    // The shell waits for a line at a prompt that is marked, and the cursor stands in what is typed there.
    public bool AtPrompt { get { lock (Lock) return now == null && Typing(); } }
    // How many prompts were marked. What a program prints does not count: the marks have the shell's nonce.
    public long Prompts { get { lock (Lock) return prompts; } }
    // The marks of the last prompt were dropped, as by a new size, and no command ran then.
    public bool Lost { get { lock (Lock) return phase == Waiting && prompt == null && !ran; } }
    // And nothing is typed there yet. With its marks lost, the line of the cursor says so, once the shell has written something since:
    // it reads as the prompt did, and has no more. PowerShell can have its cursor further on in that line then.
    public bool Empty
    {
        get
        {
            lock (Lock)
            {
                Line at = prompt;
                int behind = typedAt, now = x + (over ? 1 : 0);
                if (Lost)
                {
                    long line, row;
                    int from;
                    if (pieces == lostAt || !Stands(out line, out from, out row, out behind) || now < behind) return false;
                    at = At(row);
                }
                else if (!Typing() || now != behind) return false;
                if (grid[y] != at) return false;
                // Below it stands nothing either. PowerShell has its search in the history there (Ctrl+R), and its menu of what fits:
                // what is typed then goes to those. Rows of blanks are left by the console where a progress bar was.
                for (int r = y + 1; r < rows; r++) if (!Spaces(grid[r], 0)) return false;
                return Spaces(at, behind);
            }
        }
    }
    // A command was started at the last prompt and has not ended: from the Enter on, or, where nobody says what goes to the shell, once
    // the cursor has left what is typed at the prompt. After the marks were dropped it says what was so then, until the next prompt.
    public bool Running { get { lock (Lock) return phase == Waiting && (prompt == null ? ran : now != null || !Typing()); } }

    // What the shell shows, as it comes. Bytes that are no UTF-8 become the sign for that.
    public void Feed(byte[] bytes, int length)
    {
        if (bytes == null) return;
        lock (Lock)
        {
            fed++;
            pieces++;
            for (int i = 0; i < length && i < bytes.Length; i++) Byte(bytes[i]);
        }
    }

    // A new size, 20 to 300 columns and 5 to 120 rows. The text is not laid out anew here: the console writes its screen once
    // more after it was told the size.
    public void Resize(int columns, int rows)
    {
        lock (Lock)
        {
            columns = Math.Max(20, Math.Min(300, columns));
            rows = Math.Max(5, Math.Min(120, rows));
            if (columns == cols && rows == this.rows) return;
            fed++;
            bool away = grid == other;
            // The row of the cursor stays on the screen. What has no room above it is kept, and what has none below it is lost.
            int mine = Math.Min(away ? spot[0].Y : y, this.rows - 1), off = Math.Max(0, mine - rows + 1);
            // The line of the command that runs goes up with that to the new first row at most. A size just before can have lost its place.
            if (!away && now != null && now.At == null) Find(now, passed + this.rows - 1);
            Forget(-1, off);
            for (int r = 0; r < off; r++) Keep(main[r]);
            cols = columns;
            var m = new Line[rows];
            var o = new Line[rows];
            for (int r = 0; r < rows; r++)
            {
                m[r] = off + r < this.rows ? Fit(main[off + r]) : Fresh();
                o[r] = r < this.rows ? Fit(other[r]) : Fresh();
            }
            main = m; other = o; grid = away ? other : main;
            this.rows = rows;
            if (away) { spot[0].Y = mine - off; y = Math.Min(y, rows - 1); } else y = mine - off;
            x = Math.Min(x, cols - 1);
            over = false; top = 0; bottom = rows - 1;
            changed = new bool[rows];
            All();
        }
    }

    // The cells of a line, by its number, into a row of the caller's. What the line does not have is empty. Says how many it has.
    public int Read(long line, TermCell[] to)
    {
        lock (Lock)
        {
            Line l = At(line);
            int n = l == null ? 0 : Math.Min(Math.Min(l.Cells.Length, cols), to.Length);
            if (n > 0) Array.Copy(l.Cells, to, n);
            if (n < to.Length) Array.Clear(to, n, to.Length - n);
            if (n > 0 && (to[n - 1].Look & Wide) != 0) to[n - 1] = new TermCell { Back = to[n - 1].Back };     // its tail has no room
            return n;
        }
    }

    // The text from a place up to another one, which is not part of it. Each line ends where its text ends, and a row that only
    // goes on from the one above makes no new line. A row that ends in blanks is a line of its own all the same: the console
    // writes rows that it puts back, as after a progress bar, in one piece, as if each went on in the next.
    public string Text(long from, int fromColumn, long to, int toColumn) { return Text(from, fromColumn, to, toColumn, 0, -1); }

    // begin, end: the rows from one to the other are known to be one line, whatever they end in, and the row behind them another one.
    string Text(long from, int fromColumn, long to, int toColumn, long begin, long end)
    {
        lock (Lock)
        {
            var b = new StringBuilder();
            if (from < passed - count) { from = passed - count; fromColumn = 0; }
            if (to > passed + rows - 1) { to = passed + rows - 1; toColumn = int.MaxValue; }
            for (long n = from; n <= to; n++)
            {
                Line l = At(n);
                bool on = n < to && (n >= begin && n < end || n != end && At(n + 1).Joined && !Loose(l));
                int i = n == from ? Math.Max(0, fromColumn) : 0, most = Math.Min(n == to ? toColumn : int.MaxValue, l.Cells.Length);
                if (!on) while (most > i && Space(l.Cells[most - 1])) most--;
                for (; i < most; i++)
                {
                    TermCell c = l.Cells[i];
                    if ((c.Look & Tail) != 0) continue;
                    if (c.Rune == 0) b.Append(' ');
                    else if (c.Rune < 0x10000) b.Append((char)c.Rune);
                    else b.Append(char.ConvertFromUtf32(c.Rune));
                }
                if (n < to && !on) b.Append("\r\n");
            }
            return b.ToString();
        }
    }

    // The last rows that have something, at most so many, and none from before the screen was cleared.
    public string Last(int most)
    {
        lock (Lock)
        {
            int last = rows - 1;
            while (last >= 0 && Spaces(grid[last], 0)) last--;
            long from = Math.Max(passed + last - most + 1, grid == other ? passed : Math.Max(cleared, passed - count));
            return passed + last < from ? "" : Text(from, 0, passed + last, int.MaxValue);
        }
    }

    // What goes to the shell, said before the shell has it: keys, a paste, or a command that is put.
    //
    // An Enter while the shell waits at its prompt is for the command there, and what is typed there is the command, as far as it is shown
    // by then. The marks may be lost by then, with a new size. The shell still waits where it did, so the prompt is the line of the
    // cursor. Or the cursor is in a box that a key opened at this prompt, as F7 does in cmd: its Enter is for the prompt too. Any other
    // Enter is for a prompt that is still to come, or for a program that asks something.
    public void Sent(string text)
    {
        lock (Lock)
        {
            told = true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool waits = phase == Waiting && (prompt == null ? !ran : Typing());
                if (c == '\r' || c == '\n' && (i == 0 || text[i - 1] != '\r'))
                {
                    given = odd ? null : Close(sent.ToString());
                    // PowerShell takes an Enter in a line that is not whole for a new row of it. Once that is given up, the next one enters.
                    bool anew = tells && entered && waits;
                    if ((!mine || anew) && (waits || odd && oddAt == prompts && phase == Waiting))
                    {
                        if (prompt == null) Regain();
                        mine = true; entry = given; dropped = entered = late = false; ahead.Clear();
                        if (waits) now = Begun();
                    }
                    else if (ahead.Count < MostAhead) ahead.Add(given);
                }
                else if (c == 3) { dropped = waits && !mine; given = odd ? null : Close(sent.ToString()); }
                else if (c >= ' ' && c != 127 && sent.Length < LongestName) { sent.Append(c); continue; }
                else if (c == 127 && !odd)
                {
                    int n = sent.Length;
                    if (n > 0) sent.Length -= n > 1 && char.IsLowSurrogate(sent[n - 1]) ? 2 : 1;
                    continue;
                }
                else if (c != '\n') { if (!odd) oddAt = waits ? prompts : 0; odd = true; continue; }
                sent.Clear(); odd = false;
            }
        }
    }

    // Whether the user entered what stands at the prompt of now. Where nobody says what goes to the shell, all of it counts. A line that
    // was sent before the prompt came is known by its text. With other keys in it nobody knows that: for PowerShell it counts then.
    bool ByUser(string typed)
    {
        if (mine || !told) return true;
        typed = Close(typed);
        int i = ahead.FindIndex(l => l == null ? tells : l == typed);
        if (i < 0) return false;
        entry = ahead[i];
        ahead.RemoveRange(0, i + 1);
        return mine = true;
    }

    static string Close(string line) { return line.Replace(" ", ""); }

    // The last command that ended and had something typed, from its prompt's line to the line before the next prompt. After a new
    // size it is still the one from before that. Null when there is none, or when it cannot be told any more where it began.
    // Asking again while nothing came costs nothing: it is the same answer.
    public TermBlock Block()
    {
        lock (Lock)
        {
            if (blockAt == fed) return block;
            blockAt = fed;
            return block = last == null ? null : last.Was ?? Shown(last, Number(last.End), last.EndColumn);
        }
    }

    // The command that runs now, from its prompt's line to the last row that has something. Null when none runs, or when it cannot
    // be told where it began.
    public TermBlock Going()
    {
        lock (Lock)
        {
            if (grid != main || !Running) return null;
            if (goingAt == fed) return going;
            goingAt = fed;
            int end = rows - 1;
            while (end > 0 && Spaces(grid[end], 0)) end--;
            Order o = now ?? (Covered() ? null : Begun());
            return going = o == null ? null : Shown(o, passed + end, int.MaxValue);
        }
    }

    // A command with what it showed, up to a place. When its own line is no longer there, or something was written over it, it is put before
    // the rest.
    TermBlock Shown(Order o, long to, int column)
    {
        // The row that the next prompt begins in is none of its own. The same command can be typed there again.
        if (o.At == null) Find(o, column == int.MaxValue ? to : to - 1);
        long from = o.At != null ? Number(o.At) : o.Since < 0 ? -1 : Math.Max(o.Since, passed - count), row = from;
        int behind;
        if (from < 0 || to < 0 || to < from && o.At != null) return null;
        bool whole = o.At != null && Reads(from + o.Above, o.Left, o.Row, out row, out behind);
        string text = whole ? Text(from, o.Column, to, column, from + o.Above, row) : to < row ? "" : Text(row, 0, to, column);
        if (!whole) text = o.Row + "\r\n" + (o.At == null && o.Since < from ? "[… the first lines are no longer kept …]\r\n" : "") + text;
        text = text.TrimEnd('\r', '\n', ' ');
        // The console has yet to write its screen once more. Its line can stand elsewhere then.
        if (pieces == lostAt && o.Least >= 0) o.At = null;
        return new TermBlock { Command = o.Typed, Text = text, Lines = Count(text), Failed = o.Went };
    }

    // After a new size the console writes its screen once more, and a command that ran then stands elsewhere: at the lowest line that reads
    // like its own, with nothing behind it, from this row up. What the console pushed off the top does not come again, and then nothing is
    // found. On a cleared screen only what came since counts.
    void Find(Order o, long from)
    {
        long line, row;
        int at, column;
        if (!Lies(from, Math.Max(Math.Max(o.Since, o.Least), passed - count), o.Row, true, out line, out at, out row, out column)) return;
        o.Above = at > 0 ? 0 : Heads(line, o.Heads);
        o.At = At(line - o.Above); o.Column = o.Left = at; o.Since = -1;
    }

    // Looks for a line that begins with this text, from a row up to another one. alone: nothing more stands in its last row. line, at: where
    // it begins. row, column: the place behind the text.
    //
    // A line begins at the left. But of rows that the console put back in one piece, as after a progress bar, it makes a single line, with
    // the blanks between them, and lays that out with a new size. So one can also begin further on, behind two blanks.
    bool Lies(long from, long to, string text, bool alone, out long line, out int at, out long row, out int column)
    {
        for (line = from; line >= to; line--)
        {
            Line l = At(line);
            for (at = 0; at < l.Cells.Length; at++)
            {
                if (at == 0 ? l.Joined && line > passed - count && !Loose(At(line - 1)) : Space(l.Cells[at]) || !Space(l.Cells[at - 1]) || at > 1 && !Space(l.Cells[at - 2])) continue;
                if (Reads(line, at, text, out row, out column) && (!alone || Spaces(At(row), column))) return true;
            }
        }
        at = column = 0; row = -1;
        return false;
    }

    // How many rows above this one are the prompt's other lines. In another width they take more rows or fewer, so it is told by what stands
    // there. 0 when that is something else.
    int Heads(long line, string text)
    {
        int left = text.Length;
        for (int n = 1; left > 0 && At(line - n) != null; n++)
        {
            string row = Close(Text(line - n, 0, line - n, int.MaxValue));
            left -= row.Length;
            if (left < 0 || string.CompareOrdinal(text, left, row, 0, row.Length) != 0) break;
            if (left == 0) return n;
        }
        return 0;
    }

    // Whether this text stands here, also over several rows. row, column: the place behind it, or the row in which it goes on differently.
    bool Reads(long line, int from, string text, out long row, out int column)
    {
        row = line; column = from;
        for (int i = 0; i < text.Length; )
        {
            Line l = At(row);
            if (l == null) return false;
            if (column >= l.Cells.Length)
            {
                row++; column = 0;
                if (row >= passed + rows || !At(row).Joined) return false;
                continue;
            }
            TermCell c = l.Cells[column++];
            if ((c.Look & Tail) != 0) continue;
            string s = c.Rune == 0 ? " " : char.ConvertFromUtf32(c.Rune);
            if (string.CompareOrdinal(text, i, s, 0, s.Length) != 0) return false;
            i += s.Length;
        }
        return true;
    }

    // Whether the line of the cursor begins as the prompt of now did, and where that is and ends. While the marks are lost, a row may not be
    // known to go on from the one above. That one is full then.
    bool Stands(out long line, out int at, out long row, out int column)
    {
        line = row = -1; at = column = 0;
        if (grid != main || words.Length == 0) return false;
        for (long n = passed + y; ; n--)
        {
            if (Lies(n, n, words, false, out line, out at, out row, out column)) return true;
            if (n == passed - count || !At(n).Joined && !Filled(At(n - 1))) return false;
        }
    }

    // The prompt of now, whose marks are lost, is found again there.
    void Regain()
    {
        long line, row;
        int at, column;
        if (!Stands(out line, out at, out row, out column)) return;
        above = at > 0 ? 0 : Heads(line, heads); left = at;
        prompt = At(row); typedAt = column;
        asked = At(line - above); askedAt = at;
        for (long n = line + 1; n <= passed + y; n++) At(n).Joined = true;
    }

    // Whether something was written over the prompt of now, as PowerShell does with a progress bar near the top of the screen.
    bool Covered()
    {
        long a = Number(asked), row;
        int column;
        return a < 0 || !Reads(a + above, left, words, out row, out column);
    }

    static int Count(string text)
    {
        int lines = text.Length == 0 ? 0 : 1;
        foreach (char c in text) if (c == '\n') lines++;
        return lines;
    }

    // The red, green and blue of a colour of the palette after the sixteen with a name, as one number, red * 65536 + green * 256
    // + blue. The index is the one of the sequences, a cell's colour less one: 16 to 231 are mixed in six steps of each, 232 to
    // 255 are greys.
    public static int Mixed(int index)
    {
        if (index >= 232) { int grey = 8 + (Math.Min(index, 255) - 232) * 10; return grey << 16 | grey << 8 | grey; }
        int i = Math.Max(0, index - 16), r = i / 36, g = i / 6 % 6, b = i % 6;
        return (r == 0 ? 0 : 55 + r * 40) << 16 | (g == 0 ? 0 : 55 + g * 40) << 8 | (b == 0 ? 0 : 55 + b * 40);
    }

    // ---- lines ----

    Line Fresh() { return new Line { Cells = new TermCell[cols] }; }

    // A new row, in the colour that is behind the writing now.
    Line Blank()
    {
        Line l = Fresh();
        if (pen.Back != 0) Array.Fill(l.Cells, new TermCell { Back = pen.Back });
        return l;
    }

    static bool Full(TermCell c) { return c.Rune != 0 || c.Back != 0 || c.Look != 0; }

    bool Filled(Line l) { return l.Cells.Length >= cols && Full(l.Cells[cols - 1]); }

    static bool Space(TermCell c) { return c.Rune == 0 || c.Rune == ' '; }

    static bool Spaces(Line l, int from)
    {
        for (int i = from; i < l.Cells.Length; i++) if (!Space(l.Cells[i])) return false;
        return true;
    }

    // Ends in blanks. One alone can be a wide character that had no room.
    static bool Loose(Line l) { return l.Cells.Length > 1 && Spaces(l, l.Cells.Length - 2); }

    // A row of the screen in the width of now.
    Line Fit(Line l)
    {
        if (l.Cells.Length != cols) { Array.Resize(ref l.Cells, cols); Mend(l); }
        return l;
    }

    Line At(long line)
    {
        long r = line - passed;
        return r >= 0 && r < rows ? grid[r] : r < 0 && r >= -count ? kept[(first + count + r) % Most] : null;
    }

    // The number of a line, or -1 for one that is neither on the screen nor kept.
    long Number(Line l)
    {
        if (l == null || grid != main) return -1;
        int r = Array.IndexOf(main, l);
        if (r >= 0) return passed + r;
        for (int i = count - 1; i >= 0; i--) if (kept[(first + i) % Most] == l) return passed - count + i;
        return -1;
    }

    // A line leaves the top and is kept, without the empty places at its end. With 5000 kept the oldest one goes.
    void Keep(Line l)
    {
        int n = l.Cells.Length;
        while (n > 0 && !Full(l.Cells[n - 1])) n--;
        if (n < l.Cells.Length) Array.Resize(ref l.Cells, n);
        if (count == Most)
        {
            // Of a command whose line goes with it, the rest counts.
            if (now != null && now.At == kept[first]) { now.At = null; now.Since = 0; }
            if (last != null && last.At == kept[first]) { last.At = null; last.Since = 0; }
            kept[first] = l; first = (first + 1) % Most;
        }
        else kept[(first + count++) % Most] = l;
        passed++;
    }

    // Whether a mark stands on this line.
    bool Marked(Line l) { return l == asked || l == prompt || now != null && l == now.At || last != null && last.Was == null && (l == last.At || l == last.End); }

    void All() { Array.Fill(changed, true); dirty = true; }

    // Moves the rows from..to up by n, or down by -n. What falls out at the top is kept when it is the top of the screen itself
    // that rolls, and is lost otherwise. A line that is lost with a mark on it takes all marks along.
    void Roll(int from, int to, int n, bool keep)
    {
        int size = to - from + 1, by = Math.Min(Math.Abs(n), size);
        bool lost = false;
        if (size <= 0 || by == 0) return;
        if (n > 0)
        {
            for (int i = 0; i < by; i++)
            {
                if (keep && grid == main && from == 0) Keep(grid[i]);
                else lost |= Marked(grid[from + i]);
            }
            Array.Copy(grid, from + by, grid, from, size - by);
            for (int i = to - by + 1; i <= to; i++) grid[i] = Blank();
        }
        else
        {
            for (int i = 0; i < by; i++) lost |= Marked(grid[to - i]);
            Array.Copy(grid, from, grid, from + by, size - by);
            for (int i = from; i < from + by; i++) grid[i] = Blank();
        }
        if (lost) { Forget(); now = last = null; }
        for (int r = from; r <= to; r++) changed[r] = true;
        dirty = true;
    }

    // A character of two places must not be left as a half.
    void Unpair(Line l, int i)
    {
        if (i < 0 || i >= l.Cells.Length) return;
        if ((l.Cells[i].Look & Tail) != 0 && i > 0) l.Cells[i - 1] = new TermCell { Back = l.Cells[i - 1].Back };
        if ((l.Cells[i].Look & Wide) != 0 && i + 1 < l.Cells.Length) l.Cells[i + 1] = new TermCell { Back = l.Cells[i + 1].Back };
    }

    // The same for a whole row, after its places moved.
    void Mend(Line l)
    {
        TermCell[] c = l.Cells;
        for (int i = 0; i < c.Length; i++)
        {
            if ((c[i].Look & Wide) != 0 && (i + 1 >= c.Length || (c[i + 1].Look & Tail) == 0)) c[i] = new TermCell { Back = c[i].Back };
            else if ((c[i].Look & Tail) != 0 && (i == 0 || (c[i - 1].Look & Wide) == 0)) c[i] = new TermCell { Back = c[i].Back };
        }
    }

    // Empties the places from..to of a row, the last one not, in the colour that is behind the writing now.
    void Erase(int row, int from, int to)
    {
        Line l = grid[row];
        from = Math.Max(0, from); to = Math.Min(cols, to);
        if (from >= to) return;
        Unpair(l, from); Unpair(l, to - 1);
        Array.Fill(l.Cells, new TermCell { Back = pen.Back }, from, to - from);
        if (to - from == cols) l.Joined = false;
        Wrote(row);
    }

    void Wrote(int row) { changed[row] = dirty = late = true; foot = null; }

    // Empties a whole row for good. Says whether a mark stood on it.
    bool Wipe(int row)
    {
        Erase(row, 0, cols);
        return Marked(grid[row]);
    }

    // ---- the cursor ----

    void Go(int column, int row)
    {
        int was = y;
        x = Math.Max(0, Math.Min(cols - 1, column));
        y = Math.Max(0, Math.Min(rows - 1, row));
        over = edge = false; dirty = true;
        if (x == 0 && y == 0) sweep = 0; else if (y != was) sweep = -1;
        // The Enter in an upper row of a long line, in cmd: the console can go to the row below that line in place of a new line.
        if (column != 0 || !mine || entered || late || tells || now == null || phase != Waiting || grid != main) return;
        int end = Array.IndexOf(main, Foot(now));
        if (end >= 0 && y > end) { entered = true; grid[y].Joined = false; }
    }

    // The console has written all rows anew. When the line of the command that runs is not among them any more, a program cleared the
    // screen with no sequence for that, as Console.Clear does in .NET: all from the first row on came since.
    void Swept()
    {
        sweep = -1;
        if (grid != main || phase != Waiting || !entered && !mine || now == null || now.At == null || Foot(now) != null) return;
        cleared = passed;
        Forget(passed);
    }

    // One row down, and at the last of the rows that roll they roll. Says whether the cursor is on a new row then.
    bool Down()
    {
        // On its way from an upper row of what was entered, the rows below stay a part of that.
        bool within = foot != null && Array.IndexOf(grid, foot) > y;
        over = edge = false; dirty = true;
        if (y == sweep) sweep++;
        if (y == bottom) Roll(top, bottom, 1, true);
        else if (y < rows - 1) y++;
        else return false;
        if (!within) grid[y].Joined = false;
        return true;
    }

    // A new line from the shell. One that comes while the cursor stands on a row of what is typed at the prompt is the Enter there:
    // the shell goes to the begin of the row first. The console also sends one where a long line goes on in the next row.
    //
    // When what is typed just fills its row, the console has its own cursor in the next one by then, and does not say so. Its new line for the
    // Enter goes on from there, so it is two here. Near the bottom, where the rows move up with it, it says more: at the last row but one
    // that is so only without a CR, and at the last one never. What a program writes has nothing of this.
    void NewLine()
    {
        bool on = false, full = over && y < bottom || edge && y < bottom - 1, typed = false;
        if (phase == Waiting && !entered && Typing(true))
        {
            on = Filled(grid[y]) && GoesOn();
            if (!on)
            {
                // At the Enter it may not have been shown as a whole yet. What was, stays: a program can have written over it by now.
                Order o = Settled() ? null : Begun(false, true);
                if (o != null) now = o;
                typed = now != null && (mine || !told);
                entered = now != null || !told;
                foot = typed ? Foot(now) : null;
            }
        }
        if (full && !on && (typed || Answer())) { x = 0; Down(); }
        given = null;
        Down();
        if (on) grid[y].Joined = true;
    }

    // Whether the row of the cursor ends in what the user entered last: an answer to a program, or a line that Ctrl+C ended.
    bool Answer()
    {
        string row = string.IsNullOrEmpty(given) ? "" : Close(Text(passed + y, 0, passed + y, int.MaxValue));
        return row.Length > 0 && (row.EndsWith(given, StringComparison.Ordinal) || given.EndsWith(row, StringComparison.Ordinal));
    }

    // Whether the command that runs is known as the user typed it, or cannot be known better than it is, as the prompt was written over.
    // With keys in it that are no letters, a line of cmd is known as long as nothing was written since the Enter. In PowerShell a line that
    // was not whole can be changed after that, so there it has to stand as it was.
    bool Settled()
    {
        if (now == null) return false;
        return mine && (entry == null ? !tells && !late : Close(now.Typed) == entry && (!tells || Foot(now, true) != null)) || Covered();
    }

    // The last row of a command's own line, as long as that stands as it was entered. alone: and nothing more behind it.
    Line Foot(Order o, bool alone = false)
    {
        long from = Number(o.At), row;
        int column;
        return from >= 0 && Reads(from + o.Above, o.Left, o.Row, out row, out column) && (!alone || Spaces(At(row), column)) ? At(row) : null;
    }

    // Whether what is typed at the prompt goes on below a row that is full: the user did not press Enter yet, or more of it was sent than
    // stands here.
    bool GoesOn()
    {
        string typed = Typed(passed + y);
        return told && typed.Length > 0 && (More(typed) || !mine && (sent.Length > 0 || odd));
    }

    // Whether a line was entered for the prompt of now that begins with this and has more.
    bool More(string typed)
    {
        typed = Close(typed);
        Predicate<string> more = l => l != null && l.Length > typed.Length && l.StartsWith(typed, StringComparison.Ordinal);
        return mine ? more(entry) : ahead.Exists(more);
    }

    // What is typed at the prompt of now, down to a row.
    string Typed(long to) { return Text(Number(prompt), typedAt, to, int.MaxValue, 0, to).Trim(); }

    void Up()
    {
        over = edge = false; dirty = true;
        if (y == top) Roll(top, bottom, -1, false);
        else if (y > 0) y--;
    }

    void Save()
    {
        spot[grid == other ? 1 : 0] = new Spot { X = x, Y = y, Pen = pen, Boxes = boxes };
    }

    void Restore()
    {
        Spot s = spot[grid == other ? 1 : 0];
        pen = s.Pen; boxes = s.Boxes;
        Go(s.X, s.Y);
    }

    // To the other screen, which begins empty, or back to the screen as it was.
    void Switch(bool away)
    {
        if (away == (grid == other)) return;
        if (away)
        {
            Forget();
            Save();
            grid = other;
            for (int r = 0; r < rows; r++) other[r] = Fresh();
        }
        else
        {
            grid = main;
            Restore();
        }
        top = 0; bottom = rows - 1; over = false;
        All();
    }

    // All as at the start, but for the kept lines.
    void Reset()
    {
        grid = main;
        pen = new TermCell();
        for (int r = 0; r < rows; r++) { main[r] = Fresh(); other[r] = Fresh(); }
        spot[0] = spot[1] = new Spot();
        boxes = false; wrap = true; shown = true; appKeys = false; bracketed = false;
        top = 0; bottom = rows - 1;
        Go(0, 0);
        cleared = passed;
        Forget(passed);
        All();
    }

    // ---- the reader ----

    // UTF-8 to characters, one byte at a time: a piece may end in the middle of a character.
    void Byte(byte b)
    {
        if (need > 0)
        {
            if ((b & 0xC0) == 0x80)
            {
                code = code << 6 | b & 0x3F;
                if (--need == 0) Take(code < least || code > 0x10FFFF || code >= 0xD800 && code <= 0xDFFF ? 0xFFFD : code);
                return;
            }
            need = 0;
            Take(0xFFFD);
        }
        if (b < 0x80) Take(b);
        else if (b >= 0xC2 && b <= 0xDF) { need = 1; code = b & 0x1F; least = 0x80; }
        else if (b >= 0xE0 && b <= 0xEF) { need = 2; code = b & 0x0F; least = 0x800; }
        else if (b >= 0xF0 && b <= 0xF4) { need = 3; code = b & 0x07; least = 0x10000; }
        else Take(0xFFFD);
    }

    // One character. Nothing is put aside but the numbers of a sequence and the first 4096 characters of a name, so whatever
    // comes, and however much of it, this needs no more room and comes to an end.
    void Take(int c)
    {
        if (state == Osc || state == Other)
        {
            if (c == 27) state = state == Osc ? OscEnd : OtherEnd;
            else if (c == 0x18 || c == 0x1A) state = Plain;
            else if (state == Other) return;
            else if (c == 7) { state = Plain; Named(); }
            else if (name.Length >= LongestName) tooLong = true;
            else if (c < 0x10000) name.Append((char)c);
            else name.Append(char.ConvertFromUtf32(c));
            return;
        }
        if (state == OscEnd || state == OtherEnd)
        {
            bool named = state == OscEnd;
            state = Plain;
            if (c == '\\') { if (named) Named(); return; }
            // It was broken off, and nothing of it counts. What broke it off begins a sequence of its own.
            state = Esc;
        }
        if (c < 32)
        {
            if (c == 27) state = Esc;
            else if (c == 0x18 || c == 0x1A) state = Plain;
            else Control(c);
            return;
        }
        if (c == 127) return;
        switch (state)
        {
            case Plain:
                // The controls from 128 to 159 are left out. None of them begins a sequence here.
                if (c < 0x80 || c > 0x9F) Show(c);
                break;
            case Esc:
                if (c >= ' ' && c <= '/') { mid = c; state = EscMore; }
                else { state = Plain; Escape(c); }
                break;
            case EscMore:
                if (c >= ' ' && c <= '/') mid = 0;
                else { state = Plain; if (mid == '(' && c < 127) boxes = c == '0'; }
                break;
            case Csi:
                if (c >= '0' && c <= '9')
                {
                    if (mid != 0) bad = true;
                    else if (parts < MostParts) part[parts] = Math.Min(Highest, part[parts] * 10 + c - '0');
                    some = true;
                }
                else if (c == ';') { if (mid != 0) bad = true; else if (parts < MostParts) parts++; some = true; }
                else if (c == ':') bad = true;
                else if (c >= '<' && c <= '?') { if (some || lead != 0 || mid != 0) bad = true; else lead = c; }
                else if (c >= ' ' && c <= '/') { if (mid != 0) bad = true; mid = c; }
                else if (c >= '@' && c <= '~') { state = Plain; if (!bad) Sequence(c); }
                // Anything else has no place in a sequence and is left out.
                break;
        }
    }

    void Control(int c)
    {
        switch (c)
        {
            case 8: over = edge = false; if (x > 0) x--; dirty = true; break;
            case 9: Go(Math.Min(cols - 1, (x / 8 + 1) * 8), y); break;
            case 10: NewLine(); break;
            case 13: edge |= over; x = 0; over = false; dirty = true; break;
            // The bell makes no sound here, and the others do nothing.
        }
    }

    void Escape(int c)
    {
        switch (c)
        {
            case '[': state = Csi; Array.Clear(part, 0, MostParts); parts = lead = mid = 0; some = bad = false; break;
            case ']': state = Osc; name.Clear(); tooLong = false; break;
            // Texts for the terminal itself, which this one does not read: to their end, they are left out.
            case 'P': case 'X': case '^': case '_': state = Other; break;
            case '7': Save(); break;
            case '8': Restore(); break;
            case 'D': NewLine(); break;
            case 'E': x = 0; NewLine(); break;
            case 'M': Up(); break;
            case 'c': Reset(); break;
        }
    }

    // A sequence of numbers has ended with this letter. One with a sign after the numbers is none that is known here.
    void Sequence(int c)
    {
        if (mid != 0) return;
        int n = some ? Math.Min(parts + 1, MostParts) : 0;
        if (lead == '?')
        {
            if (c == 'h' || c == 'l') for (int i = 0; i < n; i++) Mode(part[i], c == 'h');
            return;
        }
        if (lead != 0) return;
        // A count or a place: 1 when it is left out. No count goes further than the screen.
        int a = n > 0 && part[0] > 0 ? part[0] : 1, b = n > 1 && part[1] > 0 ? part[1] : 1, how = n > 0 ? part[0] : 0;
        bool lost = false;
        Line l = grid[y];
        switch (c)
        {
            case 'A': Go(x, Math.Max(y - a, y >= top ? top : 0)); break;
            case 'B': Go(x, Math.Min(y + a, y <= bottom ? bottom : rows - 1)); break;
            case 'C': Go(x + a, y); break;
            case 'D': Go(x - a, y); break;
            case 'E': Go(0, Math.Min(y + a, y <= bottom ? bottom : rows - 1)); break;
            case 'F': Go(0, Math.Max(y - a, y >= top ? top : 0)); break;
            case 'G': Go(a - 1, y); break;
            case 'H': case 'f': Go(b - 1, a - 1); break;
            case 'd': Go(x, a - 1); break;
            case 'J':
                // 0: from the cursor to the end, 1: from the begin to the cursor, 2: the screen, 3: the kept lines.
                if (how == 0)
                {
                    if (x == 0) lost = Wipe(y); else Erase(y, x, cols);
                    for (int r = y + 1; r < rows; r++) lost |= Wipe(r);
                }
                else if (how == 1)
                {
                    for (int r = 0; r < y; r++) lost |= Wipe(r);
                    Erase(y, 0, x + 1);
                }
                else if (how == 2) { for (int r = 0; r < rows; r++) Wipe(r); lost = true; }
                else if (how == 3) { Array.Clear(kept, 0, Most); first = count = 0; lost = true; dirty = true; }
                if (grid == main && (how == 2 || how == 0 && x == 0 && y == 0)) cleared = passed;
                if (lost) Forget(how == 0 ? passed + y : passed);
                break;
            case 'K':
                if (how == 0) { Erase(y, x, cols); if (y == sweep && y == rows - 1) Swept(); }
                else if (how == 1) Erase(y, 0, x + 1);
                else if (how == 2) Erase(y, 0, cols);
                break;
            case 'X': Erase(y, x, x + Math.Min(a, cols)); break;
            case 'L': if (y >= top && y <= bottom) { Roll(y, bottom, -a, false); x = 0; over = false; } break;
            case 'M': if (y >= top && y <= bottom) { Roll(y, bottom, a, false); x = 0; over = false; } break;
            case '@':
                a = Math.Min(a, cols - x);
                Unpair(l, x);
                Array.Copy(l.Cells, x, l.Cells, x + a, cols - x - a);
                Array.Fill(l.Cells, new TermCell { Back = pen.Back }, x, a);
                Mend(l);
                Wrote(y);
                break;
            case 'P':
                a = Math.Min(a, cols - x);
                Array.Copy(l.Cells, x + a, l.Cells, x, cols - x - a);
                Array.Fill(l.Cells, new TermCell { Back = pen.Back }, cols - a, a);
                Mend(l);
                Wrote(y);
                break;
            case 'S': Roll(top, bottom, a, true); break;
            case 'T': Roll(top, bottom, -a, false); break;
            case 'r':
                // The rows that roll, from the first to the last one. Rows that are not there, or in the wrong order: nothing changes.
                int last = n > 1 && part[1] > 0 ? part[1] : rows;
                if (a < last && last <= rows) { top = a - 1; bottom = last - 1; Go(0, 0); }
                break;
            case 's': Save(); break;
            case 't':
                // 8: the rows and columns that the console has now. When they are not the ones here, all that comes is laid out for others.
                if (how == 8 && n > 2 && grid == main && (part[1] != rows || part[2] != cols)) { Forget(); strayed = true; }
                break;
            case 'u': Restore(); break;
            case 'm': Colours(n); break;
        }
    }

    void Mode(int which, bool on)
    {
        switch (which)
        {
            case 1: appKeys = on; break;
            case 7: wrap = on; over = false; break;
            case 25: shown = on; dirty = true; break;
            case 1049: Switch(on); break;
            case 2004: bracketed = on; break;
        }
    }

    // Colours and look. A number that is not known is passed over, and after a colour that is cut short nothing more is read.
    void Colours(int n)
    {
        if (n == 0) pen = new TermCell();
        for (int i = 0; i < n; i++)
        {
            int p = part[i];
            if (p == 0) pen = new TermCell();
            else if (p == 1) pen.Look |= Bold;
            else if (p == 4) pen.Look |= Underline;
            else if (p == 7) pen.Look |= Inverse;
            else if (p == 22) pen.Look &= unchecked((byte)~Bold);
            else if (p == 24) pen.Look &= unchecked((byte)~Underline);
            else if (p == 27) pen.Look &= unchecked((byte)~Inverse);
            else if (p >= 30 && p <= 37) pen.Fore = p - 29;
            else if (p == 39) pen.Fore = 0;
            else if (p >= 40 && p <= 47) pen.Back = p - 39;
            else if (p == 49) pen.Back = 0;
            else if (p >= 90 && p <= 97) pen.Fore = p - 81;
            else if (p >= 100 && p <= 107) pen.Back = p - 91;
            else if (p == 38 || p == 48)
            {
                int colour;
                if (i + 2 < n && part[i + 1] == 5 && part[i + 2] <= 255) { colour = part[i + 2] + 1; i += 2; }
                else if (i + 4 < n && part[i + 1] == 2 && part[i + 2] <= 255 && part[i + 3] <= 255 && part[i + 4] <= 255) { colour = Own + (part[i + 2] << 16 | part[i + 3] << 8 | part[i + 4]); i += 4; }
                else return;
                if (p == 38) pen.Fore = colour; else pen.Back = colour;
            }
        }
    }

    // ---- writing ----

    void Show(int c)
    {
        if (boxes && c >= '`' && c <= '~') c = Boxes[c - '`'];
        int width = 1;
        if (c >= 0x300)
        {
            UnicodeCategory kind = CharUnicodeInfo.GetUnicodeCategory(c);
            if (kind == UnicodeCategory.NonSpacingMark || kind == UnicodeCategory.EnclosingMark) { Accent(c); return; }
            // What takes no place, as the signs that turn the direction of writing, is left out.
            if (kind == UnicodeCategory.Format || kind == UnicodeCategory.Control || kind == UnicodeCategory.LineSeparator || kind == UnicodeCategory.ParagraphSeparator) return;
            if (Broad(c)) width = 2;
        }
        if (over) Wrap();
        edge = false;
        if (width == 2 && x == cols - 1)
        {
            if (!wrap) return;
            Erase(y, x, cols);
            Wrap();
        }
        // The prompt begins where its first character stands. PowerShell marks it before it goes there, after Ctrl+L.
        if (fresh) { fresh = false; if (phase == Prompting && grid == main) { asked = grid[y]; askedAt = x; } }
        Line l = grid[y];
        Unpair(l, x);
        l.Cells[x] = new TermCell { Rune = c, Fore = pen.Fore, Back = pen.Back, Look = (byte)(pen.Look | (width == 2 ? Wide : 0)) };
        if (width == 2)
        {
            Unpair(l, x + 1);
            l.Cells[x + 1] = new TermCell { Fore = pen.Fore, Back = pen.Back, Look = (byte)(pen.Look | Tail) };
        }
        Wrote(y);
        x += width;
        if (x >= cols) { x = cols - 1; over = wrap; }
    }

    // The row is full: on to the next one, which only goes on from this one. But when the line that the user entered ends here, that was the
    // Enter: the console sends no new line where its cursor is in the next row already.
    void Wrap()
    {
        bool on = true;
        if (phase == Waiting && mine && !entered && entry != null && Typing(true) && !Covered() && Close(Typed(passed + y)) == entry)
        {
            Order o = Begun(false, true);
            if (o != null) { now = o; entered = true; on = false; }
        }
        x = 0;
        if (Down()) grid[y].Joined = on;
    }

    // An accent that comes after its letter. A cell holds one character: the two become one where there is such a one, and the
    // accent is left out where there is none.
    void Accent(int c)
    {
        TermCell[] cells = grid[y].Cells;
        int i = over ? x : x - 1;
        if (i > 0 && (cells[i].Look & Tail) != 0) i--;
        if (i < 0 || cells[i].Rune == 0) return;
        int both = Together(cells[i].Rune, c);
        if (both == 0) return;
        cells[i].Rune = both;
        Wrote(y);
    }

    // A letter and an accent as one character. 0: there is none for them.
    internal static int Together(int letter, int accent)
    {
        string both;
        try { both = (char.ConvertFromUtf32(letter) + char.ConvertFromUtf32(accent)).Normalize(); }
        catch (ArgumentException) { return 0; }     // a number that is no character
        return both.Length == 1 || both.Length == 2 && char.IsSurrogatePair(both, 0) ? char.ConvertToUtf32(both, 0) : 0;
    }

    // Characters that take two places in the console: those of East Asia, and the pictures that it does not take for text. From, to.
    static readonly int[] Broads =
    {
        0x1100, 0x115F, 0x231A, 0x231B, 0x2329, 0x232A, 0x23E9, 0x23EC, 0x23F0, 0x23F0, 0x23F3, 0x23F3, 0x25FD, 0x25FE, 0x2614, 0x2615,
        0x2648, 0x2653, 0x267F, 0x267F, 0x2693, 0x2693, 0x26A1, 0x26A1, 0x26AA, 0x26AB, 0x26BD, 0x26BE, 0x26C4, 0x26C5, 0x26CE, 0x26CE,
        0x26D4, 0x26D4, 0x26EA, 0x26EA, 0x26F2, 0x26F3, 0x26F5, 0x26F5, 0x26FA, 0x26FA, 0x26FD, 0x26FD, 0x2705, 0x2705, 0x270A, 0x270B,
        0x2728, 0x2728, 0x274C, 0x274C, 0x274E, 0x274E, 0x2753, 0x2755, 0x2757, 0x2757, 0x2795, 0x2797, 0x27B0, 0x27B0, 0x27BF, 0x27BF,
        0x2B1B, 0x2B1C, 0x2B50, 0x2B50, 0x2B55, 0x2B55, 0x2E80, 0x303E, 0x3041, 0x4DBF, 0x4E00, 0xA4CF, 0xA960, 0xA97C, 0xAC00, 0xD7A3,
        0xF900, 0xFAFF, 0xFE10, 0xFE19, 0xFE30, 0xFE6B, 0xFF01, 0xFF60, 0xFFE0, 0xFFE6, 0x16FE0, 0x18D08, 0x1B000, 0x1B2FB, 0x1F004, 0x1F004,
        0x1F0CF, 0x1F0CF, 0x1F18E, 0x1F18E, 0x1F191, 0x1F19A, 0x1F1E6, 0x1F265, 0x1F300, 0x1F320, 0x1F32D, 0x1F335, 0x1F337, 0x1F37C,
        0x1F37E, 0x1F393, 0x1F3A0, 0x1F3CA, 0x1F3CF, 0x1F3D3, 0x1F3E0, 0x1F3F0, 0x1F3F4, 0x1F3F4, 0x1F3F8, 0x1F43E, 0x1F440, 0x1F440,
        0x1F442, 0x1F4FC, 0x1F4FF, 0x1F53D, 0x1F54B, 0x1F54E, 0x1F550, 0x1F567, 0x1F57A, 0x1F57A, 0x1F595, 0x1F596, 0x1F5A4, 0x1F5A4,
        0x1F5FB, 0x1F64F, 0x1F680, 0x1F6C5, 0x1F6CC, 0x1F6CC, 0x1F6D0, 0x1F6D2, 0x1F6D5, 0x1F6D7, 0x1F6DC, 0x1F6DF, 0x1F6EB, 0x1F6EC,
        0x1F6F4, 0x1F6FC, 0x1F7E0, 0x1F7EB, 0x1F7F0, 0x1F7F0, 0x1F90C, 0x1F93A, 0x1F93C, 0x1F945, 0x1F947, 0x1F9FF, 0x1FA70, 0x1FAFF,
        0x20000, 0x3FFFD
    };

    static bool Broad(int c)
    {
        int i = Array.BinarySearch(Broads, c);
        return i >= 0 || (~i & 1) == 1;
    }

    // ---- marks ----

    // A sequence with a name has ended. Only the prompt's marks and the folder mean something here. The title is not kept, so
    // that no text of the terminal gets out of its box.
    void Named()
    {
        if (tooLong) return;
        string s = name.ToString(), n = Nonce;
        // The folder is told between the end of a command and the begin of the prompt, both with the nonce. Anywhere else it is
        // only something that a program printed.
        if (s.StartsWith("9;9;", StringComparison.Ordinal)) { if (ended) folder = Folderly(s.Substring(4)); return; }
        if (string.IsNullOrEmpty(n) || !s.StartsWith("133;", StringComparison.Ordinal)) return;
        bool here = grid == main;
        int at = x + (over ? 1 : 0);
        if (s == "133;A;" + n)
        {
            ended = false; phase = Prompting; entered = false;
            asked = here ? grid[y] : null; askedAt = at; fresh = here;
        }
        else if (s == "133;B;" + n)
        {
            prompts++;
            ended = false; phase = Waiting; ran = entered = false;
            prompt = here ? grid[y] : null; typedAt = at;
            if (!here || fresh) { asked = prompt; askedAt = at; }
            fresh = false;
            long p = Number(prompt), b = p;
            // The begin of the line that it ends in, which can also be an output's that had no new line behind it.
            while (b > passed - count && At(b).Joined && !Loose(At(b - 1))) b--;
            words = p < 0 ? "" : Text(b, 0, p, typedAt);
            above = (int)(b - Number(asked)); left = 0;
            heads = asked == null || above <= 0 ? "" : Close(Text(Number(asked), askedAt, b - 1, int.MaxValue).Replace("\r\n", ""));
        }
        else if (s == "133;D;;" + n || s == "133;D;0;" + n || s == "133;D;1;" + n || s == "133;D;-;" + n)
        {
            bool none = s[6] == '-';        // PowerShell ran nothing
            bool? how = s[6] == ';' || none ? (bool?)null : s[6] == '1';
            tells = how != null || none;
            if (phase == Waiting && !none) Ended(how, here ? grid[y] : null, at);
            ended = true; phase = Prompting; ran = entered = mine = dropped = false;
            asked = prompt = null; now = null;
        }
    }

    // The next prompt comes, so what ran at the one of now has ended. When the shell says how it went, something did run, also by a key
    // of the user's own that enters a line. cmd does not say: an Enter alone is no command there, and neither is what was dropped with
    // Ctrl+C. The one before stays the last then. Of a loop or a batch file of cmd, each command that it shows is a part of the one that
    // the user entered, which goes on up to here.
    void Ended(bool? how, Line end, int at)
    {
        Order o = now;
        if (!Settled())
        {
            if (Number(prompt) >= 0 && Number(asked) >= 0) { o = dropped && how == null ? null : Begun(how != null); if (o == null && how == null) return; }
            else if (now == null && how == null && told && !mine) return;
            // At the Enter it was known how far the line goes.
            if (o != null && now != null && now.At == o.At && now.Typed.StartsWith(o.Typed, StringComparison.Ordinal)) o = now;
        }
        failed = how;
        last = end == null ? null : o;
        if (last == null) return;
        o.End = end; o.EndColumn = at; o.Went = how; o.Was = null;
    }

    // The command that is entered at the prompt of now, or the one that goes on with it in cmd. Null when nothing stands there, or
    // only what the user did not enter. sure: it ran, whoever entered it. down: it goes down to the cursor.
    Order Begun(bool sure = false, bool down = false)
    {
        long p = Number(prompt), a = Number(asked), to = p;
        if (p < 0 || a < 0) return null;
        // Else a row that ends in blanks ends it, as in Text, once there is something, and as long as no more is known to have been entered.
        if (down) to = passed + y;
        else while (to + 1 < passed + rows && At(to + 1).Joined && !(Loose(At(to)) && Typed(to).Length > 0 && !More(Typed(to)))) to++;
        string typed = Typed(to);
        if (typed.Length == 0) return null;
        if (!ByUser(typed) && !sure) return tells ? null : last;
        return new Order { At = asked, Column = askedAt, Typed = typed, Row = Text(a + above, left, to, int.MaxValue, 0, to), Heads = heads, Above = above, Left = left };
    }

    // What can be a folder: not too long, and with no character that is not seen or that would begin a tag.
    static string Folderly(string path)
    {
        if (path.Length == 0 || path.Length > LongestFolder) return null;
        foreach (char c in path)
        {
            UnicodeCategory kind = char.GetUnicodeCategory(c);
            if (c == '<' || c == '>' || kind == UnicodeCategory.Control || kind == UnicodeCategory.Format || kind == UnicodeCategory.LineSeparator || kind == UnicodeCategory.ParagraphSeparator) return null;
        }
        return path;
    }

    // Whether the cursor stands in what is typed at the prompt: on the prompt's row behind its end, or on a row that only goes on
    // from there. Or anywhere on these rows.
    bool Typing(bool anywhere = false)
    {
        if (phase != Waiting || prompt == null || grid != main) return false;
        int p = Array.IndexOf(main, prompt);
        if (p < 0 || y < p || y == p && !anywhere && x + (over ? 1 : 0) < typedAt) return false;
        for (int r = p + 1; r <= y; r++) if (!main[r].Joined) return false;
        return true;
    }

    // No mark counts any more. Whether a command runs is said as it was until the next prompt: by the Enter, as the cursor may
    // have been moved for what dropped the marks. since: the screen was cleared, and all from this line on is new. What the last command
    // showed there is gone. Without that the screen is written once more, and the last command is read while it stands there. off: so many
    // rows leave the top with a new size.
    void Forget(long since = -1, int off = 0)
    {
        ran = phase == Waiting && (prompt == null ? ran : entered || mine);
        long at = now == null ? -1 : Number(now.At);
        if (now != null && (at < 0 || at + now.Above >= passed))
        {
            if (now.At != null) now.Least = Math.Min(at, passed + off);
            now.At = null;
            if (since >= 0) now.Since = since;
        }
        if (last != null && last != now && last.Was == null) { last.Was = since < 0 ? Shown(last, Number(last.End), last.EndColumn) : null; if (last.Was == null) last = null; }
        else if (last != now && since >= 0) last = null;
        if (since >= 0 && last == null) failed = null;
        asked = prompt = foot = null;
        fresh = false;
        lostAt = pieces;
    }
}
