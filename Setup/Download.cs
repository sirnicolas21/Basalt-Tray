using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

// One piece of background work: installing, updating or downloading. It carries what the work reports,
// what it asks the user, and whether it should stop.
class Job
{
    public volatile bool Cancelled;
    public Action<string> Progress = t => { };
    public Action<long, long, bool> Amount = (done, total, downloading) => { };     // bytes; not downloading: checking
    public Action<double> Share = share => { };     // how much of a program is here, from 0 to 1, and 0 again when all of it is
    public Func<string, bool> Confirm = question => false;
    public Action StopServer = () => { };       // before a file that Basalt has open is replaced
    readonly object gate = new object();
    readonly string logFile;
    bool logged;

    public Job(string logFile) { this.logFile = logFile; }

    // update.log holds the last job that had something to say.
    public void Log(string line)
    {
        lock (gate)
        {
            try
            {
                if (logFile == null) return;
                if (!logged) File.WriteAllText(Place.Ready(logFile), DateTime.Now + Environment.NewLine);
                logged = true;
                File.AppendAllText(logFile, line + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }

    public void Check() { if (Cancelled) throw new OperationCanceledException(); }
}

// What goes wrong with a server is an HttpRequestException: with a StatusCode when the server answered
// with an error, without one when it could not be reached or took too long.
static class Web
{
    const int AnswerWait = 20000, SilenceWait = 30000;      // milliseconds

    // One client for all servers. Waiting is limited in Ask and Read, not by the client.
    static readonly HttpClient client = Client();

    static HttpClient Client()
    {
        var c = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromMilliseconds(AnswerWait) })
            { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("BasaltTray");
        return c;
    }

    // Returns when the answer's headers are here. An error answer (400 and up) is thrown.
    // Redirects are followed by hand: a range has to reach the last server, and the first one has headers
    // that the last does not repeat. keep: stop at the first answer for which it is true.
    public static HttpResponseMessage Ask(string url, HttpMethod method, long from, Func<HttpResponseMessage, bool> keep)
    {
        for (int hop = 0; hop < 8; hop++)
        {
            var request = new HttpRequestMessage(method, url);
            if (from > 0) request.Headers.Range = new RangeHeaderValue(from, null);
            HttpResponseMessage a;
            using (var limit = new CancellationTokenSource(AnswerWait))
            {
                try { a = client.Send(request, HttpCompletionOption.ResponseHeadersRead, limit.Token); }
                catch (OperationCanceledException) { throw new HttpRequestException(Lang.T("The server did not answer in time.")); }
            }
            int code = (int)a.StatusCode;
            if (code > 399)
            {
                a.Dispose();
                throw new HttpRequestException(Lang.T("The server answered {0} ({1}).", code, a.ReasonPhrase), null, a.StatusCode);
            }
            string to = Header(a, "Location");
            if (code < 300 || to == null || (keep != null && keep(a))) return a;
            a.Dispose();
            // Only on to another web address, and never from a safe connection to an open one.
            Uri from0 = new Uri(url), next;
            if (!Uri.TryCreate(from0, to, out next) || !(next.Scheme == "https" || (next.Scheme == "http" && from0.Scheme == "http")))
                throw new HttpRequestException(Lang.T("The server sent on to an address that is not used: {0}", to));
            url = next.AbsoluteUri;
        }
        throw new HttpRequestException(Lang.T("Too many redirects."));
    }

    // A header of the answer itself (not one about its content), or null.
    public static string Header(HttpResponseMessage a, string name)
    {
        return a.Headers.TryGetValues(name, out IEnumerable<string> values) ? string.Join(", ", values) : null;
    }

    // Reads on, and gives up when the server sends nothing for half a minute.
    static int Read(Stream s, byte[] buffer, CancellationTokenSource limit)
    {
        limit.CancelAfter(SilenceWait);
        try { return s.ReadAsync(buffer, limit.Token).AsTask().GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { throw new IOException(Lang.T("The server stopped sending.")); }
        finally { limit.CancelAfter(Timeout.Infinite); }
    }

    public static string GetText(string url)
    {
        using (HttpResponseMessage a = Ask(url, HttpMethod.Get, 0, null))
        using (var limit = new CancellationTokenSource(SilenceWait))
        {
            try { return a.Content.ReadAsStringAsync(limit.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { throw new HttpRequestException(Lang.T("The server stopped sending.")); }
        }
    }

    public static Dictionary<string, object> GetJson(string url) { return Json.Object(GetText(url)); }

    public static object Value(Dictionary<string, object> d, string key)
    {
        object v;
        return d != null && d.TryGetValue(key, out v) ? v : null;
    }

    // The one file of a GitHub release with a wanted name (given in lower case). Null when there is none, or several.
    public static Dictionary<string, object> Asset(Dictionary<string, object> release, Func<string, bool> wanted)
    {
        var all = Value(release, "assets") as List<object>;
        if (all == null) return null;
        var found = all.OfType<Dictionary<string, object>>().Where(a =>
        {
            var name = Value(a, "name") as string;
            // The name becomes a file name here, so nothing that could leave the folder.
            return name != null && Regex.IsMatch(name, @"^\w[\w.-]*$") && wanted(name.ToLowerInvariant());
        }).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    public static long Size(Dictionary<string, object> asset) { return Long(Value(asset, "size")); }

    // A number from JSON as a whole number. 0 for anything else.
    public static long Long(object v)
    {
        try { return v == null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException) { return 0; }
    }

    // Downloads a release file and checks it against the SHA-256 that GitHub publishes for it.
    public static void Fetch(Dictionary<string, object> asset, string file, Job job, Action<long> percent)
    {
        string name = Value(asset, "name") as string, url = Value(asset, "browser_download_url") as string;
        string digest = Value(asset, "digest") as string ?? "";
        string want = digest.StartsWith("sha256:") ? digest.Substring(7).ToLowerInvariant() : "";
        long size = Size(asset);
        if (url == null || !Regex.IsMatch(want, @"^[0-9a-f]{64}\z")) throw new IOException(Lang.T("GitHub gave no checksum for {0}, so it was not installed.", name));
        // Named after what it will be, so that the part of another release's file is not continued with this one.
        string part = file + "." + want.Substring(0, 8) + ".part";
        foreach (string old in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileName(file) + "*.part"))
            if (!string.Equals(old, Path.GetFullPath(part), StringComparison.OrdinalIgnoreCase)) File.Delete(old);
        Download(url, part, size, job, Paced(n => { percent(size > 0 ? n * 100 / size : 0); job.Share(size > 0 ? (double)n / size : 0); }));
        job.Share(0);
        if (Sha256(part, job, n => { }) != want)
        {
            File.Delete(part);
            throw new IOException(Lang.T("Checksum mismatch on {0}. Nothing was installed.", name));
        }
        if (File.Exists(file)) File.Delete(file);
        File.Move(part, file);
    }

    // The server sends more than the file is long.
    sealed class TooLong : IOException { }

    // Fills the file "part" up to size bytes. What is in it already is kept, so a download that was
    // interrupted goes on from there. size 0: unknown, the whole answer is the file.
    public static void Download(string url, string part, long size, Job job, Action<long> progress)
    {
        var buffer = new byte[1 << 20];
        for (int failures = 0, restarts = 0; ; )
        {
            job.Check();
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (size > 0 && have > size) { File.Delete(part); have = 0; }
            if (size > 0 && have == size) return;
            long before = have;
            try
            {
                // From the first address each time: the link it redirects to is only good for a while.
                using (HttpResponseMessage a = Ask(url, HttpMethod.Get, have, null))
                {
                    if ((int)a.StatusCode > 299) throw new HttpRequestException(Lang.T("The server answered {0}.", (int)a.StatusCode));
                    if (have > 0 && a.StatusCode != HttpStatusCode.PartialContent) have = before = 0;   // it sends all of it again
                    using (Stream s = a.Content.ReadAsStream())
                    using (var limit = new CancellationTokenSource())
                    using (var f = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20))
                    {
                        for (int n; (n = Read(s, buffer, limit)) > 0; )
                        {
                            job.Check();
                            if (size > 0 && have + n > size) throw new TooLong();
                            f.Write(buffer, 0, n);
                            failures = 0;
                            progress(have += n);
                        }
                        f.Flush(true);      // on the disk, so that a part is what its length says after a power cut
                    }
                }
                if (size <= 0) return;
                if (have == before && ++failures > 5) throw new IOException(Lang.T("The download does not get any further."));
            }
            catch (Exception e)
            {
                if (!(e is HttpRequestException || e is IOException)) throw;
                int code = e is HttpRequestException http && http.StatusCode != null ? (int)http.StatusCode : 0;
                if (code == 416 || e is TooLong)
                {
                    // What is here is not part of that file. Once more from the start, and no more often than that.
                    File.Delete(part);
                    if (++restarts > 1) throw new IOException(Lang.T("The file on the server does not have the size that was announced."));
                }
                else if (code >= 400 && code < 500 && code != 408 && code != 429) throw;    // asking again does not help
                if (++failures > 5) throw;
                job.Log(e.Message + " Trying again.");
                for (int i = 0; i < failures * 20; i++) { job.Check(); Thread.Sleep(100); }
            }
        }
    }

    public static string Sha256(string file, Job job, Action<long> progress)
    {
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
        {
            var b = new byte[1 << 20];
            long done = 0;
            for (int n; (n = f.Read(b, 0, b.Length)) > 0; )
            {
                job.Check();
                sha.AppendData(b, 0, n);
                progress(done += n);
            }
            return Convert.ToHexStringLower(sha.GetHashAndReset());
        }
    }

    // Passes on at most two reports a second, for loops that come by often.
    public static Action<long> Paced(Action<long> report)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long last = -1000;
        return n => { if (clock.ElapsedMilliseconds - last < 500) return; last = clock.ElapsedMilliseconds; report(n); };
    }
}
