using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

// What Quick ask remembers: a Hindsight server (github.com/vectorize-io/hindsight), asked over its HTTP interface.
// Looking something up there takes no language model. Keeping something does, and Hindsight does that on its own time.
class Memory
{
    const string Root = "/v1/default/banks";

    // What a look brought. Late, Missing and Failed name what did not come, so that the user is told and not left to guess.
    public class Found
    {
        public List<string> Facts = new List<string>();
        public bool Late, Refused, Failed;
        public List<string> Missing = new List<string>();       // banks to read from that are not there
        public string Trouble
        {
            get
            {
                return Refused ? Lang.T("Hindsight does not accept the key") : Failed ? Lang.T("Hindsight does not answer")
                    : Late ? Lang.T("Some memories came too late") : Missing.Count > 0 ? Lang.T("There is no memory bank {0}", Missing[0]) : null;
            }
        }
    }

    public class Bank { public string Id; public int Facts; }

    readonly Settings.Remote at;
    readonly Settings.Bot use;

    // at: the Hindsight server. use: whose memory it is.
    public Memory(Settings.Remote at, Settings.Bot use) { this.at = at; this.use = use; }

    static string Path(string bank) { return Root + "/" + Uri.EscapeDataString(bank); }

    // The facts that have to do with the question. wait: how long all of it may take, in ms. Throws nothing.
    // Of the other banks only the observations are read: those are what Hindsight made of the single facts, and it sorts
    // what it found with a model of its own, which on a small server takes many seconds for a bank with hundreds of facts.
    public Found Recall(string question, int wait)
    {
        var all = new Found();
        if (question.Length > 800) question = question.Substring(0, 800);
        if (!question.Any(char.IsLetterOrDigit)) return all;
        var banks = new[] { use.Bank }.Concat(use.Also.Where(b => b != use.Bank)).ToArray();
        var asked = banks.Select(b => Task.Run(() => One(b, question, wait))).ToArray();
        Task.WaitAll(asked);
        var seen = new HashSet<string>();
        for (int i = 0; i < asked.Length; i++)
        {
            Found f = asked[i].Result;
            all.Late |= f.Late; all.Refused |= f.Refused; all.Failed |= f.Failed;
            if (i > 0) all.Missing.AddRange(f.Missing);     // its own bank is made with the first memory
            all.Facts.AddRange(f.Facts.Where(seen.Add));
        }
        return all;
    }

    Found One(string bank, string question, int wait)
    {
        var f = new Found();
        var body = new Dictionary<string, object> { { "query", question }, { "budget", "low" }, { "max_tokens", 1000 }, { "include", new Dictionary<string, object> { { "entities", null } } } };
        if (bank != use.Bank) body["types"] = new[] { "observation" };
        try
        {
            object o;
            var d = Json.Object(Server.Send(at.Address, at.Key, "POST", Path(bank) + "/memories/recall", JsonSerializer.Serialize(body), wait));
            var results = d.TryGetValue("results", out o) ? o as List<object> : null;
            foreach (var r in (results ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                string text = r.TryGetValue("text", out o) ? o as string : null;
                if (string.IsNullOrWhiteSpace(text)) continue;
                f.Facts.Add(OneLine(text));
                if (f.Facts.Count == 25) break;
            }
        }
        catch (HttpRequestException e)
        {
            if (e.StatusCode == HttpStatusCode.NotFound) f.Missing.Add(bank);
            else if (e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden) f.Refused = true;
            else f.Failed = true;
        }
        catch (TimeoutException) { f.Late = true; }
        catch (Exception e) when (e is IOException || e is JsonException) { f.Failed = true; }
        return f;
    }

    static string OneLine(string s)
    {
        s = string.Join(" ", s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 600 ? s.Substring(0, 600) + "…" : s;
    }

    // Every bank of a server. Throws as Server.Send does, and JsonException.
    public static List<Bank> Banks(Settings.Remote at)
    {
        var all = new List<Bank>();
        for (int page = 0; page < 20; page++)
        {
            object o;
            var d = Json.Object(Server.Send(at.Address, at.Key, "GET", Root + "?limit=100&offset=" + all.Count, null, 6000));
            var some = d.TryGetValue("banks", out o) ? o as List<object> : null;
            if (some == null) throw new JsonException("There are no banks in the answer.");
            foreach (var b in some.OfType<Dictionary<string, object>>())
                if (b.TryGetValue("bank_id", out o) && o is string && Settings.BankName((string)o))
                    all.Add(new Bank { Id = (string)o, Facts = b.TryGetValue("fact_count", out o) && o is int ? (int)o : 0 });
            if (some.Count < 100) break;
        }
        return all;
    }

    // The same, with what is wrong in words, or null.
    public static string Ask(Settings.Remote at, out List<Bank> got)
    {
        got = null;
        try { got = Banks(at); return null; }
        catch (HttpRequestException e)
        {
            return e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden ? Lang.T("Hindsight does not accept the key")
                : e.StatusCode != null ? Lang.T("That is not a Hindsight server") : Lang.T("Hindsight does not answer");
        }
        catch (JsonException) { return Lang.T("That is not a Hindsight server"); }
        catch (Exception e) when (e is TimeoutException || e is IOException) { return Lang.T("Hindsight does not answer"); }
    }

    // Hands a conversation over. Hindsight answers at once, and takes the facts out of it later. The same id again replaces
    // what was kept under it. Throws as Server.Send does.
    public void Keep(string id, string conversation, int wait)
    {
        // Its own bank is made with a word on what is worth keeping. One that is there is never touched: PUT replaces.
        if (!Banks(at).Any(b => b.Id == use.Bank))
            Server.Send(at.Address, at.Key, "PUT", Path(use.Bank), JsonSerializer.Serialize(new Dictionary<string, object> {
                { "name", use.Bank },
                { "retain_mission", "These are short conversations with an assistant in the Windows tray. Keep what stays useful later: the user's preferences, "
                    + "decisions, projects, people, names and terms, and answers they accepted. Leave out small talk, and what a text says that was only translated, corrected or summarized." } }), wait);
        var item = new Dictionary<string, object> {
            { "content", conversation }, { "context", "Quick ask conversation in BasaltTray" }, { "document_id", id },
            { "timestamp", DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture) },
            { "tags", new[] { "quick-ask", "bot:" + use.Name } } };
        Server.Send(at.Address, at.Key, "POST", Path(use.Bank) + "/memories",
            JsonSerializer.Serialize(new Dictionary<string, object> { { "items", new[] { item } }, { "async", true } }), wait);
    }

    // The Hindsight server that its own add-on for coding agents is set to on this PC, to suggest it. Null: none is named there.
    public static string Suggested(string home)
    {
        try
        {
            object o;
            var d = Json.Object(File.ReadAllText(System.IO.Path.Combine(home, ".hindsight", "coding-agent.json")));
            return d.TryGetValue("apiUrl", out o) && o is string ? Settings.Address((string)o, 8888) : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException) { return null; }
    }
}
