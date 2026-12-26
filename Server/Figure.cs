using System;
using System.Collections.Generic;
using System.Globalization;

// Reads the figures that Basalt gives of itself.
static class Figure
{
    // The figures that are shown, each with the most that it can be. One below zero or above that is no figure:
    // a server that is not well sent it. It is left out, and shown like one that is missing.
    static readonly Dictionary<string, double> most = new Dictionary<string, double>
    {
        { "basalt_decode_tokens_per_second", 99999 }, { "basalt_prefill_tokens_per_second", 999999 },
        { "basalt_gpu_memory_used_bytes", 1e13 }, { "basalt_gpu_memory_total_bytes", 1e13 }, { "basalt_gpu_temperature_celsius", 200 },
        { "basalt_requests_running", 9999 }, { "basalt_requests_waiting", 9999 }, { "basalt_request_slots", 9999 },
        { "basalt_kv_cache_used_tokens", 1e9 }, { "basalt_kv_cache_capacity_tokens", 1e9 },
    };

    // Prometheus text: name{labels} value. Labels are dropped, and the first series of a name is kept.
    // A value that is no number, or beyond what that figure can be, is left out: what draws these relies on plain numbers.
    // Basalt has a few dozen figures. An answer with thousands is not kept whole: it may be another PC's.
    public static Dictionary<string, double> Parse(string text)
    {
        var d = new Dictionary<string, double>();
        foreach (string line in text.Split(new[] { '\n' }))
        {
            if (d.Count >= 2000) break;
            if (line.Length == 0 || line[0] == '#') continue;
            int name = line.IndexOfAny(new[] { '{', ' ' }), value = line.LastIndexOf(' ');
            double v, top;
            if (name <= 0 || !double.TryParse(line.Substring(value + 1), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out v)) continue;
            string key = line.Substring(0, name);
            bool plain = most.TryGetValue(key, out top) ? v >= 0 && v <= top : Math.Abs(v) <= 1e15;
            if (plain && !d.ContainsKey(key)) d[key] = v;
        }
        return d;
    }
}
