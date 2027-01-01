using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// A picture that goes with a question: whole, as Basalt gets it, and small, for the window.
sealed class Picture
{
    public const int Most = 8;      // with one question
    // Basalt takes 32 MB and 64 megapixels. What is within that goes as it is, so that small print stays readable.
    const int LongestSent = 24 * 1024 * 1024, LongestFile = 200 * 1024 * 1024;
    const long MostPixels = 60000000;
    const int SmallHeight = 192;

    static readonly string[] Kinds = { ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".avif" };
    public static string Pattern { get { return string.Join(";", Kinds.Select(k => "*" + k)); } }

    public string Name { get; private set; }
    public string Address { get; private set; }         // holds all of it: data:image/png;base64,…
    public BitmapSource Small { get; private set; }

    // Whether a paste or a drop brings pictures. A text goes before one, as Office copies a picture of the text along with it.
    public static bool In(IDataObject d)
    {
        return Files(d).Count > 0 || !d.GetDataPresent(DataFormats.UnicodeText) && (d.GetDataPresent("PNG") || d.GetDataPresent(DataFormats.Bitmap));
    }

    static List<string> Files(IDataObject d)
    {
        var all = d.GetDataPresent(DataFormats.FileDrop) ? d.GetData(DataFormats.FileDrop) as string[] : null;
        return (all ?? new string[0]).Where(f => Kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
    }

    // The pictures of a paste or a drop, each still to be made: that can take a moment, and needs the clipboard no more.
    public static List<Func<Picture>> From(IDataObject d)
    {
        List<string> files = Files(d);
        if (files.Count > 0) return From(files);
        // As a PNG it has its colours right. The plain one often claims to be transparent all over.
        if (d.GetDataPresent("PNG") && d.GetData("PNG") is MemoryStream png)
        {
            byte[] raw = png.ToArray();
            return new List<Func<Picture>> { () => Of(raw, "") };
        }
        if (!(d.GetData(DataFormats.Bitmap, true) is BitmapSource plain)) return new List<Func<Picture>>();
        byte[] made = Write(new PngBitmapEncoder(), new FormatConvertedBitmap(plain, PixelFormats.Bgr24, null, 0));
        return new List<Func<Picture>> { () => Of(made, "") };
    }

    public static List<Func<Picture>> From(IEnumerable<string> files)
    {
        return files.Select(f => (Func<Picture>)(() =>
        {
            if (new FileInfo(f).Length > LongestFile) throw new IOException(Lang.T("The file is too large."));
            return Of(File.ReadAllBytes(f), Path.GetFileName(f));
        })).ToList();
    }

    // The file that the model was given, and what a file of it ends in.
    public byte[] Raw { get { return Convert.FromBase64String(Address.Substring(Address.IndexOf(',') + 1)); } }
    public string Ending { get { return Address.StartsWith("data:image/jpeg", StringComparison.Ordinal) ? ".jpg" : ".png"; } }

    // All of it as a picture, upright. Throws what Of throws.
    public BitmapSource Whole()
    {
        byte[] raw = Raw;
        Rotation turn;
        using (var s = new MemoryStream(raw)) turn = Turn(BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0]);
        return Read(raw, turn, 0);
    }

    // From a picture that the tray made itself, as a PNG.
    public static Picture From(byte[] png, string name) { return Of(png, name); }

    // From what a file holds. Throws when Windows cannot read that as a picture.
    static Picture Of(byte[] raw, string name)
    {
        int wide, high;
        Rotation turn;
        using (var s = new MemoryStream(raw))
        {
            BitmapFrame first = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            wide = first.PixelWidth;
            high = first.PixelHeight;
            turn = Turn(first);
        }
        bool jpeg = raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8, png = raw.Length > 4 && raw[0] == 0x89 && raw[1] == 'P' && raw[2] == 'N' && raw[3] == 'G';
        long pixels = (long)wide * high;
        byte[] sent = raw;
        if (!jpeg && !png || raw.Length > LongestSent || pixels > MostPixels)
        {
            BitmapSource all = Read(raw, turn, pixels > MostPixels ? (int)(high * Math.Sqrt((double)MostPixels / pixels)) : 0);
            sent = Write(new PngBitmapEncoder(), all);
            jpeg = sent.Length > LongestSent;
            if (jpeg) sent = Write(new JpegBitmapEncoder { QualityLevel = 92 }, all);
        }
        return new Picture { Name = name, Address = "data:image/" + (jpeg ? "jpeg" : "png") + ";base64," + Convert.ToBase64String(sent), Small = Read(raw, turn, Math.Min(high, SmallHeight)) };
    }

    // How a phone was held is a note in the file, and the pixels lie as the camera had them.
    static Rotation Turn(BitmapFrame of)
    {
        try
        {
            object how = of.Metadata is BitmapMetadata m ? m.GetQuery("System.Photo.Orientation") : null;
            return how is ushort n ? n == 3 ? Rotation.Rotate180 : n == 6 ? Rotation.Rotate90 : n == 8 ? Rotation.Rotate270 : Rotation.Rotate0 : Rotation.Rotate0;
        }
        catch (Exception e) when (e is NotSupportedException || e is ArgumentException || e is InvalidOperationException || e is IOException) { return Rotation.Rotate0; }
    }

    // high: how many lines of pixels it shall have, 0 for all.
    static BitmapSource Read(byte[] raw, Rotation turn, int high)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        b.Rotation = turn;
        if (high > 0) b.DecodePixelHeight = high;
        b.StreamSource = new MemoryStream(raw);
        b.EndInit();
        b.Freeze();
        return b;
    }

    static byte[] Write(BitmapEncoder with, BitmapSource b)
    {
        with.Frames.Add(BitmapFrame.Create(b));
        using (var s = new MemoryStream()) { with.Save(s); return s.ToArray(); }
    }
}
