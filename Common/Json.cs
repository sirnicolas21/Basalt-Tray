using System;
using System.Collections.Generic;
using System.Text.Json;

// JSON as plain values: Dictionary<string, object> for an object, List<object> for a list,
// and string, bool, int, long, double or null for the rest. A text that is not JSON throws JsonException.
static class Json
{
    public static object Read(string text)
    {
        using JsonDocument d = JsonDocument.Parse(text);
        try { return Plain(d.RootElement); }
        // Half of a character that takes two \u, as in "\ud83d", is found only when the text is taken out.
        catch (InvalidOperationException e) { throw new JsonException("A text in the JSON cannot be read.", e); }
    }

    // For a text that has to be an object.
    public static Dictionary<string, object> Object(string text)
    {
        return Read(text) as Dictionary<string, object> ?? throw new JsonException("The JSON is not an object.");
    }

    // The "percent" of an answer of /health, 0 to 100. -1 when it has none, or what it has is no number.
    public static int Percent(Dictionary<string, object> health)
    {
        object v;
        if (health == null || !health.TryGetValue("percent", out v)) return -1;
        double p = v is int ? (int)v : v is long ? (long)v : v is double ? (double)v : double.NaN;
        return double.IsNaN(p) ? -1 : (int)Math.Round(Math.Max(0, Math.Min(100, p)));
    }

    static object Plain(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var d = new Dictionary<string, object>();
                foreach (JsonProperty p in e.EnumerateObject()) d[p.Name] = Plain(p.Value);     // a name given twice: the last one counts
                return d;
            case JsonValueKind.Array:
                var list = new List<object>();
                foreach (JsonElement v in e.EnumerateArray()) list.Add(Plain(v));
                return list;
            case JsonValueKind.String: return e.GetString();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number:
                if (!e.TryGetInt64(out long n)) return e.GetDouble();
                if (n >= int.MinValue && n <= int.MaxValue) return (int)n;      // boxed as an int, which is what the readers ask for
                return n;
            default: return null;
        }
    }
}
