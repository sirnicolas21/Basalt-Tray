using System;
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
// (a new size, a cleared screen, the other screen) all marks are dropped, and then nothing is said until the next prompt.
sealed class TermScreen
{
    public const int Most = 5000;               // lines that are kept after they left the top of the screen
    public const int Own = 1 << 24;             // a colour from here on is this plus red * 65536 + green * 256 + blue
    public const byte Bold = 1, Underline = 2, Inverse = 4;
    public const byte Wide = 8, Tail = 16;      // a character that takes two places: the first one has Wide, the second one is its Tail
    const int LongestName = 4096, LongestFolder = 260, MostParts = 16, Highest = 9999;
    const int Plain = 0, Esc = 1, EscMore = 2, Csi = 3, Osc = 4, OscEnd = 5, Other = 6, OtherEnd = 7;       // where the reader is in a sequence
    const int Unknown = 0, Prompting = 1, Waiting = 2;      // by the marks: nothing yet, a prompt is being written, the shell waits for a line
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
    int x, y, top, bottom;          // the cursor, and the rows that roll
    bool over;                      // the last place of the row is written, and the next character begins a new row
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
    bool? failed;
    string folder;
    Line asked, prompt;             // the lines where the prompt of now begins, and where it ends
    int askedAt, typedAt;
    Line start, stop;               // the last command that ended: its prompt's line, and the line of the next prompt
    int startAt, stopAt;
    string said;
    bool? went;
    long fed;                       // counts what changed the screen: the block that was asked for last is good until the next
    long blockAt = -1;
    TermBlock block;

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

    // The folder that the shell said it is in at its last prompt. Null when it did not say, or said what cannot be one.
    public string Folder { get { lock (Lock) return folder; } }
    // How the last command went. Null when the shell does not say, as cmd, and before the first one.
    public bool? Failed { get { lock (Lock) return failed; } }
    // The shell waits for a line at a prompt that is marked, and the cursor stands in what is typed there.
    public bool AtPrompt { get { lock (Lock) return Typing(); } }
    // And nothing is typed there yet.
    public bool Empty
    {
        get
        {
            lock (Lock)
            {
                if (!Typing() || grid[y] != prompt || x + (over ? 1 : 0) != typedAt) return false;
                for (int i = typedAt; i < cols; i++) if (!Space(prompt.Cells[i])) return false;
                return y + 1 >= rows || !grid[y + 1].Joined || Bare(grid[y + 1]);
            }
        }
    }
    // A command was started at the last prompt and has not ended. No key is seen here: that the cursor left what is typed at the
    // prompt is taken for the Enter. After the marks were dropped it says what was so then, until the next prompt.
    public bool Running { get { lock (Lock) return phase == Waiting && (prompt == null ? ran : !Typing()); } }

    // What the shell shows, as it comes. Bytes that are no UTF-8 become the sign for that.
    public void Feed(byte[] bytes, int length)
    {
        if (bytes == null) return;
        lock (Lock)
        {
            fed++;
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
            Forget();
            bool away = grid == other;
            // The row of the cursor stays on the screen. What has no room above it is kept, and what has none below it is lost.
            int mine = Math.Min(away ? spot[0].Y : y, this.rows - 1), off = Math.Max(0, mine - rows + 1);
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
    public string Text(long from, int fromColumn, long to, int toColumn)
    {
        lock (Lock)
        {
            var b = new StringBuilder();
            if (from < passed - count) { from = passed - count; fromColumn = 0; }
            if (to > passed + rows - 1) { to = passed + rows - 1; toColumn = int.MaxValue; }
            for (long n = from; n <= to; n++)
            {
                Line l = At(n);
                bool on = n < to && At(n + 1).Joined && !(l.Cells.Length > 1 && Space(l.Cells[l.Cells.Length - 1]) && Space(l.Cells[l.Cells.Length - 2]));
                int i = n == from ? Math.Max(0, fromColumn) : 0, end = Math.Min(n == to ? toColumn : int.MaxValue, l.Cells.Length);
                if (!on) while (end > i && Space(l.Cells[end - 1])) end--;
                for (; i < end; i++)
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

    // The last rows that have something, at most so many.
    public string Last(int most)
    {
        lock (Lock)
        {
            int last = rows - 1;
            while (last >= 0 && Bare(grid[last])) last--;
            long from = Math.Max(passed + last - most + 1, grid == other ? passed : passed - count);
            return passed + last < from ? "" : Text(from, 0, passed + last, int.MaxValue);
        }
    }

    // The last command that ended and had something typed, from its prompt's line to the line before the next prompt.
    // Null when there is none, or when its marks were dropped or its begin is no longer kept. Asking again while nothing came
    // costs nothing: it is the same answer.
    public TermBlock Block()
    {
        lock (Lock)
        {
            if (blockAt == fed) return block;
            blockAt = fed; block = null;
            long a = Number(start), z = Number(stop);
            if (a < 0 || z < a) return null;
            string text = Text(a, startAt, z, stopAt).TrimEnd('\r', '\n', ' ');
            int lines = text.Length == 0 ? 0 : 1;
            foreach (char c in text) if (c == '\n') lines++;
            return block = new TermBlock { Command = said, Text = text, Lines = lines, Failed = went };
        }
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

    static bool Space(TermCell c) { return c.Rune == 0 || c.Rune == ' '; }

    static bool Bare(Line l)
    {
        foreach (TermCell c in l.Cells) if (Full(c)) return false;
        return true;
    }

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
        if (count == Most) { kept[first] = l; first = (first + 1) % Most; }
        else kept[(first + count++) % Most] = l;
        passed++;
    }

    // Whether a mark stands on this line.
    bool Marked(Line l) { return l == asked || l == prompt || l == start || l == stop; }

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
        if (lost) Forget();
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
        changed[row] = true; dirty = true;
    }

    // Empties a whole row for good. Says whether a mark stood on it.
    bool Wipe(int row)
    {
        Erase(row, 0, cols);
        return Marked(grid[row]);
    }

    // ---- the cursor ----

    void Go(int column, int row)
    {
        x = Math.Max(0, Math.Min(cols - 1, column));
        y = Math.Max(0, Math.Min(rows - 1, row));
        over = false; dirty = true;
    }

    // One row down, and at the last of the rows that roll they roll. Says whether the cursor is on a new row then.
    bool Down()
    {
        over = false; dirty = true;
        if (y == bottom) Roll(top, bottom, 1, true);
        else if (y < rows - 1) y++;
        else return false;
        grid[y].Joined = false;
        return true;
    }

    // A new line from the shell. One that comes while the cursor stands on a row of what is typed at the prompt is the Enter there:
    // the shell goes to the begin of the row first.
    void NewLine()
    {
        if (phase == Waiting && !entered && Typing(true)) entered = true;
        Down();
    }

    void Up()
    {
        over = false; dirty = true;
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
        Forget();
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
            case 8: over = false; if (x > 0) x--; dirty = true; break;
            case 9: Go(Math.Min(cols - 1, (x / 8 + 1) * 8), y); break;
            case 10: NewLine(); break;
            case 13: x = 0; over = false; dirty = true; break;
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
                if (lost) Forget();
                break;
            case 'K':
                if (how == 0) Erase(y, x, cols);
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
                changed[y] = true; dirty = true;
                break;
            case 'P':
                a = Math.Min(a, cols - x);
                Array.Copy(l.Cells, x + a, l.Cells, x, cols - x - a);
                Array.Fill(l.Cells, new TermCell { Back = pen.Back }, cols - a, a);
                Mend(l);
                changed[y] = true; dirty = true;
                break;
            case 'S': Roll(top, bottom, a, true); break;
            case 'T': Roll(top, bottom, -a, false); break;
            case 'r':
                // The rows that roll, from the first to the last one. Rows that are not there, or in the wrong order: nothing changes.
                int last = n > 1 && part[1] > 0 ? part[1] : rows;
                if (a < last && last <= rows) { top = a - 1; bottom = last - 1; Go(0, 0); }
                break;
            case 's': Save(); break;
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
        if (width == 2 && x == cols - 1)
        {
            if (!wrap) return;
            Erase(y, x, cols);
            Wrap();
        }
        Line l = grid[y];
        Unpair(l, x);
        l.Cells[x] = new TermCell { Rune = c, Fore = pen.Fore, Back = pen.Back, Look = (byte)(pen.Look | (width == 2 ? Wide : 0)) };
        if (width == 2)
        {
            Unpair(l, x + 1);
            l.Cells[x + 1] = new TermCell { Fore = pen.Fore, Back = pen.Back, Look = (byte)(pen.Look | Tail) };
        }
        changed[y] = true; dirty = true;
        x += width;
        if (x >= cols) { x = cols - 1; over = wrap; }
    }

    // The row is full: on to the next one, which only goes on from this one.
    void Wrap()
    {
        x = 0;
        if (Down()) grid[y].Joined = true;
    }

    // An accent that comes after its letter. A cell holds one character: the two become one where there is such a one, and the
    // accent is left out where there is none.
    void Accent(int c)
    {
        TermCell[] cells = grid[y].Cells;
        int i = over ? x : x - 1;
        if (i > 0 && (cells[i].Look & Tail) != 0) i--;
        if (i < 0 || cells[i].Rune == 0) return;
        string both;
        try { both = (char.ConvertFromUtf32(cells[i].Rune) + char.ConvertFromUtf32(c)).Normalize(); }
        catch (ArgumentException) { return; }       // a number that is no character
        if (both.Length != 1 && !(both.Length == 2 && char.IsSurrogatePair(both, 0))) return;
        cells[i].Rune = char.ConvertToUtf32(both, 0);
        changed[y] = true; dirty = true;
    }

    // Characters that take two places: those of East Asia, and the pictures. The list is rough.
    static bool Broad(int c)
    {
        return c >= 0x1100 && (c <= 0x115F || c >= 0x2E80 && c <= 0x303E || c >= 0x3041 && c <= 0x33FF || c >= 0x3400 && c <= 0x4DBF || c >= 0x4E00 && c <= 0x9FFF
            || c >= 0xA000 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7A3 || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE4F || c >= 0xFF00 && c <= 0xFF60
            || c >= 0xFFE0 && c <= 0xFFE6 || c >= 0x1F300 && c <= 0x1F64F || c >= 0x1F900 && c <= 0x1F9FF || c >= 0x20000 && c <= 0x3FFFD);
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
            asked = here ? grid[y] : null; askedAt = at;
        }
        else if (s == "133;B;" + n)
        {
            ended = false; phase = Waiting; ran = entered = false;
            prompt = here ? grid[y] : null; typedAt = at;
            if (!here) asked = null;
        }
        else if (s == "133;D;;" + n || s == "133;D;0;" + n || s == "133;D;1;" + n)
        {
            bool? how = s[6] == ';' ? (bool?)null : s[6] == '1';
            if (phase == Waiting)
            {
                failed = how;
                // An Enter alone is no command: the one before stays the last.
                string typed = Typed();
                if (typed == null || asked == null || !here) start = stop = null;
                else if (typed.Length > 0) { start = asked; startAt = askedAt; stop = grid[y]; stopAt = at; said = typed; went = how; }
            }
            ended = true; phase = Prompting; ran = entered = false;
            asked = prompt = null;
        }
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

    // What stands behind the prompt. Null when its line is no longer there.
    string Typed()
    {
        long p = Number(prompt), last = p;
        if (p < 0) return null;
        while (last + 1 < passed + rows && At(last + 1).Joined) last++;
        return Text(p, typedAt, last, int.MaxValue).Trim();
    }

    // No mark counts any more. Whether a command runs is said as it was until the next prompt: by the Enter, as the cursor may
    // have been moved for what dropped the marks.
    void Forget()
    {
        ran = phase == Waiting && (prompt == null ? ran : entered);
        asked = prompt = start = stop = null;
        said = null;
    }
}
