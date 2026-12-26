using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

// Every model file in one list: the files of the models that Basalt lists itself, of any other Hugging Face
// repository that is named here, and what else is in the models folder. For each it shows its size and whether
// it is here, and it downloads, stops, continues, switches to and deletes them.
// The work itself is the tray's: it runs one job at a time, and this window shows that job.
sealed partial class ModelsWindow : Ui.Pane
{
    // Set by the tray.
    public Func<bool> Busy = () => false;                           // a job runs: a download, an install or an update
    public Action<string, string> Download = (repo, file) => { };
    public Action Cancel = () => { };
    public Func<string, string, Catalog.Model, string> Use = (repo, file, model) => null;       // returns what to say

    // How a row's state is coloured.
    public enum Moods { Plain, Good, Warn, Dim }

    class Row : INotifyPropertyChanged
    {
        public Catalog.Model Model;     // null: not on Basalt's list
        public string Repo;             // null: a file in the folder that no repository named here has
        public long Size = -1;          // on Hugging Face, in bytes. -1: not known
        public string Hash;             // its SHA-256 there, when known
        public bool Here, Chosen, Newer;        // Chosen: the file that the settings name
        public long OnDisk, Part;
        public string Head;

        // What the list shows.
        string room = "", state = "";
        Moods mood;
        public string First { get; set; }       // the head, at the first of its files
        public string File { get; set; }
        public string Room { get { return room; } set { if (room != value) { room = value; Tell("Room"); } } }
        public string State { get { return state; } }
        public Moods Mood { get { return mood; } }

        public void Say(string text, Moods how)
        {
            if (state != text) { state = text; Tell("State"); }
            if (mood != how) { mood = how; Tell("Mood"); }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Tell(string what) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(what)); }
        public override string ToString() { return File; }      // for screen readers
    }

    readonly string root;
    readonly Settings settings;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
    readonly SynchronizationContext ui;
    readonly List<Row> rows = new List<Row>();
    static readonly List<string> extra = new List<string>();       // repositories that the user named here, kept while the tray runs
    // What Hugging Face has in each repository. A null entry: asked, and not known (yet).
    readonly Dictionary<string, Dictionary<string, ModelPack.Published>> listings = new Dictionary<string, Dictionary<string, ModelPack.Published>>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<KeyValuePair<long, long>> samples = new Queue<KeyValuePair<long, long>>();       // when, and how many bytes were here
    Catalog catalog;
    Row active;         // the file whose download was started here
    bool building, gone;

    public ModelsWindow(string root, Settings settings)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.root = root;
        this.settings = settings;
        Start(1160, 720);

        list.SelectionChanged += (s, e) => { if (!building) { Describe(); Sync(); } };
        list.MouseDoubleClick += (s, e) =>
        {
            Row r = Selected;
            bool on = e.ChangedButton == MouseButton.Left && ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) != null;     // and not on the scroll bar
            if (on && r != null && !Busy() && r.Repo != null && !r.Here) StartOrStop();
        };
        openFolder.Click += (s, e) => { try { Directory.CreateDirectory(settings.Models); Launch(settings.Models); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { line.Text = x.Message; } };
        repoLink.Click += (s, e) => { Row r = Selected; if (r != null && r.Repo != null) Launch(ModelPack.Host + r.Repo); };
        guideLink.Click += (s, e) => { Row r = Selected; if (r != null && Guide(r) != null) Launch(Guide(r)); };
        show.Click += (s, e) => Named(another.Text.Trim());
        another.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Named(another.Text.Trim()); } };
        download.Click += (s, e) => StartOrStop();
        use.Click += (s, e) => Switch();
        delete.Click += (s, e) => Remove();
        refresh.Click += (s, e) => { listings.Clear(); line.Text = ""; Build(); };
        close.Click += (s, e) => Close();
        timer.Tick += (s, e) => Look();
        Loaded += (s, e) =>
        {
            Native.SetForegroundWindow(Handle);
            Look();     // with what the tray has set by now: whether a job runs
            list.Focus();
        };
        Closed += (s, e) => { gone = true; timer.Stop(); };

        catalog = Catalog.Local(root);
        Build();
        // Not installed yet: the list of the release that would be installed, when GitHub can be reached.
        if (catalog == null) Later(Catalog.Newest, c => { if (c != null && catalog == null) { catalog = c; Build(); } });
        timer.Start();
    }

    // ---- the list ----

    Row Selected { get { return list.SelectedItem as Row; } }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    bool Listed(string repo) { return catalog != null && catalog.Models.Any(m => Same(m.Repo, repo)); }

    // Makes the rows anew: Basalt's models, then the other repositories, then the files that are only in the folder.
    void Build()
    {
        Row was = Selected;
        bool held = list.IsKeyboardFocusWithin;
        building = true;
        list.Items.Clear();
        rows.Clear();
        if (catalog != null)
            foreach (Catalog.Model m in catalog.Models)
                foreach (string f in m.Packs) Add(m.Name, m, m.Repo, f);
        // The repository of the settings is always shown, also when it is not one of Basalt's.
        foreach (string r in extra.Concat(new[] { settings.ModelRepo }).Distinct(StringComparer.OrdinalIgnoreCase).Where(r => !Listed(r)).ToList())
        {
            Dictionary<string, ModelPack.Published> known;
            listings.TryGetValue(r, out known);
            List<string> files = known == null ? new List<string>()
                : known.Keys.Where(f => f.EndsWith(".basalt", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(f, Settings.FileForm)).OrderBy(f => known[f].Size).ToList();
            if (Same(r, settings.ModelRepo) && !files.Contains(settings.ModelFile, StringComparer.OrdinalIgnoreCase)) files.Insert(0, settings.ModelFile);
            foreach (string f in files) Add(r, null, r, f);
        }
        List<string> loose = new List<string>();
        try
        {
            if (Directory.Exists(settings.Models))
                loose = Directory.GetFiles(settings.Models, "*.basalt").Select(Path.GetFileName).Where(f => !rows.Any(x => Same(x.File, f))).OrderBy(f => f).ToList();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        foreach (string f in loose) Add(Lang.T("Other files in the folder"), null, null, f);
        building = false;
        // A repository that was named here has no rows before Hugging Face has answered.
        foreach (string r in rows.Where(x => x.Repo != null).Select(x => x.Repo).Concat(extra).Distinct(StringComparer.OrdinalIgnoreCase).ToList()) Ask(r);
        // The rows are new ones: the download that runs is found again among them.
        if (active != null) { Row a = active; active = rows.FirstOrDefault(x => Same(x.File, a.File) && Same(x.Repo ?? "", a.Repo ?? "")); }
        Look();
        Row pick = (was == null ? null : rows.FirstOrDefault(x => Same(x.File, was.File) && Same(x.Repo ?? "", was.Repo ?? "")))
            ?? rows.FirstOrDefault(x => x.Chosen) ?? rows.FirstOrDefault();
        if (pick != null) { list.SelectedItem = pick; list.ScrollIntoView(pick); }
        // The row that had the keyboard went with the old ones. The arrow keys go on from the row that has it.
        if (held)
        {
            list.UpdateLayout();
            var line = pick == null ? null : list.ItemContainerGenerator.ContainerFromItem(pick) as ListBoxItem;
            if (line != null) line.Focus(); else list.Focus();
        }
        Describe();
        Sync();
    }

    // head: the model, the repository or what else the file belongs to. It is written once, at the first of its files.
    void Add(string head, Catalog.Model m, string repo, string file)
    {
        var r = new Row { Model = m, Repo = repo, File = file };
        bool first = rows.Count == 0 || rows[rows.Count - 1].Head != head;
        r.Head = head;
        r.First = first ? head : "";
        rows.Add(r);
        list.Items.Add(r);
    }

    // Asks Hugging Face what a repository has, once, away from the window.
    void Ask(string repo)
    {
        if (listings.ContainsKey(repo)) return;
        listings[repo] = null;
        Later(() =>
        {
            try { return ModelPack.Listing(repo); }
            catch (Exception e) when (e is HttpRequestException || e is IOException || e is JsonException) { return null; }
        }, got =>
        {
            listings[repo] = got;
            bool named = extra.Contains(repo, StringComparer.OrdinalIgnoreCase);
            if (got == null) line.Text = named ? Lang.T("Hugging Face has no repository {0}, or cannot be reached.", repo) : Lang.T("Hugging Face cannot be reached, so some sizes are not known.");
            else if (named && !got.Keys.Any(f => f.EndsWith(".basalt", StringComparison.OrdinalIgnoreCase))) line.Text = Lang.T("{0} has no .basalt files.", repo);
            if (named || Same(repo, settings.ModelRepo)) Build();
            else Look();
        });
    }

    // The repository that was typed into the box.
    void Named(string repo)
    {
        if (!Regex.IsMatch(repo, Settings.RepoForm)) { line.Text = Lang.T("The repository is written as owner/name, like jesdga/Qwen4-35B-A3B-Basalt."); another.Focus(); return; }
        line.Text = "";
        Row first = rows.FirstOrDefault(x => Same(x.Repo, repo));
        if (first != null) { list.SelectedItem = first; list.ScrollIntoView(first); list.Focus(); return; }
        if (!extra.Contains(repo, StringComparer.OrdinalIgnoreCase)) extra.Add(repo);
        listings.Remove(repo);
        Build();
    }

    // What is here of each file. Cheap, so it is also done every two seconds: a download changes it.
    void Look()
    {
        bool busy = Busy();
        foreach (Row r in rows)
        {
            Dictionary<string, ModelPack.Published> known = null;
            ModelPack.Published p = null;
            if (r.Repo != null && listings.TryGetValue(r.Repo, out known) && known != null) known.TryGetValue(r.File, out p);
            r.Size = p == null ? -1 : p.Size;
            r.Hash = p == null ? null : p.Hash;
            var pack = new ModelPack(root, settings, r.Repo ?? settings.ModelRepo, r.File);
            try
            {
                r.Here = pack.Present;
                r.OnDisk = r.Here ? new FileInfo(pack.Location).Length : 0;
                r.Part = pack.PartSize;
                string mine = r.Here && r.Hash != null ? pack.KnownHash : null;
                r.Newer = mine != null && mine != r.Hash;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { r.Here = false; r.OnDisk = r.Part = 0; }
            r.Chosen = Same(r.File, settings.ModelFile);
            r.Room = r.Size >= 0 ? Amount(r.Size) : r.Here ? Amount(r.OnDisk) : "";
            if (r == active && busy) continue;      // its state is the download's progress
            if (r.Chosen && r.Here) r.Say(r.Newer ? Lang.T("In use, a newer one is out") : Lang.T("In use"), r.Newer ? Moods.Warn : Moods.Good);
            else if (r.Newer) r.Say(Lang.T("Downloaded, a newer one is out"), Moods.Warn);
            else if (r.Here) r.Say(Lang.T("Downloaded"), Moods.Plain);
            else if (r.Part > 0) r.Say(r.Size > 0 ? Lang.T("Partly downloaded, {0}%", r.Part * 100 / r.Size) : Lang.T("Partly downloaded"), Moods.Warn);
            else r.Say(Lang.T("Not downloaded"), Moods.Dim);
        }
        long free = Free();
        string text = Lang.T("Models folder: {0}", settings.Models) + (free < 0 ? "" : "      " + Lang.T("{0} GB free", ModelPack.GB(free)));
        if (where.Text != text) where.Text = text;
        Describe();
        Sync();
    }

    // For the list: a small file in MB, so that it does not read as 0.0 GB.
    static string Amount(long bytes)
    {
        return bytes >= 100 << 20 ? ModelPack.GB(bytes) + " GB" : Math.Max(1, bytes >> 20) + " MB";
    }

    // Free room on the drive of the models folder, in bytes. -1: not known, as for a network folder.
    long Free()
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(settings.Models))).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException) { return -1; }
    }

    // ---- the selected file, on the right ----

    static string Count(int n) { return n.ToString("N0", CultureInfo.CurrentCulture); }

    static string Kind(string input)
    {
        return input == "text" ? Lang.T("text") : input == "image" ? Lang.T("images") : input == "video" ? Lang.T("video") : input == "audio" ? Lang.T("audio") : input;
    }

    // The model's page in the installed Basalt's own docs. Null when there is none.
    string Guide(Row r)
    {
        if (r.Model == null || r.Model.Guide == null) return null;
        string file = Path.Combine(root, "current", "docs", "models", r.Model.Guide);
        return File.Exists(file) ? file : null;
    }

    static Visibility Seen(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }

    void Describe()
    {
        Row r = Selected;
        var a = new List<string>();
        var b = new List<string>();
        Catalog.Model m = r == null ? null : r.Model;
        if (m != null)
        {
            string reads = string.Join(", ", m.Inputs.Select(Kind));
            a.Add((m.Experts ? Lang.T("Mixture of experts.") : Lang.T("Dense model.")) + (reads.Length > 0 ? " " + Lang.T("Reads {0}.", reads) : ""));
            if (m.MaxContext > 0) a.Add(m.MaxGpus > 1 ? Lang.T("Context up to {0} tokens, on up to {1} GPUs.", Count(m.MaxContext), m.MaxGpus) : Lang.T("Context up to {0} tokens, on one GPU.", Count(m.MaxContext)));
            if (m.ExpertsInRam) a.Add(Lang.T("Experts that the GPU has no room for can stay in RAM."));
            if (m.Kv.Length > 0) a.Add(Lang.T("Basalt recommends the KV cache {0}.", string.Join(", ", m.Kv)));
            if (m.Context > 0) a.Add(Lang.T("Basalt recommends a context of {0} tokens.", Count(m.Context)));
            Catalog.Model next = m.Successor == null ? null : catalog.Models.FirstOrDefault(x => x.Id == m.Successor);
            if (next != null) a.Add(Lang.T("Basalt names {0} as the model that follows it.", next.Name));
        }
        else if (r != null && r.Repo != null) a.Add(Lang.T("Not one of the models that Basalt lists, so Basalt recommends no options for it."));
        if (r != null)
        {
            if (r.Chosen && r.Here) b.Add(Lang.T("Basalt runs this file."));
            if (r.Size >= 0) b.Add(Lang.T("On Hugging Face: {0} GB.", ModelPack.GB(r.Size)));
            if (r.Here)
            {
                DateTime since = DateTime.MinValue;
                try { since = File.GetLastWriteTime(Path.Combine(settings.Models, r.File)); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                b.Add(Lang.T("In the folder: {0} GB, since {1}.", ModelPack.GB(r.OnDisk), since.ToString("d", CultureInfo.CurrentCulture)));
            }
            if (r.Newer) b.Add(Lang.T("Hugging Face has a newer file than the one here."));
            if (r.Part > 0) b.Add(Lang.T("{0} GB of it are here already.", ModelPack.GB(r.Part)));
            long free = Free(), need = r.Size - r.Part;
            if ((!r.Here || r.Newer) && r.Size >= 0 && free >= 0)
                b.Add(free < need + (1L << 30) ? Lang.T("The drive has only {0} GB free.", ModelPack.GB(free)) : Lang.T("After the download the drive has {0} GB free.", ModelPack.GB(free - need)));
            if (r.Repo == null) b.Add(Lang.T("No repository that is listed here has this file. It can be used and deleted, not downloaded."));
        }
        string head = r == null ? "" : r.Head;
        string one = string.Join("\n", a), two = string.Join("\n", b), file = r == null ? "" : r.File;
        bool repo = r != null && r.Repo != null, guide = r != null && Guide(r) != null;
        title.Text = head;
        facts.Text = one;
        fileName.Text = file;
        fileFacts.Text = two;
        repoLink.Visibility = Seen(repo);
        guideLink.Visibility = Seen(guide);
    }

    // ---- what the buttons do ----

    void Sync()
    {
        bool busy = Busy();
        Row r = Selected;
        string text = busy ? Lang.T("Stop") : r != null && r.Part > 0 ? Lang.T("Continue download") : r != null && r.Newer ? Lang.T("Download the newer one") : Lang.T("Download");
        download.Content = text;
        download.IsEnabled = busy || (r != null && r.Repo != null && (!r.Here || r.Newer));
        use.IsEnabled = !busy && r != null && r.Here && !r.Chosen;
        // The file of the settings stays: another one is put to use first.
        delete.IsEnabled = !busy && r != null && (r.Here || r.Part > 0) && !r.Chosen;
        if (!busy && active != null) active = null;
    }

    bool Yes(string question)
    {
        var q = new Question(question, false);
        q.Wait(Handle);
        return q.Yes;
    }

    void StartOrStop()
    {
        if (Busy()) { Cancel(); line.Text = Lang.T("Stopping"); return; }
        Row r = Selected;
        if (r == null || r.Repo == null) return;
        long free = Free(), need = r.Size - r.Part;
        if (r.Size >= 0 && free >= 0 && free < need + (1L << 30))
        {
            MessageBox.Show(this, Lang.T("The model needs {0} GB, and the drive has {1} GB free.", ModelPack.GB(need), ModelPack.GB(free)), "Basalt", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string question = r.Size < 0 ? Lang.T("Download {0}?", r.File)
            : Lang.T("Download {0}?\n\nIt is {1} GB.", r.File, ModelPack.GB(r.Size)) + (r.Part > 0 ? " " + Lang.T("{0} GB of it are here already.", ModelPack.GB(r.Part)) : "");
        if (r.Chosen && r.Here) question += "\n\n" + Lang.T("Basalt keeps running until the download is complete, then restarts with the new file.");
        if (!Yes(question) || Busy()) return;       // busy: another job began while the question was open
        // The rows may have been made anew while the question was open: the progress belongs to the one that is shown.
        active = rows.FirstOrDefault(x => Same(x.File, r.File) && Same(x.Repo ?? "", r.Repo ?? "")) ?? r;
        samples.Clear();
        rate.Text = "";
        Download(r.Repo, r.File);
        Sync();
    }

    void Switch()
    {
        Row r = Selected;
        if (r == null || !r.Here) return;
        string said = Use(r.Repo ?? settings.ModelRepo, r.File, r.Model);
        if (said != null) line.Text = said;
        Look();
    }

    void Remove()
    {
        Row r = Selected;
        if (r == null || r.Chosen || Busy()) return;
        long size = r.Here ? r.OnDisk : r.Part;
        if (!Yes(Lang.T("Delete {0} from {1}?\n\nThat frees {2} GB.", r.File, settings.Models, ModelPack.GB(size))
            + (r.Repo != null ? " " + Lang.T("It can be downloaded again.") : " " + Lang.T("It cannot be downloaded again from here."))) || Busy()) return;
        try
        {
            new ModelPack(root, settings, r.Repo ?? settings.ModelRepo, r.File).Delete();
            line.Text = Lang.T("{0} was deleted.", r.File);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { line.Text = e.Message; }
        Build();
    }

    void Launch(string target)
    {
        try { using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })) { } }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { line.Text = e.Message; }
    }

    // ---- what the tray's job reports ----

    public void Status(string text) { line.Text = text; Sync(); }

    public void Amount(long done, long total, bool downloading)
    {
        long percent = total > 0 ? Math.Min(100, done * 100 / total) : 0;
        bar.What = downloading ? Fills.Get : Fills.Check;
        bar.Share = total > 0 ? (float)((double)done / total) : 0;
        if (active != null) active.Say(downloading ? Lang.T("Downloading {0}%", percent) : Lang.T("Checking {0}%", percent), Moods.Warn);
        if (!downloading) { samples.Clear(); rate.Text = ""; return; }
        // The speed of the last ten seconds, so that it neither jumps nor remembers a slow start.
        long now = Environment.TickCount64;
        samples.Enqueue(new KeyValuePair<long, long>(now, done));
        while (samples.Count > 2 && now - samples.Peek().Key > 10000) samples.Dequeue();
        double seconds = (now - samples.Peek().Key) / 1000.0, bytes = done - samples.Peek().Value;
        if (seconds < 1 || bytes <= 0) return;
        double speed = bytes / seconds;
        rate.Text = Lang.T("{0} MB/s, {1} left", (speed / 1048576).ToString("0.0", CultureInfo.InvariantCulture), Span((total - done) / speed));
    }

    static string Span(double seconds)
    {
        if (seconds < 60) return Lang.T("under a minute");
        int minutes = (int)Math.Ceiling(seconds / 60);
        return minutes < 60 ? Lang.T("{0} min", minutes) : Lang.T("{0} h {1} min", minutes / 60, minutes % 60);
    }

    // The job is over. text: what it has to say, or null.
    public void Finished(string text)
    {
        line.Text = text ?? "";
        rate.Text = "";
        bar.Share = 0;
        samples.Clear();
        active = null;
        Build();
    }

    // Does the work away from the window, and hands its result to "then" in the window, unless that was closed.
    void Later<T>(Func<T> work, Action<T> then)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            // Whatever a server's answer does to the work, it ends here and not with the whole program.
            T result;
            try { result = work(); } catch (Exception) { result = default(T); }
            ui.Post(x => { if (!gone) then(result); }, null);
        });
    }
}
