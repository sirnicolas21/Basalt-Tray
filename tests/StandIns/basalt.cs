using System; using System.IO; using System.Net; using System.Net.Sockets; using System.Text;
static class P {
    static int Main(string[] a) { Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
        string app = Path.GetDirectoryName(Path.GetDirectoryName(typeof(P).Assembly.Location));
        if (a.Length > 0 && a[0] == "doctor") {
            bool fail = File.Exists(Path.Combine(app, "fail-doctor"));
            Console.WriteLine(fail ? "doctor: a check failed (stand-in)" : "doctor: all checks passed (stand-in)");
            return fail ? 1 : 0; }
        if (a.Length > 0 && a[0] == "serve") {
            int port = 8080; for (int i = 0; i < a.Length - 1; i++) if (a[i] == "--port") port = int.Parse(a[i + 1]);
            Console.WriteLine("[server] stand-in started with: " + string.Join(" ", a)); Console.WriteLine("PATH=" + Environment.GetEnvironmentVariable("PATH") + " PYTHONPATH=" + Environment.GetEnvironmentVariable("PYTHONPATH"));
            var l = new TcpListener(IPAddress.Loopback, port); l.Start();
            while (true) using (TcpClient c = l.AcceptTcpClient()) try {
                var s = c.GetStream(); var b = new byte[4096]; s.Read(b, 0, b.Length);
                byte[] body = Encoding.ASCII.GetBytes("{\"loaded\":false,\"paused\":false,\"loading\":false}");
                byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                s.Write(head, 0, head.Length); s.Write(body, 0, body.Length); } catch (IOException) { } }      // a caller that gave up waiting
        return 2; } }
