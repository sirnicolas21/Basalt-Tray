using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// Sound out of the PC's loudspeakers: what the microphone test recorded, and the short sounds around listening.
// All of it is called on a worker thread: Windows does not answer while its audio service is stuck.
static class Sound
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Block, Bits, Extra; }

    // WAVEHDR. Windows keeps its address while it plays, so it lies outside of what .NET moves around.
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    // WAVEOUTCAPSW, 84 bytes.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct Caps { public ushort Maker, Product; public uint Driver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; public uint Support; }

    [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutGetDevCapsW(UIntPtr which, ref Caps caps, int size);
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device, uint which, ref Format format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);

    static readonly int HeaderSize = Marshal.SizeOf<Header>();

    // What restarts the Windows sound service: stopping the one that lists the devices stops the audio service with it, and
    // starting the audio service starts both.
    public static string RestartCommand
    {
        get { string net = "\"" + Path.Combine(Environment.SystemDirectory, "net.exe") + "\""; return "/c \"" + net + " stop AudioEndpointBuilder /y & " + net + " start Audiosrv\""; }
    }

    // For when Windows opens no microphone and no loudspeaker. Windows asks the user for administrator rights. Null: it runs
    // again, else why not. On a worker thread.
    public static string Restart()
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), RestartCommand) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            using (Process p = Process.Start(info))
            {
                if (p == null || !p.WaitForExit(60000)) return Lang.T("The Windows sound service did not come back within a minute.");
                return p.ExitCode == 0 ? null : Lang.T("The Windows sound service could not be restarted.");
            }
        }
        catch (Win32Exception) { return Lang.T("Not restarted: the administrator rights were not given."); }
    }
    public const int Rate = 48000;      // of the sounds that are made here

    // The loudspeakers and headphones that Windows lists now, by name.
    public static string[] Names()
    {
        return Enumerable.Range(0, (int)waveOutGetNumDevs()).Select(i =>
        {
            var c = new Caps();
            return waveOutGetDevCapsW((UIntPtr)(uint)i, ref c, Marshal.SizeOf<Caps>()) == 0 ? c.Name : "number " + i;
        }).ToArray();
    }

    // Plays sound of one channel and 16 bits, and comes back when it is over. wanted: the name of the output; empty, or one that
    // is not there: the one that Windows uses. cut: asked all the while; true ends it at once. Null: it was played or cut off,
    // else why not, for the user.
    public static string Play(byte[] pcm, int rate, string wanted, Func<bool> cut = null)
    {
        if (pcm == null || pcm.Length < 2) return null;
        int which = Array.IndexOf(Names(), wanted ?? "");
        var f = new Format { Tag = 1, Channels = 1, Rate = (uint)rate, Bytes = (uint)rate * 2, Block = 2, Bits = 16 };
        IntPtr device;
        int e = waveOutOpen(out device, unchecked((uint)which), ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (e != 0 && which >= 0) e = waveOutOpen(out device, uint.MaxValue, ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (e != 0) return Lang.T("The sound output could not be opened (Windows error {0}).", e);
        IntPtr data = IntPtr.Zero, header = IntPtr.Zero;
        try
        {
            data = Marshal.AllocHGlobal(pcm.Length);
            header = Marshal.AllocHGlobal(HeaderSize);
            Marshal.Copy(pcm, 0, data, pcm.Length);
            Marshal.StructureToPtr(new Header { Data = data, Length = (uint)pcm.Length }, header, false);
            e = waveOutPrepareHeader(device, header, HeaderSize);
            if (e == 0) e = waveOutWrite(device, header, HeaderSize);
            if (e != 0) return Lang.T("The sound output could not be opened (Windows error {0}).", e);
            // Until Windows says that it is done with it, and no longer than it lasts and a little more.
            long end = Environment.TickCount64 + pcm.Length * 500L / rate + 1500;
            while ((Marshal.PtrToStructure<Header>(header).Flags & 1) == 0 && Environment.TickCount64 < end && (cut == null || !cut())) Thread.Sleep(15);
            return null;
        }
        catch (OutOfMemoryException) { return Lang.T("The sound output could not be opened (Windows error {0}).", 7); }
        finally
        {
            waveOutReset(device);
            if (header != IntPtr.Zero) waveOutUnprepareHeader(device, header, HeaderSize);
            waveOutClose(device);
            if (header != IntPtr.Zero) Marshal.FreeHGlobal(header);
            if (data != IntPtr.Zero) Marshal.FreeHGlobal(data);
        }
    }

    // Where a sound is silent for a moment, each with its start and its end in ms, in their order: the pauses between
    // sentences, and the moment before the voice begins and after it ends. 16 bits, one channel.
    public static List<int[]> Pauses(byte[] pcm, int rate)
    {
        var found = new List<int[]>();
        int frame = rate / 100 * 2;         // the bytes of 10 ms
        if (pcm == null || frame <= 0 || pcm.Length < frame) return found;
        int n = pcm.Length / frame;
        var loud = new double[n];
        double top = 0;
        for (int i = 0; i < n; i++)
        {
            long sum = 0;
            for (int j = i * frame, end = j + frame; j < end; j += 2) { int s = (short)(pcm[j] | pcm[j + 1] << 8); sum += (long)s * s; }
            loud[i] = Math.Sqrt(sum / (frame / 2.0));
            if (loud[i] > top) top = loud[i];
        }
        double quiet = Math.Max(top * .03, 40);
        for (int i = 0, from = -1; i <= n; i++)
        {
            bool silent = i < n && loud[i] < quiet;
            if (silent && from < 0) from = i;
            if (silent || from < 0) continue;
            // In the middle only what is long enough to be a pause: a p or a t is silent for a moment too.
            // The one at the end ends where the sound does, which is mostly not at a whole frame.
            if (i - from >= 12 || from == 0 || i == n) found.Add(new[] { from * 10, i == n ? (int)Math.Ceiling(pcm.Length * 500.0 / rate) : i * 10 });
            from = -1;
        }
        return found;
    }

    // The sound in a WAV file of one channel and 16 bits, as a program writes it. Null: it is no such file.
    public static byte[] Wave(byte[] file, out int rate)
    {
        rate = 0;
        if (file == null || file.Length < 44 || file[0] != 'R' || file[1] != 'I' || file[8] != 'W' || file[9] != 'A') return null;
        byte[] sound = null;
        bool fits = false;
        // Its parts, each with its name and its length: the one that says how the sound is kept, and the sound.
        for (long at = 12; at + 8 <= file.Length; )
        {
            string name = System.Text.Encoding.ASCII.GetString(file, (int)at, 4);
            long size = BitConverter.ToUInt32(file, (int)at + 4), from = at + 8;
            if (name == "fmt " && size >= 16 && from + 16 <= file.Length)
            {
                rate = BitConverter.ToInt32(file, (int)from + 4);
                fits = BitConverter.ToInt16(file, (int)from) == 1 && BitConverter.ToInt16(file, (int)from + 2) == 1 && BitConverter.ToInt16(file, (int)from + 14) == 16 && rate >= 8000 && rate <= 96000;
            }
            else if (name == "data")
            {
                // A program that writes the sound as it comes can leave the length empty: then it is all that follows.
                size = Math.Min(size == 0 ? long.MaxValue : size, file.Length - from) & ~1L;
                sound = new byte[size];
                Array.Copy(file, from, sound, 0, size);
                break;
            }
            at = from + size + (size & 1);
        }
        return fits ? sound : null;
    }

    // Notes one after the other, each swelling quickly and fading: hz and ms in turn.
    public static byte[] Notes(params int[] hzAndMs)
    {
        int total = 0;
        for (int i = 1; i < hzAndMs.Length; i += 2) total += Rate * hzAndMs[i] / 1000;
        var pcm = new byte[total * 2];
        int at = 0;
        for (int n = 0; n + 1 < hzAndMs.Length; n += 2)
        {
            int count = Rate * hzAndMs[n + 1] / 1000;
            for (int i = 0; i < count; i++, at++)
            {
                double rise = Math.Min(1, i / (Rate * .006)), fade = Math.Exp(-4.0 * i / count);
                short v = (short)(Math.Sin(2 * Math.PI * hzAndMs[n] * i / Rate) * rise * fade * 7000);
                pcm[at * 2] = (byte)v; pcm[at * 2 + 1] = (byte)(v >> 8);
            }
        }
        return pcm;
    }

    // The sound of the test: one clear note that rings out.
    public static byte[] Ding { get { return Notes(1320, 600); } }

    // The microphone opens, or closes: two short notes, up or down. Nobody waits for it.
    public static void Cue(bool opens, string wanted)
    {
        byte[] pcm = opens ? Notes(660, 70, 990, 90) : Notes(990, 70, 660, 90);
        ThreadPool.QueueUserWorkItem(_ => Play(pcm, Rate, wanted));
    }
}
