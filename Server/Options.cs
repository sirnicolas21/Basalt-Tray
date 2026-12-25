using System;
using System.Collections.Generic;

// The server's options that the settings window has a field for. Everything else in basalt-args.txt stays as it was typed.
class Options
{
    static readonly string[] Named = { "--alias", "--port", "--max-running", "--kv", "--max-context", "--vision", "--idle-unload" };
    readonly string[] values = { "", "", "", "", "", "", "" };

    public string Alias { get { return values[0]; } set { values[0] = value; } }
    public string Port { get { return values[1]; } set { values[1] = value; } }
    public string Running { get { return values[2]; } set { values[2] = value; } }
    public string Kv { get { return values[3]; } set { values[3] = value; } }
    public string Context { get { return values[4]; } set { values[4] = value; } }
    public string Vision { get { return values[5]; } set { values[5] = value; } }
    public string Idle { get { return values[6]; } set { values[6] = value; } }
    public bool Lazy;
    public string Other = "";

    // True when the line had one of the options that have a field.
    public bool Any { get { return Lazy || string.Concat(values).Length > 0; } }

    public static Options Parse(string line)
    {
        var o = new Options();
        var rest = new List<string>();
        List<string> words = Words(line);
        for (int i = 0; i < words.Count; i++)
        {
            string name = words[i], value = null;
            int cut = name.IndexOf('=');
            if (name.StartsWith("--") && cut > 0) { value = name.Substring(cut + 1); name = name.Substring(0, cut); }
            int k = Array.IndexOf(Named, name);
            if (name == "--lazy" && value == null) o.Lazy = true;
            else if (k < 0) rest.Add(words[i]);
            else if (value != null) o.values[k] = value.Trim('"');
            else if (i + 1 < words.Count && !words[i + 1].StartsWith("--")) o.values[k] = words[++i].Trim('"');
            else rest.Add(words[i]);        // an option without its value: left as it is
        }
        o.Other = string.Join(" ", rest);
        return o;
    }

    // The words of a command line. One in quotes keeps its quotes.
    public static List<string> Words(string line)
    {
        var words = new List<string>();
        string word = "";
        bool quoted = false;
        foreach (char c in line ?? "")
        {
            if (c == '"') quoted = !quoted;
            if (char.IsWhiteSpace(c) && !quoted) { if (word.Length > 0) words.Add(word); word = ""; }
            else word += c;
        }
        if (word.Length > 0) words.Add(word);
        return words;
    }

    public override string ToString()
    {
        var words = new List<string>();
        for (int i = 0; i < Named.Length; i++)
        {
            string v = values[i].Trim();
            if (v.Length == 0 || Named[i] == "--vision" && v == "off" || Named[i] == "--idle-unload" && v == "0") continue;
            words.Add(Named[i] + " " + (v.IndexOf(' ') >= 0 ? "\"" + v + "\"" : v));
        }
        if (Lazy) words.Add("--lazy");
        if (Other.Trim().Length > 0) words.Add(Other.Trim());
        return string.Join(" ", words);
    }
}
