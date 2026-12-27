using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using static Light;
using Brush = System.Windows.Media.SolidColorBrush;

// One of the two servers that Quick ask uses besides Basalt: what the looks at it brought, and how the servers window shows it.
// Green: it can be used. Amber: it answers, and something is in the way. Red: it does not answer. Grey: none is set up.
abstract class HelperCard : INotifyPropertyChanged
{
    // A figure in a box of its own.
    public sealed class Tile
    {
        public string Name { get; set; }
        public string Value { get; set; }
        public string Unit { get; set; }
        public string Below { get; set; }
        public float[] Course { get; set; }
        public Brush Line { get; set; }
    }

    // One bank, or one search engine.
    public sealed class Item
    {
        public string Name { get; set; }
        public string Mark { get; set; }
        public string Text { get; set; }
        public string When { get; set; }
        public string Tip { get; set; }
        public Brush Ink { get; set; }
        public Brush Tint { get; set; }
    }

    // What one look brought.
    protected class Found
    {
        public bool Silent, Slow;       // nothing answered; it is there, and the rest did not come in time
        public string Wrong;            // it answers, and this keeps it from being used
        public long Ms;
        public string Version;
        public List<Memory.Bank> Banks;
        public List<string> Engines;
    }

    protected readonly Settings settings;
    protected Found now;                // null: no look yet at the one that is set up
    readonly SynchronizationContext ui;
    readonly List<float> times = new List<float>();
    Settings.Remote asked;              // whom those looks were at
    Action<string, bool> waiting;       // who pressed the button, and is told what comes of it
    bool asking, again, missed, gone;
    int tick;

    protected HelperCard(Settings settings, SynchronizationContext ui) { this.settings = settings; this.ui = ui; }

    public abstract string Name { get; }
    public abstract Settings.Remote At { get; set; }        // null: none is set up
    public abstract bool Keyed { get; }
    protected abstract string Fine { get; }                 // what the button says when all is well
    protected abstract string Silence { get; }
    protected abstract void Ask(Settings.Remote at, Found f, Found before);         // beside the window. Throws as Server.Send does, and JsonException
    protected abstract void Figures(List<Tile> tiles, List<Item> items);
    protected virtual string Known { get { return ""; } }   // what is worth saying of it when all is well
    protected virtual void Forget() { }

    public string State { get; private set; }
    public string Facts { get; private set; }
    public Brush Fill { get; private set; }
    public Brush StateInk { get; private set; }
    public Brush StateTint { get; private set; }
    public Brush FactsInk { get; private set; }
    public bool Busy { get { return asking && now == null; } }
    public List<Tile> Tiles { get; private set; }
    public List<Item> Items { get; private set; }
    public event PropertyChangedEventHandler PropertyChanged;
    public Action Turned = () => { };                       // its state is another one
    public override string ToString() { return Name + ", " + State; }       // for screen readers

    static bool Same(Settings.Remote a, Settings.Remote b) { return a == b || a != null && b != null && a.Address == b.Address && a.Key == b.Key; }

    // Called every one and a half seconds. The server is asked every third time.
    public void Tick() { if (tick++ % 3 == 0 || !Same(At, asked)) Look(); }

    public void End() { gone = true; }

    // Asks anew for everything, also for what is else asked only once, and says what came of it.
    public void Test(Action<string, bool> say)
    {
        waiting = say;
        now = null;
        if (asking) again = true;       // the look that is on its way may have begun before
        Look();
    }

    void Look()
    {
        Settings.Remote at = At;
        if (!Same(at, asked)) { asked = at; now = null; missed = false; times.Clear(); Forget(); }
        if (at == null) { Tell("", false); Show(); return; }
        if (asking) return;
        asking = true;
        if (now == null) Show();
        Found before = now;
        Beside(() =>
        {
            var f = new Found();
            try { Ask(at, f, before); }
            catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is JsonException) { f.Silent = true; }
            return () =>
            {
                asking = false;
                bool more = again || !Same(At, at);
                again = false;
                if (more) Look(); else Take(f);
            };
        });
    }

    void Take(Found f)
    {
        // One look that nothing answered is no news yet: a busy PC or a network does that now and then.
        if (f.Silent && now != null && !now.Silent && !missed) { missed = true; return; }
        missed = false;
        now = f;
        if (!f.Silent) times.Add(f.Ms);
        if (times.Count > 90) times.RemoveAt(0);
        Show();
        Tell(f.Silent ? Silence : f.Wrong ?? (f.Slow ? Lang.T("Slow to answer") : Fine), f.Silent || f.Wrong != null);
    }

    // Work beside the window. What it returns is done in the window, unless that is closed by then.
    protected void Beside(Func<Action> work)
    {
        ThreadPool.QueueUserWorkItem(_ => { Action then = work(); ui.Post(x => { if (!gone) then(); }, null); });
    }

    void Tell(string words, bool bad)
    {
        Action<string, bool> to = waiting;
        waiting = null;
        if (to != null) to(words, bad);
    }

    // Asks for how it is, and how long that took. A server without that page answers too, with an error. false: it is not well.
    protected static bool Alive(Settings.Remote at, string page, Found f, out string said)
    {
        var clock = Stopwatch.StartNew();
        said = "";
        try { said = Server.Send(at.Address, "", "GET", page, null, 4000); return true; }
        catch (HttpRequestException e) when (e.StatusCode != null) { return (int)e.StatusCode < 500; }
        finally { f.Ms = clock.ElapsedMilliseconds; }
    }

    public void Show()
    {
        var colour = now == null ? Grey : now.Silent ? Red : now.Wrong != null || now.Slow ? Amber : Green;
        string before = State;
        State = At == null ? Lang.T("Not set up") : now == null ? Lang.T("Connecting") : now.Silent ? Lang.T("No answer") : now.Wrong != null ? Lang.T("Needs attention") : now.Slow ? Lang.T("Slow to answer") : Lang.T("Connected");
        Fill = Ui.Cells.Frozen(colour);
        StateInk = Ink(colour);
        StateTint = Tint(colour);
        Facts = At == null ? Lang.T("Give its address below. Quick ask works without it too.") : now == null ? "" : now.Silent ? Silence : now.Wrong ?? Known;
        FactsInk = now != null && (now.Silent || now.Wrong != null) ? StateInk : Shell.Brush("TextFillColorSecondaryBrush");
        bool there = now != null && !now.Silent;
        var tiles = new List<Tile> { new Tile { Name = Lang.T("Response"), Value = there ? now.Ms.ToString("#,0", CultureInfo.InvariantCulture) : "–", Unit = there ? "ms" : "", Course = times.ToArray(), Line = Shell.Brush("AccentTextFillColorPrimaryBrush") } };
        var items = new List<Item>();
        Figures(tiles, items);
        Tiles = tiles;
        Items = items;
        if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null));      // null: all of it
        if (before != State) Turned();
    }

    protected static string Num(long v) { return v.ToString("#,0", CultureInfo.InvariantCulture); }

    protected static string Ago(DateTimeOffset? then)
    {
        if (then == null) return "–";
        TimeSpan t = DateTimeOffset.Now - then.Value;
        return t.TotalMinutes < 1 ? Lang.T("just now") : t.TotalMinutes < 60 ? Lang.T("{0} min ago", (int)t.TotalMinutes) : t.TotalHours < 48 ? Lang.T("{0} h ago", (int)t.TotalHours) : Lang.T("{0} days ago", (int)t.TotalDays);
    }
}

// Hindsight, with its memory banks.
sealed class MemoryCard : HelperCard
{
    public MemoryCard(Settings settings, SynchronizationContext ui) : base(settings, ui) { }

    public override string Name { get { return "Hindsight"; } }
    public override Settings.Remote At { get { return settings.Memory; } set { settings.Memory = value; } }
    public override bool Keyed { get { return true; } }
    protected override string Silence { get { return Lang.T("Hindsight does not answer"); } }
    protected override string Fine { get { return now.Banks.Count == 1 ? Lang.T("Connected. It has 1 memory bank.") : Lang.T("Connected. It has {0} memory banks.", now.Banks.Count); } }
    protected override string Known { get { return string.IsNullOrEmpty(now.Version) ? "" : Lang.T("Version {0}", now.Version); } }

    protected override void Ask(Settings.Remote at, Found f, Found before)
    {
        object o;
        string said;
        bool well = Alive(at, "/health", f, out said);
        try { if (well && said.Length > 0 && Json.Object(said).TryGetValue("database", out o) && o is string && (string)o != "connected") well = false; }
        catch (JsonException) { }       // whatever that is: whether it is a Hindsight shows with its banks
        if (!well) { f.Wrong = Lang.T("Hindsight answers, but its database does not"); return; }
        try { f.Banks = Memory.Banks(at); }
        catch (TimeoutException) { f.Slow = true; f.Banks = before == null ? null : before.Banks; }
        catch (Exception e) when (e is JsonException || e is HttpRequestException && ((HttpRequestException)e).StatusCode != null) { f.Wrong = Memory.Why(e); return; }
        f.Version = before == null || before.Silent ? null : before.Version;
        if (f.Version != null) return;
        try { f.Version = Json.Object(Server.Send(at.Address, at.Key, "GET", "/version", null, 4000)).TryGetValue("api_version", out o) && o is string && ((string)o).Length < 40 ? (string)o : ""; }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is JsonException) { f.Version = ""; }
    }

    protected override void Figures(List<Tile> tiles, List<Item> items)
    {
        List<Memory.Bank> banks = now == null ? null : now.Banks;
        Memory.Bank last = banks == null ? null : banks.Where(b => b.Saved != null).OrderByDescending(b => b.Saved).FirstOrDefault();
        tiles.Add(new Tile { Name = Lang.T("Memories"), Value = banks == null ? "–" : Num(banks.Sum(b => (long)b.Facts)) });
        tiles.Add(new Tile { Name = Lang.T("Memory banks"), Value = banks == null ? "–" : Num(banks.Count) });
        tiles.Add(new Tile { Name = Lang.T("Last saved"), Value = last == null ? "–" : Ago(last.Saved), Below = last == null ? "" : last.Id });
        // The ones that the bots write to come first, then the ones that got something last.
        foreach (Memory.Bank b in (banks ?? new List<Memory.Bank>()).OrderByDescending(b => settings.Bots.Any(x => x.Bank == b.Id)).ThenByDescending(b => b.Saved ?? DateTimeOffset.MinValue))
            items.Add(new Item { Name = b.Id, Mark = string.Join(", ", settings.Bots.Where(x => x.Bank == b.Id).Select(x => x.Name)), Text = b.Facts == 1 ? Lang.T("1 memory") : Lang.T("{0} memories", Num(b.Facts)),
                When = Ago(b.Saved), Ink = Ink(Blue), Tint = Tint(Blue) });
    }
}

// SearXNG, with the search engines that it asks.
sealed class SearchCard : HelperCard
{
    WebSearch.Trial trial;      // the last search that was tried from here
    bool trying;

    public SearchCard(Settings settings, SynchronizationContext ui) : base(settings, ui) { }

    public override string Name { get { return "SearXNG"; } }
    public override Settings.Remote At { get { return settings.Search.Length == 0 ? null : new Settings.Remote("SearXNG", settings.Search, ""); } set { settings.Search = value == null ? "" : value.Address; } }
    public override bool Keyed { get { return false; } }
    protected override string Silence { get { return Lang.T("SearXNG does not answer"); } }
    protected override string Fine { get { return Lang.T("SearXNG is there and can be used."); } }
    protected override string Known { get { return string.IsNullOrEmpty(now.Version) ? "" : Lang.T("Version {0}", now.Version); } }
    protected override void Forget() { trial = null; }

    // Whether it gives its results to programs is asked once, and again after it was gone: some servers count those questions,
    // and give no more than a few of them an hour.
    protected override void Ask(Settings.Remote at, Found f, Found before)
    {
        string said;
        if (!Alive(at, "/healthz", f, out said)) { f.Wrong = Lang.T("SearXNG answers with an error"); return; }
        if (before != null && !before.Silent && !before.Slow && before.Version != null) { f.Wrong = before.Wrong; f.Version = before.Version; f.Engines = before.Engines; return; }
        try { f.Wrong = WebSearch.Usable(at.Address); }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException) { f.Slow = true; return; }
        try { WebSearch.About(at.Address, out f.Version, out f.Engines); }
        catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is JsonException) { f.Version = ""; }
    }

    // One real search. say: what came of it, and whether that is bad.
    public void Try(Action<string, bool> say)
    {
        Settings.Remote at = At;
        if (at == null || trying) return;
        trying = true;
        Beside(() =>
        {
            WebSearch.Trial t = null;
            string wrong = null;
            try { t = WebSearch.Try(at.Address); }
            catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is JsonException) { wrong = WebSearch.Why(e); }
            return () =>
            {
                trying = false;
                if (At == null || At.Address != at.Address) { say("", false); return; }
                if (t != null) { trial = t; Show(); }
                say(wrong ?? (t.Pages == 0 ? Lang.T("The search engines did not answer SearXNG") : t.Pages == 1 ? Lang.T("It found 1 page.") : Lang.T("It found {0} pages.", t.Pages)), wrong != null || t.Pages == 0);
            };
        });
    }

    protected override void Figures(List<Tile> tiles, List<Item> items)
    {
        List<string> engines = now == null ? null : now.Engines;
        tiles.Add(new Tile { Name = Lang.T("Search engines"), Value = engines == null ? "–" : Num(engines.Count), Below = engines == null ? "" : Lang.T("asked at each search") });
        // Which of them answered is known only for the ones that it says it asks.
        int failed = trial == null || engines == null ? 0 : engines.Count(e => trial.Failed.ContainsKey(e));
        tiles.Add(new Tile { Name = Lang.T("Engines that answered"), Value = trial == null || engines == null ? "–" : Num(engines.Count - failed), Unit = trial == null || engines == null ? "" : "/ " + Num(engines.Count),
            Below = trial == null ? Lang.T("Try a search to see it") : "" });
        tiles.Add(new Tile { Name = Lang.T("Pages found"), Value = trial == null ? "–" : Num(trial.Pages), Below = trial == null ? "" : Lang.T("in {0} ms", Num(trial.Ms)) });
        Brush plain = Shell.Brush("TextFillColorPrimaryBrush"), quiet = Tint(Grey);
        foreach (string e in engines ?? new List<string>())
        {
            string why = null;
            bool bad = trial != null && trial.Failed.TryGetValue(e, out why);
            items.Add(new Item { Name = e, Ink = trial == null ? plain : Ink(bad ? Amber : Green), Tint = trial == null ? quiet : Tint(bad ? Amber : Green), Tip = trial == null ? null : !bad ? Lang.T("It answered.") : why.Length > 0 ? Lang.T("It did not answer: {0}", why) : Lang.T("It did not answer.") });
        }
    }
}
