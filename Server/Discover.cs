using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

// Looks for Basalt on the networks that this PC is on.
static class Discover
{
    // Asks the 253 other addresses around each of this PC's own whether Basalt answers there, on private networks only:
    // those are 10.x, 172.16 to 172.31 and 192.168.x, a VPN's among them. No key is sent.
    // listed: the addresses on the user's list. Returns a name and an address for each Basalt that answered, and as a third part
    // the listed address when it is that one, which the list has by its name. Null when this PC is on no such network.
    public static List<string[]> Run(int[] ports, string[] listed)
    {
        var hosts = new List<string>();
        var own = new HashSet<string>();
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
            {
                if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                byte[] b = a.Address.GetAddressBytes();
                bool home = b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
                if (!home) continue;
                own.Add(a.Address.ToString());
                for (int i = 1; i < 255; i++) hosts.Add(b[0] + "." + b[1] + "." + b[2] + "." + i);
            }
        }
        if (own.Count == 0) return null;
        var found = new List<string[]>();
        // An answer is short. Whatever sends more is not taken in. And the addresses are not all tried in the same moment.
        using (var gate = new SemaphoreSlim(96))
        using (var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromMilliseconds(700) })
            { Timeout = TimeSpan.FromMilliseconds(2500), MaxResponseContentBufferSize = 65536 })
        {
            Task<Dictionary<string, string>> names = Numbers(listed);
            var asked = new List<Task<string[]>>();
            foreach (string host in hosts.Distinct().Where(h => !own.Contains(h)))
                foreach (int port in ports) asked.Add(One(http, gate, host, port));
            Task.WaitAll(asked.ToArray());
            Dictionary<string, string> known = names.Result;
            foreach (Task<string[]> t in asked)
            {
                string[] f = t.Result;
                if (f == null || found.Any(o => o[1] == f[1])) continue;
                string same;
                known.TryGetValue(f[1], out same);
                found.Add(new[] { f[0], f[1], same });
            }
        }
        return found;
    }

    // The servers that the list has by name, under the number that each name stands for now: http://number:port, to the listed address.
    // A name that is not found in a moment is left out. Throws nothing.
    static async Task<Dictionary<string, string>> Numbers(string[] listed)
    {
        var known = new Dictionary<string, string>();
        var asked = new List<Tuple<string, int, Task<IPAddress[]>>>();
        foreach (string address in listed)
        {
            Uri u;
            IPAddress ip;
            if (!Uri.TryCreate(address, UriKind.Absolute, out u) || u.Scheme != "http" || IPAddress.TryParse(u.Host.Trim('[', ']'), out ip)) continue;
            try { asked.Add(Tuple.Create(address, u.Port, Dns.GetHostAddressesAsync(u.Host))); }
            catch (Exception e) when (e is SocketException || e is ArgumentException) { }
        }
        if (asked.Count == 0) return known;
        Task all = Task.WhenAll(asked.Select(a => a.Item3));
        Forget(all);
        await Task.WhenAny(all, Task.Delay(1500)).ConfigureAwait(false);
        foreach (var a in asked)
        {
            if (a.Item3.Status != TaskStatus.RanToCompletion) { Forget(a.Item3); continue; }
            foreach (IPAddress ip in a.Item3.Result)
                if (ip.AddressFamily == AddressFamily.InterNetwork) known["http://" + ip + ":" + a.Item2] = a.Item1;
        }
        return known;
    }

    // pc itself, or pc with a network's ending, as in pc.local or pc.lan.
    static bool Named(string host, string pc)
    {
        return pc.Length > 0 && host.StartsWith(pc, StringComparison.OrdinalIgnoreCase) && (host.Length == pc.Length || host[pc.Length] == '.');
    }

    // The host is this PC itself: its name, with or without what a network adds to it, or one of its own addresses.
    public static bool Own(string host)
    {
        string h = host.Trim('[', ']'), whole = "";
        try { whole = Dns.GetHostName(); } catch (SocketException) { }      // the name in full: Windows' short one ends after 15 letters
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || Named(h, Environment.MachineName) || Named(h, whole)) return true;
        IPAddress ip;
        if (!IPAddress.TryParse(h, out ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        try
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                foreach (UnicastIPAddressInformation a in n.GetIPProperties().UnicastAddresses)
                    if (a.Address.Equals(ip)) return true;
        }
        catch (NetworkInformationException) { }
        return false;
    }

    static async Task<string[]> One(HttpClient http, SemaphoreSlim gate, string host, int port)
    {
        bool held = false;
        try
        {
            await gate.WaitAsync().ConfigureAwait(false);
            held = true;
            using (var probe = new TcpClient())
            {
                Task connect = probe.ConnectAsync(host, port);
                if (await Task.WhenAny(connect, Task.Delay(600)).ConfigureAwait(false) != connect) { Forget(connect); return null; }
                await connect.ConfigureAwait(false);
            }
            string at = "http://" + host + ":" + port;
            using (HttpResponseMessage a = await http.GetAsync(at + "/health").ConfigureAwait(false))
            {
                if ((int)a.StatusCode != 200) return null;
                string body = await a.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (body.Length > 4000 || !Json.Object(body).ContainsKey("loaded")) return null;
            }
            string name = host;
            try
            {
                Task<IPHostEntry> who = Dns.GetHostEntryAsync(host);
                if (await Task.WhenAny(who, Task.Delay(900)).ConfigureAwait(false) == who)
                {
                    string full = (await who.ConfigureAwait(false)).HostName ?? "";
                    IPAddress ip;
                    if (full.Length > 0 && !IPAddress.TryParse(full, out ip)) name = Plain(full.Split('.')[0], host);
                }
                else Forget(who);
            }
            catch (Exception e) when (e is SocketException || e is ArgumentException) { }
            return new[] { name, at };
        }
        catch (Exception)
        {
            return null;        // any device may be at an address, and answer anything: that is then no Basalt, and the search goes on
        }
        finally
        {
            if (held) gate.Release();
        }
    }

    // A device's name for itself, as a name to show: letters, digits and hyphens, and not long. Else its number.
    static string Plain(string name, string number)
    {
        string kept = new string(name.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(40).ToArray());
        return kept.Length > 0 ? kept : number;
    }

    // A task that is waited for no longer may still fail: that is looked at, so that it is no unobserved error.
    static void Forget(Task t) { t.ContinueWith(x => { var ignored = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
}
