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
    // words: names and terms that the model should know how to write. second: another language that is spoken too, or empty.
    // wait: in ms, for each time it is sent. On a worker thread. What goes wrong is thrown as Server's requests throw it, and
    // Why has the words for it.
    public static string Hear(string at, string key, byte[] wav, double seconds, string language, int wait, string words = "", string second = "")
    {
        // With two languages the model finds out which one it hears. A word or two it can take for any language on earth, and
        // writes them down in that one: then it is asked again, for the usual one.
        bool two = language != "auto" && second.Length > 0 && second != "auto" && second != language;
        string answer = Ask(at, key, wav, seconds, two ? "auto" : language, wait, words, two);
        string heard = two ? Tongue(answer) : "";
        if (heard.Length > 0 && !Is(heard, language) && !Is(heard, second)) answer = Ask(at, key, wav, seconds, language, wait, words, false);
        return Words(answer);
    }

    // The languages as whisper names them in its answers. Other servers give the code.
    static readonly Dictionary<string, string> Names = new Dictionary<string, string> { { "el", "greek" }, { "en", "english" }, { "de", "german" }, { "fr", "french" },
        { "es", "spanish" }, { "it", "italian" }, { "pt", "portuguese" }, { "nl", "dutch" }, { "pl", "polish" }, { "tr", "turkish" }, { "ru", "russian" }, { "uk", "ukrainian" },
        { "bg", "bulgarian" }, { "ro", "romanian" }, { "sv", "swedish" }, { "ja", "japanese" }, { "zh", "chinese" } };

    static bool Is(string heard, string code) { string name; return heard == code || Names.TryGetValue(code, out name) && heard == name; }

    // The language that the answer says was spoken. Empty: it does not say.
    static string Tongue(string answer)
    {
        object v;
        return Json.Object(answer).TryGetValue("language", out v) ? (v as string ?? "").Trim().ToLowerInvariant() : "";
    }

    static string Ask(string at, string key, byte[] wav, double seconds, string language, int wait, string words, bool which)
    {
        HttpRequestException last = null;
        foreach (string path in Paths)
        {
            try { return Send(at + path, key, wav, seconds, language, wait, words, which); }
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

    // which: the answer is to say which language was spoken. whisper.cpp would work out how likely each one is, which takes a
    // second more and is not needed.
    static string Send(string url, string key, byte[] wav, double seconds, string language, int wait, string words, bool which)
    {
        var fields = new Dictionary<string, string> { { "model", "whisper-1" }, { "response_format", which ? "verbose_json" : "json" }, { "temperature", "0" } };
        if (which) fields["no_language_probabilities"] = "true";
        if (language != "auto") fields["language"] = language;
        words = new string((words ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (words.Length > 0) fields["prompt"] = words;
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
