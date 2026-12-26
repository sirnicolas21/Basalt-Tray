using System; using System.IO; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading;
// A stand-in Basalt that ends on Ctrl+C after 1.5 s of "saving", or (a file named "hang" beside bin) does not end.
static class P { static int Main(string[] a) { Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true });
    string app = Path.GetDirectoryName(Path.GetDirectoryName(typeof(P).Assembly.Location)); if (a.Length == 0 || a[0] != "serve") return 2;
    int port = 8080; for (int i = 0; i < a.Length - 1; i++) if (a[i] == "--port") port = int.Parse(a[i + 1]);
    Console.CancelKeyPress += (s, e) => { e.Cancel = true; Console.WriteLine("[server] stopping"); if (File.Exists(Path.Combine(app, "hang"))) return;
        new Thread(() => { Thread.Sleep(1500); File.WriteAllText(Path.Combine(app, "saved"), DateTime.Now.ToString("o")); Console.WriteLine("[server] stopped"); Environment.Exit(0); }).Start(); };
    var l = new TcpListener(IPAddress.Loopback, port); l.Start(); Console.WriteLine("[server] up");
    while (true) using (TcpClient c = l.AcceptTcpClient()) try { var s = c.GetStream(); var b = new byte[4096]; s.Read(b, 0, b.Length);
        byte[] body = Encoding.ASCII.GetBytes("{\"loaded\":false,\"paused\":false,\"loading\":false}"), head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
        s.Write(head, 0, head.Length); s.Write(body, 0, body.Length); } catch (IOException) { } } }      // a caller that gave up waiting
