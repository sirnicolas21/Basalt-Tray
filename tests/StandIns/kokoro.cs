using System; using System.IO; using System.Text; using System.Threading;
// A stand-in for sherpa-onnx's program that speaks: it "says" a text as a tone that is as long as the text, and writes down in
// said.log what it was started with. A text with "crash" in it fails, and one with "slowly" takes its time.
static class P
{
    static int Main(string[] a)
    {
        string model = "", lexicon = "", file = "", text = "", sid = "", speed = "1";
        foreach (string x in a)
        {
            if (x.StartsWith("--kokoro-model=")) model = x.Substring(15);
            else if (x.StartsWith("--kokoro-lexicon=")) lexicon = x.Substring(17);
            else if (x.StartsWith("--output-filename=")) file = x.Substring(18);
            else if (x.StartsWith("--sid=")) sid = x.Substring(6);
            else if (x.StartsWith("--speed=")) speed = x.Substring(8);
            else if (!x.StartsWith("--")) text = x;
        }
        if (!File.Exists(model) || !File.Exists("voices.bin") || !File.Exists("tokens.txt")) { Console.Error.WriteLine("no model at " + model); return 3; }
        string own = "";
        foreach (string l in lexicon.Split(',')) { if (!File.Exists(l)) { Console.Error.WriteLine("no word list at " + l); return 4; } if (l.StartsWith("say/")) own = File.ReadAllText(l, Encoding.UTF8).Replace("\n", "|"); }
        // Two of it can run at once.
        for (int tries = 0; ; tries++)
        {
            try { File.AppendAllText("said.log", sid + "\t" + speed + "\t" + lexicon.Split(',')[0] + "\t" + text + "\t" + own + "\n", new UTF8Encoding(false)); break; }
            catch (IOException) { if (tries > 100) throw; Thread.Sleep(10); }
        }
        if (text.Contains("crash")) { Console.Error.WriteLine("the stand-in cannot say this"); return 5; }
        if (text.Contains("slowly")) Thread.Sleep(2500);
        int rate = 24000, count = (int)(rate * .05 * text.Length / double.Parse(speed, System.Globalization.CultureInfo.InvariantCulture));
        var b = new byte[44 + count * 2];
        Action<int, string> name = (at, s) => Encoding.ASCII.GetBytes(s).CopyTo(b, at);
        Action<int, int> four = (at, v) => BitConverter.GetBytes(v).CopyTo(b, at);
        name(0, "RIFF"); four(4, b.Length - 8); name(8, "WAVEfmt "); four(16, 16); b[20] = 1; b[22] = 1; four(24, rate); four(28, rate * 2); b[32] = 2; b[34] = 16; name(36, "data"); four(40, count * 2);
        for (int i = 0; i < count; i++) { short v = (short)(Math.Sin(i * .2) * 3000); b[44 + i * 2] = (byte)v; b[45 + i * 2] = (byte)(v >> 8); }
        File.WriteAllBytes(file, b);
        Console.Error.WriteLine("Audio duration: " + (count / (double)rate) + " s");
        return 0;
    }
}
