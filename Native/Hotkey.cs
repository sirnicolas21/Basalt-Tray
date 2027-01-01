using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

// Shortcuts that work in every program, written like Ctrl+Alt+Q.
sealed class Hotkey : NativeWindow, IDisposable
{
    readonly Action<int> pressed;
    int count;

    // pressed gets the place of the shortcut in the list that Use was given.
    public Hotkey(Action<int> pressed)
    {
        this.pressed = pressed;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });     // a window that only gets messages
    }

    // Takes these shortcuts in place of the ones before. An empty one is none. Returns those that another program has.
    public List<string> Use(IList<string> all)
    {
        while (count > 0) Native.UnregisterHotKey(Handle, count--);
        var taken = new List<string>();
        foreach (string keys in all)
        {
            uint mods; Keys key;
            count++;
            // 0x4000: once for each press, however long it is held
            if (Read(keys, out mods, out key) && !Native.RegisterHotKey(Handle, count, mods | 0x4000, (uint)key)) taken.Add(keys);
        }
        return taken;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) pressed((int)m.WParam - 1); else base.WndProc(ref m);
    }

    public void Dispose() { Use(new string[0]); DestroyHandle(); }

    static bool Read(string text, out uint mods, out Keys key)
    {
        mods = 0; key = Keys.None;
        foreach (string part in (text ?? "").Split('+'))
        {
            string p = part.Trim().ToUpperInvariant();
            uint m = p == "ALT" ? 1u : p == "CTRL" ? 2u : p == "SHIFT" ? 4u : p == "WIN" ? 8u : 0;
            if (m != 0) { if ((mods & m) != 0) return false; mods |= m; continue; }
            int f;
            if (key != Keys.None) return false;
            if (p.Length == 1 && (p[0] >= 'A' && p[0] <= 'Z' || p[0] >= '0' && p[0] <= '9')) key = (Keys)p[0];
            else if (p == "SPACE") key = Keys.Space;
            else if (p == "PRINTSCREEN") key = Keys.PrintScreen;
            else if (p.Length > 1 && p[0] == 'F' && int.TryParse(p.Substring(1), out f) && f >= 1 && f <= 24 && p == "F" + f) key = Keys.F1 + f - 1;
            else return false;
        }
        // With Shift alone it would be a letter that nobody can type any more. PrintScreen types nothing, and is a shortcut by itself.
        return key != Keys.None && ((mods & 11) != 0 || key == Keys.PrintScreen);
    }

    // The shortcut in the one form that is kept, or null when it is none.
    public static string Normal(string text)
    {
        uint mods; Keys key;
        return Read(text, out mods, out key) ? Name(mods, key) : null;
    }

    static string Name(uint mods, Keys key)
    {
        // PrintScreen has two names in Keys, and which of them ToString gives is not said.
        string k = key == Keys.Space ? "Space" : key == Keys.PrintScreen ? "PrintScreen" : key >= Keys.D0 && key <= Keys.D9 ? ((char)key).ToString() : key.ToString();
        return ((mods & 2) != 0 ? "Ctrl+" : "") + ((mods & 1) != 0 ? "Alt+" : "") + ((mods & 4) != 0 ? "Shift+" : "") + ((mods & 8) != 0 ? "Win+" : "") + k;
    }

    // What was pressed in the box where a shortcut is set, or null while it is none yet.
    public static string From(KeyEventArgs e)
    {
        return Normal((e.Control ? "Ctrl+" : "") + (e.Alt ? "Alt+" : "") + (e.Shift ? "Shift+" : "") + (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9 ? ((char)e.KeyCode).ToString() : e.KeyCode == Keys.PrintScreen ? "PrintScreen" : e.KeyCode.ToString()));
    }
}

// The text that is selected in another program, and a text put in its place. Both go through the clipboard,
// which gets back what it had. All of this is on the tray's own thread.
static class Selection
{
    // The selected text, or "" when there is none, or the program does not give it.
    public static async Task<string> Copy()
    {
        // The keys of the shortcut are still down, and would turn the copy into something else.
        for (int i = 0; i < 100 && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(Native.Held); i++) await Task.Delay(20);
        DataObject before;
        if (!Keep(out before)) return "";
        uint was = Native.GetClipboardSequenceNumber();
        // Ctrl+Insert and not Ctrl+C: in a console window with nothing selected, Ctrl+C ends the program that runs there.
        Native.CtrlWith(0x2D, true);
        for (int i = 0; i < 15 && Native.GetClipboardSequenceNumber() == was; i++) await Task.Delay(20);
        if (Native.GetClipboardSequenceNumber() == was) return "";
        await Task.Delay(40);           // some programs write it in several steps
        string text = "";
        for (int i = 0; i < 5; i++)
        {
            try { text = Clipboard.GetText(); break; }
            catch (ExternalException) { }
            await Task.Delay(30);
        }
        try { if (before == null) Clipboard.Clear(); else Clipboard.SetDataObject(before, true, 5, 30); }
        catch (ExternalException) { }
        return text;
    }

    // What the clipboard has, in the forms that can be put back. Null: it is empty.
    // False when it has only something that cannot be kept, or another program holds it: it is left alone then.
    static bool Keep(out DataObject kept)
    {
        kept = null;
        try
        {
            IDataObject has = Clipboard.GetDataObject();
            if (has == null || has.GetFormats(false).Length == 0) return true;
            kept = new DataObject();
            bool any = false;
            foreach (string form in new[] { DataFormats.UnicodeText, DataFormats.Rtf, DataFormats.Html })
            {
                string s = has.GetDataPresent(form, form == DataFormats.UnicodeText) ? has.GetData(form, form == DataFormats.UnicodeText) as string : null;
                if (s != null) { kept.SetData(form, s); any = true; }
            }
            if (Clipboard.ContainsFileDropList()) { StringCollection files = Clipboard.GetFileDropList(); if (files.Count > 0) { kept.SetFileDropList(files); any = true; } }
            if (Clipboard.ContainsImage()) { Image picture = Clipboard.GetImage(); if (picture != null) { kept.SetImage(picture); any = true; } }
            // A screenshot is there as a PNG too, which is the form that keeps it as it was.
            var png = has.GetDataPresent("PNG", false) ? has.GetData("PNG", false) as MemoryStream : null;
            if (png != null) { kept.SetData("PNG", false, new MemoryStream(png.ToArray())); any = true; }
            // It was there before: Windows' clipboard history does not need it a second time.
            kept.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
            return any;
        }
        catch (Exception e) when (e is ExternalException || e is NotSupportedException || e is OutOfMemoryException) { return false; }
    }

    // Puts the text in that window, in place of what is selected there. It stays on the clipboard. False when the window
    // did not come to the front: nothing is typed then, as it would go to another program.
    public static async Task<bool> Replace(IntPtr window, string text)
    {
        Clipboard.SetDataObject(text, true, 5, 30);
        Native.SetForegroundWindow(window);
        for (int i = 0; i < 25 && Native.GetForegroundWindow() != window; i++) await Task.Delay(20);
        if (Native.GetForegroundWindow() != window) return false;
        await Task.Delay(60);
        if (Native.GetForegroundWindow() != window) return false;
        Native.CtrlWith(0x56, false);
        return true;
    }
}
