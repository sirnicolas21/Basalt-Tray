using System;
using System.Linq;
using System.Runtime.InteropServices;

// The PC's own microphone, recorded the way a speech model takes it: one channel, 16000 samples a second, 16 bits each.
// One recording, from Start to Stop. Both are called on a worker thread: Windows does not answer them while its audio service is stuck.
sealed class Mic : IDisposable
{
    public const int Rate = 16000, Longest = 90;        // samples a second, and the most seconds of one recording

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Block, Bits, Extra; }

    // WAVEINCAPSW, 80 bytes.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct Caps { public ushort Maker, Product; public uint Driver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; }

    // WAVEHDR. Windows keeps its address while it records, so it lies outside of what .NET moves around.
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr device, uint which, ref Format format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr device);
    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCapsW(UIntPtr which, ref Caps caps, int size);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetErrorTextW(int error, System.Text.StringBuilder text, int size);

    static readonly int HeaderSize = Marshal.SizeOf<Header>();
    const int Room = Rate * 2 * Longest;

    IntPtr device, header, sound;
    readonly long began = Environment.TickCount64;

    Mic() { }

    // Begins to record. Null when no microphone could be opened: why says so, for the user. say gets what happened at each
    // microphone that was tried, for the log.
    //
    // wanted: the name of the microphone to record with. Empty, or one that is not there: the one that Windows has as its
    // default, in whatever form that records: Windows turns it into this one. One that is switched off, a wireless headset
    // for one, is listed but does not open: then the others are tried.
    public static Mic Start(out string why, Action<string> say = null, string wanted = "")
    {
        why = null;
        say = say ?? (s => { });
        string[] names = Names();
        int count = names.Length, first = 0, asked = Array.IndexOf(names, wanted ?? "");
        say("Windows lists " + count + " microphone(s): " + string.Join(", ", names) + (asked >= 0 ? ". Asked for: " + wanted : ""));
        if (count == 0) { why = Lang.T("No microphone was found."); return null; }
        int[] order = (asked >= 0 ? new[] { asked, -1 } : new[] { -1 }).Concat(Enumerable.Range(0, count).Where(i => i != asked)).ToArray();
        foreach (int which in order)
        {
            string step;
            int e;
            Mic m = Open(which, out e, out step);
            string name = which < 0 ? "the default microphone" : names[which];
            if (m != null)
            {
                if (which != order[0]) { m.Name = which < 0 ? Lang.T("Windows' own microphone") : names[which]; say("Recording with " + name + " in its place."); }
                return m;
            }
            var text = new System.Text.StringBuilder(256);
            waveInGetErrorTextW(e, text, text.Capacity);
            say(name + " did not open: " + step + " gave error " + e + " (" + text + ")");
            if (which == order[0]) first = e;
        }
        why = first == 2 || first == 6 ? Lang.T("No microphone was found.") : Lang.T("No microphone could be opened (Windows error {0}). Details are in logs\\microphone.log.", first);
        return null;
    }

    // The name of the microphone that is recorded, when it is not the one that was asked for.
    public string Name { get; private set; }

    // The microphones that Windows lists now, by name.
    public static string[] Names() { return Enumerable.Range(0, (int)waveInGetNumDevs()).Select(Called).ToArray(); }

    // How loud the loudest moment of a recording is, from 0 to 100.
    public static int Loudest(byte[] wav)
    {
        int most = 0;
        for (int i = 44; i + 1 < wav.Length; i += 2) most = Math.Max(most, Math.Abs((int)(short)(wav[i] | wav[i + 1] << 8)));
        return Math.Min(100, most * 100 / 32767);
    }

    static string Called(int which)
    {
        var c = new Caps();
        return waveInGetDevCapsW((UIntPtr)(uint)which, ref c, Marshal.SizeOf<Caps>()) == 0 ? c.Name : "number " + which;
    }

    // which: -1 for the default. e and step say what Windows refused.
    static Mic Open(int which, out int e, out string step)
    {
        var m = new Mic();
        var f = new Format { Tag = 1, Channels = 1, Rate = Rate, Bytes = Rate * 2, Block = 2, Bits = 16 };
        step = "waveInOpen";
        e = waveInOpen(out m.device, unchecked((uint)which), ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (e != 0) { m.device = IntPtr.Zero; return null; }
        try
        {
            // One piece of room for all of it. Stop gets back what was filled.
            m.sound = Marshal.AllocHGlobal(Room);
            m.header = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new Header { Data = m.sound, Length = Room }, m.header, false);
            step = "waveInPrepareHeader";
            e = waveInPrepareHeader(m.device, m.header, HeaderSize);
            if (e == 0) { step = "waveInAddBuffer"; e = waveInAddBuffer(m.device, m.header, HeaderSize); }
            if (e == 0) { step = "waveInStart"; e = waveInStart(m.device); }
            if (e == 0) return m;
        }
        catch (OutOfMemoryException) { e = 7; }
        m.Dispose();
        return null;
    }

    // How long it has recorded.
    public double Seconds { get { return (Environment.TickCount64 - began) / 1000.0; } }

    // Ends the recording. The sound as a WAV file, how long it is, and for how many ms of it someone speaks. Null: nothing was recorded.
    public byte[] Stop(out double seconds, out int spoken)
    {
        seconds = 0; spoken = 0;
        if (device == IntPtr.Zero) return null;
        waveInStop(device);         // marks the room as done, with how much of it was filled
        waveInReset(device);        // and gives it back
        int n = (int)Math.Min(Room, Marshal.PtrToStructure<Header>(header).Recorded) & ~1;
        var pcm = new byte[n];
        if (n > 0) Marshal.Copy(sound, pcm, 0, n);
        Dispose();
        if (n == 0) return null;
        spoken = Spoken(pcm);
        seconds = n / 2.0 / Rate;
        return Wav(pcm);
    }

    // For how many ms the sound stands out from what lies under all of it, as a voice does. The noise of a room and a hum are
    // even, however loud. A speech model that is given only those writes down words that nobody said.
    public static int Spoken(byte[] pcm)
    {
        const int Piece = Rate / 50;        // 20 ms
        int pieces = pcm.Length / 2 / Piece;
        if (pieces < 5) return 0;
        var level = new double[pieces];
        for (int p = 0; p < pieces; p++)
        {
            double sum = 0;
            for (int i = 0; i < Piece; i++) { int at = (p * Piece + i) * 2; short v = (short)(pcm[at] | pcm[at + 1] << 8); sum += (double)v * v; }
            level[p] = Math.Sqrt(sum / Piece);
        }
        double[] sorted = level.OrderBy(l => l).ToArray();
        // Three times as loud as the quietest tenth, and no quieter than a whisper close to the microphone.
        double gate = Math.Max(sorted[pieces / 10] * 3, 120);
        return level.Count(l => l > gate) * 20;
    }

    // A WAV file of sound in the microphone's form.
    public static byte[] Wav(byte[] pcm)
    {
        var w = new byte[44 + pcm.Length];
        Action<int, string> word = (at, s) => { for (int i = 0; i < 4; i++) w[at + i] = (byte)s[i]; };
        Action<int, int> number = (at, v) => BitConverter.GetBytes(v).CopyTo(w, at);
        word(0, "RIFF"); number(4, 36 + pcm.Length); word(8, "WAVE"); word(12, "fmt "); number(16, 16);
        w[20] = 1; w[22] = 1;                           // plain samples, one channel
        number(24, Rate); number(28, Rate * 2); w[32] = 2; w[34] = 16;
        word(36, "data"); number(40, pcm.Length);
        pcm.CopyTo(w, 44);
        return w;
    }

    public void Dispose()
    {
        if (device != IntPtr.Zero)
        {
            waveInReset(device);
            if (header != IntPtr.Zero) waveInUnprepareHeader(device, header, HeaderSize);
            waveInClose(device);
            device = IntPtr.Zero;
        }
        if (header != IntPtr.Zero) { Marshal.FreeHGlobal(header); header = IntPtr.Zero; }
        if (sound != IntPtr.Zero) { Marshal.FreeHGlobal(sound); sound = IntPtr.Zero; }
    }
}
