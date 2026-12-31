using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Turning a recording into words, by a speech server: this PC's own (see Ear), or one on another PC that takes recordings
// the way OpenAI's servers do. Basalt itself has no ear.
static class Speech
{
    public const string Path = "/v1/audio/transcriptions";
    // whisper.cpp's own server, started by hand with its defaults, listens at the second one.
    static readonly string[] Paths = { Path, "/inference" };

    static readonly HttpClient client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(4) })
        { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 1024 * 1024 };

    // The words in a recording, as one line. Empty: there were none. seconds: how long it is. language: "auto", or as in "el".
    // wait: in ms. On a worker thread. What goes wrong is thrown as Server's requests throw it, and Why has the words for it.
    public static string Hear(string at, string key, byte[] wav, double seconds, string language, int wait)
    {
        HttpRequestException last = null;
        foreach (string path in Paths)
        {
            try { return Words(Send(at + path, key, wav, seconds, language, wait)); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { last = e; }      // not at this path
        }
        throw last;
    }

    // Whether the server at an address takes recordings: it is given a second of silence. Null: it does, else why not.
    public static string Cannot(string at, string key)
    {
        try { Hear(at, key, Mic.Wav(new byte[Mic.Rate * 2]), 1, "auto", 30000); return null; }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is System.Text.Json.JsonException) { return Why(e); }
    }

    static string Send(string url, string key, byte[] wav, double seconds, string language, int wait)
    {
        var fields = new Dictionary<string, string> { { "model", "whisper-1" }, { "response_format", "json" }, { "temperature", "0" } };
        if (language != "auto") fields["language"] = language;
        // Whisper listens to half a minute at a time, however short the recording is. whisper.cpp can be told to listen to less,
        // which is faster. Less than two thirds makes it mishear. Other servers do not know this word, and leave it.
        if (seconds <= 12) fields["audio_ctx"] = "1000";
        // The form is written out here, with its names in quotes as curl and the browsers write them: .NET's own leaves the quotes
        // out, and not every server reads that.
        string edge = "----BasaltTray" + Guid.NewGuid().ToString("N");
        var body = new MemoryStream();
        Action<string> line = t => { byte[] b = Encoding.UTF8.GetBytes(t + "\r\n"); body.Write(b, 0, b.Length); };
        foreach (KeyValuePair<string, string> f in fields) { line("--" + edge); line("Content-Disposition: form-data; name=\"" + f.Key + "\""); line(""); line(f.Value); }
        line("--" + edge); line("Content-Disposition: form-data; name=\"file\"; filename=\"speech.wav\""); line("Content-Type: audio/wav"); line("");
        body.Write(wav, 0, wav.Length);
        line(""); line("--" + edge + "--");
        using (var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body.ToArray()) })
        using (var limit = new CancellationTokenSource(wait))
        {
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=" + edge);
            // A key is one line. One with a line break in it would put a line of its own into the request.
            if (key.Length > 0 && !key.Any(char.IsControl)) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            try
            {
                using (HttpResponseMessage a = client.Send(request, HttpCompletionOption.ResponseContentRead, limit.Token))
                {
                    if ((int)a.StatusCode > 299) throw new HttpRequestException("The speech server answered " + (int)a.StatusCode + ".", null, a.StatusCode);
                    return a.Content.ReadAsStringAsync(limit.Token).GetAwaiter().GetResult();
                }
            }
            catch (OperationCanceledException) { throw new TimeoutException(); }
        }
    }

    // What the answer says was spoken. A model writes a note in brackets where it heard no speech at all: that is no words.
    public static string Words(string answer)
    {
        object v;
        string t = Json.Object(answer).TryGetValue("text", out v) ? v as string ?? "" : "";
        t = string.Join(" ", t.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        t = Regex.Replace(t, @"\[[^\]]{0,40}\]|\([^)]{0,40}\)", m => Regex.IsMatch(m.Value, @"(?i)blank|silence|music|noise|inaudible|applause|laugh|sound") ? "" : m.Value).Trim();
        return t.Length > 8000 ? t.Substring(0, 8000) : t;
    }

    // What went wrong, for the user.
    public static string Why(Exception e)
    {
        var http = e as HttpRequestException;
        int code = http != null && http.StatusCode != null ? (int)http.StatusCode : 0;
        return e is TimeoutException ? Lang.T("The speech server took too long.")
            : code == 401 || code == 403 ? Lang.T("The speech server does not accept the key.")
            : code == 404 || code == 501 || code == 405 ? Lang.T("That server does not take speech. Basalt itself cannot: it needs a speech server.")
            : code != 0 ? Lang.T("The speech server answered {0}.", code)
            : http != null ? Lang.T("The speech server does not answer.") : Lang.T("The speech server's answer could not be read.");
    }
}
