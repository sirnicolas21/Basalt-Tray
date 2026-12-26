using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;

// What one look at a server brought.
class Probe
{
    public Server.Look Look;                        // how it is, or why that is not known
    public Dictionary<string, double> Figures;      // null: none came
    public ExpertMap.Sample Sample;                 // its map, when that was asked for and it has one
    public bool NoKey, BadKey;                      // it asks for a key and none was given, it turned the key down
    public bool Asked, Lost;                        // its figures were asked for. Lost: and did not come, though no key was in the way
    public bool Mapless;                            // it was asked for its map, and its model has none

    // On a worker thread. Whatever an answer does to this, it ends here.
    public static Probe Safe(string at, string key, bool figures, bool map)
    {
        try { return Ask(at, key, figures, map); }
        catch (Exception) { return new Probe { Look = new Server.Look { Silent = true } }; }
    }

    // On a worker thread. Asks one Basalt how it is, and for its figures once it has said that it is Basalt:
    // only then is it given the key. figures and map: what to ask for after that.
    public static Probe Ask(string at, string key, bool figures, bool map)
    {
        var a = new Probe { Look = Server.Ask(at) };
        Dictionary<string, object> h = a.Look.Health;
        if (h == null) return a;
        if (Flag(h, "api_key") && key.Length == 0) { a.NoKey = true; return a; }
        if (!figures) return a;
        a.Asked = true;
        try
        {
            Dictionary<string, double> d = Figure.Parse(Server.Send(at, key, "GET", "/metrics?format=prometheus", null, 6000));
            if (d.ContainsKey("basalt_requests_running")) a.Figures = d;
        }
        catch (HttpRequestException e)
        {
            bool no = e.StatusCode == HttpStatusCode.Unauthorized || e.StatusCode == HttpStatusCode.Forbidden;
            a.NoKey = no && key.Length == 0;
            a.BadKey = no && key.Length > 0;
        }
        catch (Exception e) when (e is TimeoutException || e is IOException) { }       // the state is shown without figures
        a.Lost = a.Figures == null && !a.NoKey && !a.BadKey;
        if (a.Figures == null || !map || !Flag(h, "loaded")) return a;
        try
        {
            a.Sample = ExpertMap.Read(Server.Send(at, key, "GET", "/metrics", null, 6000));
            a.Mapless = a.Sample == null;
        }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is System.Text.Json.JsonException) { }    // and without a map
        return a;
    }

    public static bool Flag(Dictionary<string, object> h, string key)
    {
        object v;
        return h != null && h.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    // A text of an answer, as one line of a length that can be shown: the answer may be another PC's.
    public static string Word(Dictionary<string, object> h, string key)
    {
        object v;
        string s = h != null && h.TryGetValue(key, out v) ? v as string : null;
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Length > 80) s = s.Substring(0, 80) + "…";
        return s.Any(char.IsControl) ? new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()) : s;
    }
}
