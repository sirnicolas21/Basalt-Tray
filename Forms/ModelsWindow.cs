using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

// Every model file in one list: the files of the models that Basalt lists itself, of any other Hugging Face
// repository that is named here, and what else is in the models folder. For each it shows its size and whether
// it is here, and it downloads, stops, continues, switches to and deletes them.
// The work itself is the tray's: it runs one job at a time, and this window shows that job.
class ModelsWindow : Form
{
    const int Edge = 14;

    // Set by the tray.
    public Func<bool> Busy = () => false;                           // a job runs: a download, an install or an update
    public Action<string, string> Download = (repo, file) => { };
    public Action Cancel = () => { };
    public Func<string, string, Catalog.Model, string> Use = (repo, file, model) => null;       // returns what to say

    class Row
    {
        public Catalog.Model Model;     // null: not on Basalt's list
        public string Repo, File;       // Repo null: a file in the folder that no repository named here has
        public long Size = -1;          // on Hugging Face, in bytes. -1: not known
        public string Hash;             // its SHA-256 there, when known
        public bool Here, Chosen, Newer;        // Chosen: the file that the settings name
        public long OnDisk, Part;
        public string Head;
        public ListViewItem Item;
    }

    readonly string root;
    readonly Settings settings;
    readonly ListView list = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly Panel about = new Panel { AutoScroll = true };
    readonly Label where = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, title = new Label { AutoEllipsis = true }, facts = new Label(),
        fileName = new Label { AutoEllipsis = true }, fileFacts = new Label(), line = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft },
        rate = new Label { TextAlign = ContentAlignment.MiddleRight };
    readonly LinkLabel openFolder = new LinkLabel { TextAlign = ContentAlignment.MiddleRight }, repoLink = new LinkLabel(), guideLink = new LinkLabel();
    readonly CombBar bar = new CombBar();
    readonly TextBox another = new TextBox();
    readonly ToolTip tips = new ToolTip();
    readonly Button show = new Button(), download = new Button(), use = new Button(), delete = new Button(), refresh = new Button(), close = new Button();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 2000 };
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    readonly List<Row> rows = new List<Row>();
    static readonly List<string> extra = new List<string>();       // repositories that the user named here, kept while the tray runs
    // What Hugging Face has in each repository. A null entry: asked, and not known (yet).
    readonly Dictionary<string, Dictionary<string, ModelPack.Published>> listings = new Dictionary<string, Dictionary<string, ModelPack.Published>>(StringComparer.OrdinalIgnoreCase);
    readonly Queue<KeyValuePair<long, long>> samples = new Queue<KeyValuePair<long, long>>();       // when, and how many bytes were here
    readonly List<Font> fonts = new List<Font>();
    readonly Color good, warn, link;
    Catalog catalog;
    Row active;         // the file whose download was started here
    Font plain, bold, big;
    float scale = 1;
    float owedScale, owedFrom;      // the scale changed while the window was minimized: the new one, and the one it had before
    Size owedSize;                  // and how large the window was before that
    bool building;
    Size inside;        // the size the window opens with

    public ModelsWindow(string root, Settings settings)
    {
        this.root = root;
        this.settings = settings;
        Text = Lang.T("Basalt models");
        AutoScaleMode = AutoScaleMode.None;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;
        bool dark = Application.IsDarkModeEnabled;
        good = dark ? Color.FromArgb(95, 205, 125) : Color.FromArgb(20, 125, 55);
        warn = dark ? Color.FromArgb(240, 180, 70) : Color.FromArgb(165, 95, 0);
        link = dark ? Color.FromArgb(120, 175, 255) : Color.FromArgb(0, 102, 204);

        list.Columns.Add(Lang.T("Model"));
        list.Columns.Add(Lang.T("File"));
        list.Columns.Add(Lang.T("Size"), 80, HorizontalAlignment.Right);
        list.Columns.Add(Lang.T("State"));
        openFolder.Text = Lang.T("Open folder");
        repoLink.Text = Lang.T("Its page on Hugging Face");
        guideLink.Text = Lang.T("Basalt's guide for this model");
        another.PlaceholderText = Lang.T("Another Hugging Face repository, as owner/name");
        show.Text = Lang.T("List its files");
        use.Text = Lang.T("Use this model");
        delete.Text = Lang.T("Delete");
        refresh.Text = Lang.T("Refresh");
        close.Text = Lang.T("Close");
        foreach (LinkLabel l in new[] { openFolder, repoLink, guideLink }) { l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = link; l.LinkBehavior = LinkBehavior.HoverUnderline; }
        foreach (Button b in new[] { show, download, use, delete, refresh, close }) b.FlatStyle = FlatStyle.System;
        about.Controls.AddRange(new Control[] { title, facts, repoLink, guideLink, fileName, fileFacts });
        Controls.AddRange(new Control[] { where, openFolder, list, another, show, about, bar, line, rate, refresh, download, use, delete, close });

        list.SelectedIndexChanged += (s, e) => { if (!building) { Describe(); Sync(); } };
        list.DoubleClick += (s, e) => { Row r = Selected; if (r != null && !Busy() && r.Repo != null && !r.Here) StartOrStop(); };
        openFolder.LinkClicked += (s, e) => { try { Directory.CreateDirectory(settings.Models); Launch(settings.Models); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { line.Text = x.Message; } };
        repoLink.LinkClicked += (s, e) => { Row r = Selected; if (r != null && r.Repo != null) Launch(ModelPack.Host + r.Repo); };
        guideLink.LinkClicked += (s, e) => { Row r = Selected; if (r != null && Guide(r) != null) Launch(Guide(r)); };
        show.Click += (s, e) => Named(another.Text.Trim());
        another.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Named(another.Text.Trim()); } };
        download.Click += (s, e) => StartOrStop();
        use.Click += (s, e) => Switch();
        delete.Click += (s, e) => Remove();
        refresh.Click += (s, e) => { listings.Clear(); line.Text = ""; Build(); };
        close.Click += (s, e) => Close();
        tips.SetToolTip(show, Lang.T("Puts the .basalt files of the named repository on the list."));
        tips.SetToolTip(download, Lang.T("Downloads the selected file, or stops that. A stopped download goes on from where it was the next time."));
        tips.SetToolTip(use, Lang.T("Makes the selected file the model that Basalt runs. If Basalt runs, it restarts after asking."));
        tips.SetToolTip(delete, Lang.T("Deletes the selected file from the models folder, after asking."));
        tips.SetToolTip(refresh, Lang.T("Looks in the folder and on Hugging Face again."));
        CancelButton = close;
        Resize += (s, e) => { Settle(); Place(); };
        timer.Tick += (s, e) => Look();

        Open(Screen.FromPoint(Cursor.Position));

        catalog = Catalog.Local(root);
        Build();
        // Not installed yet: the list of the release that would be installed, when GitHub can be reached.
        if (catalog == null) Later(Catalog.Newest, c => { if (c != null && catalog == null) { catalog = c; Build(); } });
        timer.Start();
    }

    // Sizes the window for the monitor it opens on: the one with the mouse pointer.
    void Open(Screen screen)
    {
        Location = screen.WorkingArea.Location;
        Arrange(Native.Scale(screen.Bounds));
        inside = new Size(Math.Min(S(1120), screen.WorkingArea.Width - S(80)), Math.Min(S(640), screen.WorkingArea.Height - S(120)));
        ClientSize = inside;
    }

    // ---- the list ----

    Row Selected { get { return list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Row : null; } }

    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    bool Listed(string repo) { return catalog != null && catalog.Models.Any(m => Same(m.Repo, repo)); }

    // Makes the rows anew: Basalt's models, then the other repositories, then the files that are only in the folder.
    void Build()
    {
        Row was = Selected;
        building = true;
        list.BeginUpdate();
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
        list.EndUpdate();
        building = false;
        // A repository that was named here has no rows before Hugging Face has answered.
        foreach (string r in rows.Where(x => x.Repo != null).Select(x => x.Repo).Concat(extra).Distinct(StringComparer.OrdinalIgnoreCase).ToList()) Ask(r);
        // The rows are new ones: the download that runs is found again among them.
        if (active != null) { Row a = active; active = rows.FirstOrDefault(x => Same(x.File, a.File) && Same(x.Repo ?? "", a.Repo ?? "")); }
        Look();
        Row pick = (was == null ? null : rows.FirstOrDefault(x => Same(x.File, was.File) && Same(x.Repo ?? "", was.Repo ?? "")))
            ?? rows.FirstOrDefault(x => x.Chosen) ?? rows.FirstOrDefault();
        if (pick != null) { pick.Item.Selected = true; pick.Item.EnsureVisible(); }
        Describe();
        Sync();
    }

    // head: the model, the repository or what else the file belongs to. It is written once, at the first of its files.
    void Add(string head, Catalog.Model m, string repo, string file)
    {
        var r = new Row { Model = m, Repo = repo, File = file };
        bool first = rows.Count == 0 || rows[rows.Count - 1].Head != head;
        r.Head = head;
        r.Item = new ListViewItem(new[] { first ? head : "", file, "", "" }) { Tag = r, UseItemStyleForSubItems = false };
        if (bold != null) r.Item.Font = bold;
        rows.Add(r);
        list.Items.Add(r.Item);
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
        if (first != null) { first.Item.Selected = true; first.Item.EnsureVisible(); list.Focus(); return; }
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
            Set(r, 2, r.Size >= 0 ? Amount(r.Size) : r.Here ? Amount(r.OnDisk) : "", list.ForeColor);
            if (r == active && busy) continue;      // its state is the download's progress
            if (r.Chosen && r.Here) Set(r, 3, r.Newer ? Lang.T("In use, a newer one is out") : Lang.T("In use"), r.Newer ? warn : good);
            else if (r.Newer) Set(r, 3, Lang.T("Downloaded, a newer one is out"), warn);
            else if (r.Here) Set(r, 3, Lang.T("Downloaded"), list.ForeColor);
            else if (r.Part > 0) Set(r, 3, r.Size > 0 ? Lang.T("Partly downloaded, {0}%", r.Part * 100 / r.Size) : Lang.T("Partly downloaded"), warn);
            else Set(r, 3, Lang.T("Not downloaded"), SystemColors.GrayText);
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

    static void Set(Row r, int column, string text, Color colour)
    {
        ListViewItem.ListViewSubItem s = r.Item.SubItems[column];
        if (s.Text != text) s.Text = text;
        if (s.ForeColor != colour) s.ForeColor = colour;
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
        if (title.Text == head && facts.Text == one && fileFacts.Text == two && fileName.Text == file && repoLink.Visible == repo && guideLink.Visible == guide) return;
        title.Text = head;
        facts.Text = one;
        fileName.Text = file;
        fileFacts.Text = two;
        repoLink.Visible = repo;
        guideLink.Visible = guide;
        PlaceAbout();
    }

    // ---- what the buttons do ----

    void Sync()
    {
        bool busy = Busy();
        Row r = Selected;
        string text = busy ? Lang.T("Stop") : r != null && r.Part > 0 ? Lang.T("Continue download") : r != null && r.Newer ? Lang.T("Download the newer one") : Lang.T("Download");
        if (download.Text != text) download.Text = text;
        download.Enabled = busy || (r != null && r.Repo != null && (!r.Here || r.Newer));
        use.Enabled = !busy && r != null && r.Here && !r.Chosen;
        // The file of the settings stays: another one is put to use first.
        delete.Enabled = !busy && r != null && (r.Here || r.Part > 0) && !r.Chosen;
        if (!busy && active != null) active = null;
    }

    bool Yes(string question)
    {
        using (var q = new Question(question, false)) { q.ShowDialog(this); return q.Yes; }
    }

    void StartOrStop()
    {
        if (Busy()) { Cancel(); line.Text = Lang.T("Stopping"); return; }
        Row r = Selected;
        if (r == null || r.Repo == null) return;
        long free = Free(), need = r.Size - r.Part;
        if (r.Size >= 0 && free >= 0 && free < need + (1L << 30))
        {
            MessageBox.Show(this, Lang.T("The model needs {0} GB, and the drive has {1} GB free.", ModelPack.GB(need), ModelPack.GB(free)), "Basalt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string question = r.Size < 0 ? Lang.T("Download {0}?", r.File)
            : Lang.T("Download {0}?\n\nIt is {1} GB.", r.File, ModelPack.GB(r.Size)) + (r.Part > 0 ? " " + Lang.T("{0} GB of it are here already.", ModelPack.GB(r.Part)) : "");
        if (r.Chosen && r.Here) question += "\n\n" + Lang.T("Basalt keeps running until the download is complete, then restarts with the new file.");
        if (!Yes(question) || Busy()) return;       // busy: another job began while the question was open
        active = r;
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
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is IOException) { line.Text = e.Message; }
    }

    // ---- what the tray's job reports ----

    public void Status(string text) { line.Text = text; Sync(); }

    public void Amount(long done, long total, bool downloading)
    {
        long percent = total > 0 ? Math.Min(100, done * 100 / total) : 0;
        bar.What = downloading ? Fills.Get : Fills.Check;
        bar.Share = total > 0 ? (float)((double)done / total) : 0;
        if (active != null) Set(active, 3, downloading ? Lang.T("Downloading {0}%", percent) : Lang.T("Checking {0}%", percent), warn);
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
            ui.Post(x => { if (!IsDisposed) then(result); }, null);
        });
    }

    // ---- layout: every size is given at 100% and scaled for the monitor ----

    int S(int v) { return (int)Math.Round(v * scale); }

    int Wide(Button b, params string[] texts)
    {
        return texts.Concat(new[] { b.Text }).Max(t => TextRenderer.MeasureText(t, plain).Width) + S(28);
    }

    int Tall(Label l, int width)
    {
        return l.Text.Length == 0 ? 0 : TextRenderer.MeasureText(l.Text, l.Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + S(4);
    }

    void Arrange(float to)
    {
        scale = to;
        // The fonts of an earlier scale are kept until the window closes: a control may still hold one.
        fonts.Add(plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel));
        fonts.Add(bold = new Font(plain, FontStyle.Bold));
        fonts.Add(big = new Font("Segoe UI", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel));
        Font = plain;
        title.Font = big;
        fileName.Font = bold;
        foreach (Row r in rows) r.Item.Font = bold;         // the first column: the model's name
        MinimumSize = new Size(S(900), S(480));
        Place();
    }

    void Place()
    {
        if (plain == null || WindowState == FormWindowState.Minimized) return;
        int w = ClientSize.Width, h = ClientSize.Height, e = S(Edge), gap = S(10), row = S(22), button = S(28);
        int buttons = h - e - button, lineTop = buttons - gap - row, barTop = lineTop - S(4) - S(28), boxTop = barTop - S(8) - S(25), top = e + row + S(6);
        int listWidth = Math.Max(S(500), (w - 2 * e - gap) * 63 / 100), showWidth = Wide(show);
        SuspendLayout();
        openFolder.SetBounds(w - e - S(150), e, S(150), row);
        where.SetBounds(e, e, w - 2 * e - S(160), row);
        list.SetBounds(e, top, listWidth, boxTop - gap - top);
        list.Columns[0].Width = S(150);
        list.Columns[2].Width = S(78);
        list.Columns[3].Width = S(176);
        list.Columns[1].Width = Math.Max(S(120), listWidth - S(150) - S(78) - S(176) - SystemInformation.VerticalScrollBarWidth - S(6));
        another.SetBounds(e, boxTop, listWidth - showWidth - S(6), S(25));
        show.SetBounds(e + listWidth - showWidth, boxTop - 1, showWidth, S(27));
        about.SetBounds(e + listWidth + gap + S(4), top, w - 2 * e - listWidth - gap - S(4), barTop - gap - top);
        bar.SetBounds(e, barTop, w - 2 * e, S(28));
        rate.SetBounds(w - e - S(250), lineTop, S(250), row);
        line.SetBounds(e, lineTop, w - 2 * e - S(260), row);
        refresh.SetBounds(e, buttons, Wide(refresh), button);
        int x = w - e;
        foreach (Button b in new[] { close, delete, use, download })
        {
            int width = b == download ? Wide(b, Lang.T("Stop"), Lang.T("Download"), Lang.T("Continue download"), Lang.T("Download the newer one")) : Wide(b);
            x -= width;
            b.SetBounds(x, buttons, width, button);
            x -= S(8);
        }
        ResumeLayout();
        PlaceAbout();
    }

    void PlaceAbout()
    {
        if (plain == null) return;
        int w = about.ClientSize.Width - S(6), y = 0;
        about.SuspendLayout();
        about.AutoScrollPosition = Point.Empty;
        title.SetBounds(0, y, w, S(26));
        y += S(32);
        int tall = Tall(facts, w);
        facts.SetBounds(0, y, w, tall);
        y += tall + (tall > 0 ? S(6) : 0);
        foreach (LinkLabel l in new[] { repoLink, guideLink })
        {
            if (!l.Visible) continue;
            l.SetBounds(0, y, w, S(20));
            y += S(22);
        }
        y += S(12);
        fileName.SetBounds(0, y, w, S(20));
        y += S(24);
        fileFacts.SetBounds(0, y, w, Tall(fileFacts, w));
        about.ResumeLayout();
    }

    // WinForms takes a font to be meant for the main monitor, and resizes it when the window is made on
    // another one. So the layout is set once more here, after that, with the sizes this monitor needs.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        ClientSize = inside;
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + (a.Width - Width) / 2, a.Y + Math.Max(0, (a.Height - Height) / 2));
        Look();     // with what the tray has set by now: whether a job runs
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetForegroundWindow(Handle);
        list.Focus();
    }

    // Windows asks how large the window is to be on a monitor with another scale. Its own answer is the right one: the same
    // share of the screen, and for a window that is maximized or at a side of the screen what that takes there. WinForms
    // would go by the size of its font, and the window would be another one after every move.
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        // On a monitor with another scale, or its monitor's scale was changed: Windows names the new scale, and WinForms takes the new size.
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        if (WindowState == FormWindowState.Minimized)
        {
            // Nothing of it shows, and the size that it has now is not its own. It is arranged when it is back.
            if (owedScale == 0) { owedSize = RestoreBounds.Size; owedFrom = scale; }
            base.WndProc(ref m);
            owedScale = to;
            return;
        }
        base.WndProc(ref m);
        Arrange(to);
    }

    // Back from being minimized, after the scale changed meanwhile: arranged for it, with the share of the screen that it had.
    void Settle()
    {
        if (owedScale == 0 || WindowState == FormWindowState.Minimized) return;
        float to = owedScale;
        owedScale = 0;
        Arrange(to);
        if (WindowState != FormWindowState.Normal) return;
        Rectangle area = Screen.FromControl(this).WorkingArea;
        Size = new Size(Math.Min(area.Width, (int)Math.Round(owedSize.Width * to / owedFrom)), Math.Min(area.Height, (int)Math.Round(owedSize.Height * to / owedFrom)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); tips.Dispose(); foreach (Font f in fonts) f.Dispose(); }
        base.Dispose(disposing);
    }
}
