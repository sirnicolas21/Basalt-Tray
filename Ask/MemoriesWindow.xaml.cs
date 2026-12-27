using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;

// What a bot of Quick ask remembers, to look through and to delete from. What went with the last answer stands first.
// It lists the facts. What Hindsight concluded from a fact stands with it, as it goes and comes back with that fact.
sealed partial class MemoriesWindow : Ui.Pane
{
    class Row
    {
        public string Id;
        public string Group { get; set; }
        public string Text { get; set; }
        public string Note { get; set; }
        public string More { get; set; }        // what was concluded from it, as its tooltip
        public bool Own { get; set; }           // it can be deleted here
        public string When;
        public override string ToString() { return Text; }
    }

    const int Longest = 15000;     // to wait for Hindsight, in ms
    readonly Memory memory;
    readonly List<Memory.Fact> used;
    readonly string bank;
    readonly SynchronizationContext ui;
    List<string> last = new List<string>();     // what was deleted last
    bool busy, ticking, gone;

    public MemoriesWindow(Memory memory, Settings.Bot bot, List<Memory.Fact> used)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.memory = memory;
        this.used = used;
        bank = bot.Bank;
        Title = Lang.T("Memories of {0}", bot.Name);
        head.Text = Lang.T("Tick what {0} should forget. What Hindsight concluded from it goes too.", bot.Name);
        Start(720, 620);
        SourceInitialized += (s, e) => Native.OnlyClose(Handle);
        list.SelectionChanged += (s, e) => { if (!ticking) Ready(); };
        every.Click += (s, e) =>
        {
            bool all = every.IsChecked == true;
            ticking = true;
            list.UnselectAll();
            if (all) foreach (Row r in Rows.Where(r => r.Own).ToList()) list.SelectedItems.Add(r);
            ticking = false;
            Ready();
        };
        drop.Click += (s, e) => Forget();
        undo.Click += (s, e) => Undo();
        close.Click += (s, e) => Close();
        Closed += (s, e) => gone = true;
        Loaded += (s, e) => list.Focus();
        Work(Lang.T("Asking Hindsight"), null);
    }

    IEnumerable<Row> Rows { get { return list.Items.OfType<Row>(); } }

    void Ready()
    {
        int ticked = list.SelectedItems.Count, all = Rows.Count(r => r.Own);
        drop.Content = ticked == 0 ? Lang.T("Delete") : Lang.T("Delete {0}", ticked);
        drop.IsEnabled = !busy && ticked > 0;
        every.IsEnabled = !busy && all > 0;
        every.IsChecked = all > 0 && ticked == all ? true : ticked == 0 ? false : (bool?)null;
        list.IsEnabled = !busy;
        undo.Visibility = !busy && last.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Forget()
    {
        List<string> ids = list.SelectedItems.OfType<Row>().Where(r => r.Own).Select(r => r.Id).ToList();
        if (busy || ids.Count == 0) return;
        Work(Lang.T("Deleting"), () =>
        {
            List<string> went = memory.Drop(ids, Longest);
            ui.Post(x => { if (went.Count > 0) last = went; }, null);
            return went.Count < ids.Count ? Lang.T("{0} of {1} deleted.", went.Count, ids.Count) : went.Count == 1 ? Lang.T("1 memory deleted.") : Lang.T("{0} memories deleted.", went.Count);
        });
    }

    void Undo()
    {
        if (busy || last.Count == 0) return;
        List<string> back = last.ToList();
        Work(Lang.T("Bringing them back"), () =>
        {
            foreach (string id in back)
            {
                memory.Restore(id, Longest);
                ui.Post(x => last.Remove(id), null);        // after trouble in the middle, Undo is there for the rest
            }
            return back.Count == 1 ? Lang.T("1 memory is back.") : Lang.T("{0} memories are back.", back.Count);
        });
    }

    // Does something beside the window, then shows what the bank holds. what returns how it went.
    void Work(string doing, Func<string> what)
    {
        busy = true;
        status.Text = doing;
        Ready();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string said = null;
            List<Memory.Fact> all = null;
            try
            {
                if (what != null) said = what();
                all = memory.All(Longest);
            }
            catch (Exception e) when (e is HttpRequestException || e is TimeoutException || e is IOException || e is JsonException) { said = Memory.Trouble(e); }
            try { ui.Post(x => Done(all, said), null); }
            catch (InvalidOperationException) { }       // the program is closing
        });
    }

    void Done(List<Memory.Fact> all, string said)
    {
        if (gone) return;
        busy = false;
        if (all != null) Fill(all);
        status.Text = said ?? (Rows.Any() ? "" : Lang.T("There are no memories."));
        Ready();
        if (IsActive) list.Focus();
    }

    void Fill(List<Memory.Fact> all)
    {
        string first = Lang.T("Used for the last answer"), rest = Lang.T("Not used for it"), others = Lang.T("Used from banks that this bot only reads");
        var asked = new HashSet<string>(used.Where(f => f.Bank == bank).Select(f => f.Id));
        var facts = new HashSet<string>(all.Where(f => !f.Concluded).Select(f => f.Id));
        // What was concluded from a fact, by that fact.
        var drawn = all.Where(f => f.Concluded).SelectMany(f => f.From.Distinct().Select(id => new { Id = id, Fact = f })).ToLookup(p => p.Id, p => p.Fact);
        var rows = new List<Row>();
        foreach (Memory.Fact f in all)
        {
            // One whose facts are not there cannot be deleted by them.
            if (f.Concluded && f.From.Any(facts.Contains)) continue;
            List<Memory.Fact> own = drawn[f.Id].ToList();
            var r = new Row { Id = f.Id, Text = f.Text, When = f.When, Own = !f.Concluded, Group = asked.Contains(f.Id) || own.Any(c => asked.Contains(c.Id)) ? first : rest };
            string more = f.Concluded ? Lang.T("Hindsight concluded it") : own.Count == 0 ? "" : own.Count == 1 ? Lang.T("1 conclusion from it") : Lang.T("{0} conclusions from it", own.Count);
            r.Note = string.Join(" · ", new[] { Day(f.When), more }.Where(t => t.Length > 0));
            if (own.Count > 0) r.More = Lang.T("Hindsight concluded from it:") + "\n" + string.Join("\n", own.Take(8).Select(c => "• " + c.Text));
            rows.Add(r);
        }
        rows = rows.OrderBy(r => r.Group == first ? 0 : 1).ThenByDescending(r => r.When, StringComparer.Ordinal).ToList();
        rows.AddRange(used.Where(f => f.Bank != bank).Select(f => new Row { Id = f.Id, Text = f.Text, When = "", Note = f.Bank, Group = others }));
        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        ticking = true;
        list.ItemsSource = view;
        list.UnselectAll();
        ticking = false;
    }

    static string Day(string when)
    {
        DateTimeOffset t;
        return DateTimeOffset.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t) ? t.LocalDateTime.ToString("d MMM yyyy", Lang.IsGreek ? new CultureInfo("el") : new CultureInfo("en")) : "";
    }
}
