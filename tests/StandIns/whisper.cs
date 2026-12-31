using System; using System.IO; using System.Net; using System.Net.Sockets; using System.Text;
// A stand-in for whisper.cpp's server: it says how it is, and "writes down" every recording as the same words.
static class P
{
    static int Main(string[] a)
    {
        int port = 8080; string path = "/inference", model = "";
        for (int i = 0; i + 1 < a.Length; i++) { if (a[i] == "--port") port = int.Parse(a[i + 1]); if (a[i] == "--inference-path") path = a[i + 1]; if (a[i] == "-m") model = a[i + 1]; }
        Console.WriteLine("stand-in speech program: " + string.Join(" ", a));
        if (!File.Exists(model)) { Console.Error.WriteLine("no model at " + model); return 3; }
        var l = new TcpListener(IPAddress.Loopback, port); l.Start();
        while (true)
            using (TcpClient c = l.AcceptTcpClient())
            using (NetworkStream s = c.GetStream())
            {
                try
                {
                    var head = new MemoryStream(); int b, ends = 0;
                    while (ends < 4 && (b = s.ReadByte()) >= 0) { head.WriteByte((byte)b); ends = b == (ends % 2 == 0 ? 13 : 10) ? ends + 1 : b == 13 ? 1 : 0; }
                    string h = Encoding.ASCII.GetString(head.ToArray()), first = h.Split((char)13)[0]; int length = 0;
                    foreach (string line in h.Split((char)10)) if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15).Trim());
                    var body = new byte[length]; for (int got = 0, n; got < length && (n = s.Read(body, got, length - got)) > 0; got += n) { }
                    string answer = first.StartsWith("GET /health") ? "{\"status\":\"ok\"}" : first.StartsWith("POST " + path + " ") ? "{\"text\":\" heard by the stand-in\\n\"}" : null;
                    byte[] o = Encoding.UTF8.GetBytes(answer ?? "File Not Found");
                    byte[] top = Encoding.ASCII.GetBytes("HTTP/1.1 " + (answer == null ? "404 Not Found" : "200 OK") + "\r\nContent-Type: application/json\r\nContent-Length: " + o.Length + "\r\nConnection: close\r\n\r\n");
                    s.Write(top, 0, top.Length); s.Write(o, 0, o.Length);
                }
                catch (IOException) { }
            }
    }
}
