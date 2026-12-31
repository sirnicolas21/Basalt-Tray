using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using static Light;
using Brush = System.Windows.Media.SolidColorBrush;

// One Basalt in the servers window: what the last looks at it brought, and how that is shown.
sealed class ServerCard : INotifyPropertyChanged
{
    public Settings.Remote At;          // null: this PC, or one that was only found
    public bool Found;                  // found on the network, and not on the user's list
    public Server.Look Look;            // the last look at it. Null: none yet, or this PC's Basalt does not run
    public Dictionary<string, object> Health;       // what it said of itself then, or null
    public Dictionary<string, double> Stats;        // its figures, or null
    public bool NoKey, BadKey;          // it asks for a key and none is kept for it, it turned its key down
    public bool Mapless;                // its model has no expert map
    public bool Asking, Again, Down;    // a look is on its way, one more is wanted right after it, this PC's Basalt does not run
    public bool Absent;                 // Basalt is not installed on this PC
    public bool Asked;                  // the last look asked for its figures
    public int Missed;                  // looks in a row that nothing answered
    public int Lost;                    // looks in a row whose figures did not come, though they were asked for and no key was in the way
    public long Ms = -1;
    public readonly List<float> Speeds = new List<float>();     // tokens a second at each look, the newest last
    public bool Here { get { return At == null && !Found; } }
    double Stat(string name) { double v; return Stats != null && Stats.TryGetValue("basalt_" + name, out v) ? v : double.NaN; }
    // Tokens a second as a figure that can be drawn: 0 where the server gives none.
    double Rate { get { double v = Stat("decode_tokens_per_second"); return v > 0 ? v : 0; } }

    // What a look brought. Null: this PC's Basalt does not run, so there was nothing to ask.
    // False: it is no news yet, and what is known stays.
    public bool Take(Probe a)
    {
        Server.Look look = a == null ? null : a.Look;
        if (look != null)
        {
            // One look that nothing answered is no news yet: a busy PC or a network does that now and then.
            if (look.Silent && Health != null && Missed == 0) { Missed = 1; return false; }
            Missed = look.Silent ? Math.Min(9, Missed + 1) : 0;
        }
        Look = look;
        Health = look == null ? null : look.Health;
        // Its figures did not come this once, as when one request runs into its time: the last ones stay for one more look.
        Lost = a != null && a.Lost ? Math.Min(9, Lost + 1) : 0;
        if (Lost != 1 || Stats == null) Stats = a == null ? null : a.Figures;
        Asked = a != null && a.Asked;
        NoKey = a != null && a.NoKey;
        BadKey = a != null && a.BadKey;
        Ms = look == null ? -1 : look.Ms;
        Speeds.Add((float)Rate);
        if (Speeds.Count > 90) Speeds.RemoveAt(0);
        return true;
    }

    // What a server is doing, in words and as a colour.
    string Doing(out Color colour)
    {
        colour = Grey;
        if (Down) return Absent ? Lang.T("Not set up") : Lang.T("Stopped");
        if (Look == null) return Lang.T("Connecting");
        // A speech server is no Basalt, and is on the list for its voice.
        if (Health == null && Voiced && !Here && !Look.Silent && !Look.Starting && !Look.Refused && !Look.Unsafe) { colour = Green; return Lang.T("Speech server"); }
        if (Health == null) { colour = Look.Silent ? Grey : Look.Starting ? Amber : Red; return Look.Why; }
        if (NoKey) { colour = Amber; return Lang.T("It asks for an API key"); }
        if (BadKey) { colour = Amber; return Lang.T("The API key is not accepted"); }
        bool loaded = Probe.Flag(Health, "loaded");
        if (Probe.Flag(Health, "paused"))
        {
            colour = Purple;
            return !loaded ? Lang.T("Paused, GPU free") : Busy ? Lang.T("Pausing, finishing a request") : Lang.T("Paused, model on GPU");
        }
        if (Probe.Flag(Health, "loading"))
        {
            colour = Amber;
            int percent = Json.Percent(Health);
            return percent < 0 ? Lang.T("Loading model") : Lang.T("Loading model {0}%", percent);
        }
        if (!loaded) { colour = Blue; return Lang.T("Ready, GPU free"); }
        colour = Green;
        return Busy ? Lang.T("Generating") : Lang.T("Ready, model on GPU");
    }

    // Why there is no map to see.
    public string Mapped
    {
        get
        {
            return Down ? (Absent ? Lang.T("Basalt is not installed.") : Lang.T("Basalt on this PC is stopped."))
                : Look == null ? Lang.T("Connecting")
                : Health == null ? Look.Why + (Look.Said != null ? "\n\n" + Look.Said : "")       // its own words for why, as it sent them
                : NoKey || BadKey ? (Found ? Lang.T("Add it with its API key to see its figures.") : Lang.T("Give its API key with Edit to see its figures."))
                : Stats == null ? (Asked ? Lang.T("Its figures did not come.") : Lang.T("Connecting"))
                : !Probe.Flag(Health, "loaded") ? Lang.T("The map shows while the model is on the GPU.")
                : Mapless ? Lang.T("This model has no expert map.") : Lang.T("Waiting for the map");
        }
    }

    // ---- what the window shows ----

    public string Name { get; set; }
    public string Address { get; set; }
    public bool Busy { get { return Stat("requests_running") > 0; } }
    public bool Followed { get; private set; }
    public bool Voiced { get; private set; }           // it has the tag for voice
    public string Ear { get; private set; }             // that tag, as its card says it
    public Brush EarInk { get; private set; }
    public Brush EarTint { get; private set; }
    // Beside its state a card has its speed, and one that was only found the button that adds it.
    public System.Windows.Visibility Rated { get { return Stats != null && !Found ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; } }
    public System.Windows.Visibility Addable { get { return Found ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed; } }
    public string Where { get; private set; }           // its address and its model
    public string Facts { get; private set; }
    public string State { get; private set; }
    public string Took { get; private set; }            // how long its answer took
    public string Mark { get; private set; }            // Followed, or Found
    public float[] Course { get; private set; }         // the speed over the last looks, where all of the server is shown
    public float[] Trace { get; private set; }          // the same on its card in the list, which says nothing of a prompt that is read
    public Brush Fill { get; private set; }             // the state's colour
    public Brush StateInk { get; private set; }
    public Brush StateTint { get; private set; }
    public Brush MarkInk { get; private set; }
    public Brush MarkTint { get; private set; }

    // The four figures: each with what it is counted in, and what is said or drawn under it.
    public string Speed { get; private set; }
    public string SpeedUnit { get; private set; }
    public string Reading { get; private set; }
    public Brush SpeedInk { get; private set; }
    public Brush CourseInk { get; private set; }
    public string Gpu { get; private set; }
    public string GpuUnit { get; private set; }
    public double GpuShare { get; private set; }
    public Brush GpuInk { get; private set; }
    public string Load { get; private set; }
    public string LoadUnit { get; private set; }
    public double LoadShare { get; private set; }
    public Brush LoadInk { get; private set; }
    public string Heat { get; private set; }
    public string HeatUnit { get; private set; }
    public double HeatShare { get; private set; }
    public Brush HeatInk { get; private set; }
    public string Jobs { get; private set; }
    public string JobsUnit { get; private set; }
    public Brush JobsInk { get; private set; }
    public string Below { get; private set; }
    public Brush BelowInk { get; private set; }

    public event PropertyChangedEventHandler PropertyChanged;
    public override string ToString() { return Name + ", " + State; }       // for screen readers

    static string Num(double v, string format) { return v.ToString(format, CultureInfo.InvariantCulture); }

    // Works out all of that anew. followed: the tray follows this one. voiced: it writes down what is said.
    public void Show(bool followed, bool voiced = false)
    {
        Voiced = voiced;
        Ear = voiced ? Lang.T("Voice") : "";
        EarInk = Ink(Purple);
        EarTint = Tint(Purple);
        bool dark = Shell.Dark;
        Brush plain = Shell.Brush("TextFillColorPrimaryBrush"), dim = Shell.Brush("TextFillColorSecondaryBrush");
        Color colour;
        State = Doing(out colour);
        Fill = Ui.Cells.Frozen(colour);
        StateInk = Ink(colour);
        StateTint = Tint(colour);
        Followed = followed;
        Mark = followed ? Lang.T("Followed") : Found ? Lang.T("Found") : "";
        MarkInk = followed ? Shell.Brush("AccentTextFillColorPrimaryBrush") : Ink(Amber);
        MarkTint = Tint(followed ? Color.FromArgb(MarkInk.Color.R, MarkInk.Color.G, MarkInk.Color.B) : Amber);
        string model = Probe.Word(Health, "model");
        Where = Address.Substring(Address.IndexOf("//") + 2) + (model.Length > 0 ? "  ·  " + model : "");
        Took = Ms < 0 ? "" : "  ·  " + Ms + " ms";

        var facts = new List<string>();
        if (model.Length > 0) facts.Add(model);
        object room;
        if (Health != null && Health.TryGetValue("max_context", out room) && (room is int || room is long) && Convert.ToInt64(room) > 0 && Convert.ToInt64(room) <= 100000000)
            facts.Add(Lang.T("{0}k context", Num(Convert.ToInt64(room) / 1000, "#,0")));
        if (Probe.Flag(Health, "images")) facts.Add(Lang.T("reads images"));
        if (Health != null) facts.Add(Probe.Flag(Health, "api_key") ? Lang.T("asks for a key") : Lang.T("asks for no key"));
        Facts = string.Join("  ·  ", facts);

        double rate = Rate, reading = Stat("prefill_tokens_per_second");
        bool any = Stats != null;
        Speed = any ? Num(rate, rate < 100 ? "0.0" : "#,0") : "–";
        SpeedUnit = any ? "tok/s" : "";
        CourseInk = rate > 0 ? Ui.Cells.Frozen(Hot(rate, dark)) : dim;
        SpeedInk = !any ? dim : rate > 0 ? CourseInk : plain;
        // While it reads a prompt it writes nothing, and that speed is said where the line of the writing speed is else.
        Reading = reading > 0 && !(rate > 0) ? Lang.T("reading {0} tok/s", Num(reading, "#,0")) : "";
        Trace = any ? Speeds.ToArray() : null;
        Course = Reading.Length == 0 ? Trace : null;

        double used = Stat("gpu_memory_used_bytes"), total = Stat("gpu_memory_total_bytes"), share = total > 0 ? used / total : 0;
        Gpu = double.IsNaN(used) ? "–" : Num(used / 1073741824, "0.0");
        GpuUnit = !double.IsNaN(used) && total > 0 ? "/ " + Num(total / 1073741824, "0.0") + " GB" : "";
        GpuShare = share >= 0 ? Math.Min(1, share) : 0;       // also when it is no number
        GpuInk = Ui.Cells.Frozen(share > .92 ? Red : share > .75 ? Amber : Green);

        double load = Stat("gpu_utilization_ratio"), watts = Stat("gpu_power_watts");
        Load = double.IsNaN(load) ? "–" : Num(load * 100, "0");
        LoadUnit = (double.IsNaN(load) ? "" : "%") + (double.IsNaN(watts) ? "" : (double.IsNaN(load) ? "" : "  ·  ") + Num(watts, "0") + " W");
        LoadShare = load > 0 ? Math.Min(1, load) : 0;
        LoadInk = Ui.Cells.Frozen(Blue);

        double heat = Stat("gpu_temperature_celsius");
        Heat = double.IsNaN(heat) ? "–" : Num(heat, "0");
        HeatUnit = double.IsNaN(heat) ? "" : "°C";
        HeatShare = heat > 30 ? Math.Min(1, (heat - 30) / 60) : 0;
        HeatInk = Ui.Cells.Frozen(heat >= 83 ? Red : heat >= 72 ? Amber : Blue);

        double running = Stat("requests_running"), slots = Stat("request_slots"), waiting = Stat("requests_waiting");
        Jobs = double.IsNaN(running) ? "–" : Num(running, "0");
        JobsUnit = double.IsNaN(slots) ? "" : Lang.T("of {0} slots", Num(slots, "0"));
        JobsInk = !any ? dim : running > 0 ? Ink(Green) : plain;
        Below = waiting > 0 ? Lang.T("{0} waiting", Num(waiting, "0")) : Figure.Context(Stat);
        BelowInk = waiting > 0 ? Ink(Amber) : dim;
        if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null));      // null: all of it
    }

    Color Hot(double rate, bool dark)
    {
        if (!dark) return Color.FromArgb(200, 90, 0);
        double top = Math.Max(400, Math.Ceiling(Math.Max(Speeds.Count == 0 ? 0 : Speeds.Max(), rate) * 1.1 / 100) * 100);
        return Comb.HeatAt(Math.Max(.56, rate / top), 1);
    }
}
