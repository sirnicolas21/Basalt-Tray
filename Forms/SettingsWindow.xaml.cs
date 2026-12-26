using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

// What a new folder does not have yet: which model, where it is kept, the server's options, network sharing,
// and the program's language and light or dark look.
// It opens by itself in a folder that was never set up, and from the tray menu.
// The models to pick from are the ones Basalt lists itself (Catalog), with the options it recommends for each.
// Any other repository is named in the models window.
sealed partial class SettingsWindow : Ui.Pane
{
    // One line of the model list: one file of one model.
    class Pick
    {
        public string Repo, File;
        public Catalog.Model Model;     // null: not one of Basalt's list, so it goes by its file name
        public bool Alone;              // there is no list to tell it apart from

        // A model with several files has a line for each, told apart by what differs in their names.
        public override string ToString()
        {
            string name = Path.GetFileNameWithoutExtension(File);
            if (Model == null) return Alone ? name : name + "  ·  " + Repo;
            if (Model.Packs.Length < 2) return Model.Name;
            string[][] words = Model.Packs.Select(p => Path.GetFileNameWithoutExtension(p).Split('-')).ToArray();
            int same = 0;
            while (words.All(w => w.Length > same && w[same] == words[0][same])) same++;
            string own = string.Join("-", name.Split('-').Skip(same));
            return Model.Name + "  ·  " + (own.Length > 0 ? own : name);
        }
    }

    readonly string root;
    readonly Settings settings;
    readonly Server server;
    readonly Func<bool> busy;
    static readonly string[] AnyKv = { "fp16", "fp8", "int8", "nvfp4", "k8v4", "k8v5" };
    readonly SynchronizationContext ui;
    // What Hugging Face has in a repository: file sizes. A null entry: asked, and not known (yet).
    readonly Dictionary<string, Dictionary<string, long>> sizes = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
    Catalog catalog;        // null: Basalt's list of models is not known, so there is only the model that is set
    Pick chosen;
    // The options that each model had in this window when another one was picked, to come back with it.
    readonly Dictionary<string, string[]> had = new Dictionary<string, string[]>();
    bool filling;           // the fields are being set by the program, not by the user
    bool gone;
    Settings copied;        // another folder's settings, taken on OK
    bool unreadKey;         // there is a key file that cannot be read

    public bool Saved;
    // Moves the installation, after asking. Null, or why it cannot be done.
    public Func<string> Relocate;
    readonly string opened;         // what the fields had when the window opened

    public SettingsWindow(string root, Settings settings, Server server, bool first, Func<bool> busy)
    {
        InitializeComponent();
        Limit();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.root = root;
        this.settings = settings;
        this.server = server;
        this.busy = busy;
        if (first) { intro.Visibility = Visibility.Visible; place.Visibility = Visibility.Collapsed; }
        here.Text = root.TrimEnd('\\').Replace("\\", "\\\u200B");      // a long one goes on in the next line after a folder's name
        foreach (string k in AnyKv) kv.Items.Add(k);
        foreach (string v in new[] { "off", "dynamic", "cpu" }) vision.Items.Add(v);
        foreach (string l in new[] { Lang.T("Same as Windows"), "English", "Ελληνικά" }) language.Items.Add(l);
        foreach (string t in new[] { Lang.T("Same as Windows"), Lang.T("Light"), Lang.T("Dark") }) theme.Items.Add(t);
        browse.Click += (s, e) => Browse();
        copy.Click += (s, e) => Copy();
        move.Click += (s, e) => Move();
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        show.Checked += (s, e) => key.Shown = true;
        show.Unchecked += (s, e) => key.Shown = false;
        share.Checked += (s, e) => key.IsEnabled = show.IsEnabled = true;
        share.Unchecked += (s, e) => key.IsEnabled = show.IsEnabled = false;
        key.IsEnabled = show.IsEnabled = false;

        Fill(settings, Options.Parse(server.Args()), settings.Models, settings.Share);
        try { if (File.Exists(server.KeyFile)) key.Text = Server.KeyIn(server.KeyFile); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { unreadKey = true; }
        opened = All();
        model.SelectionChanged += (s, e) => { if (!filling) Choose(model.SelectedItem as Pick); };
        folder.TextChanged += (s, e) => { if (!filling) Note(); };
        Offer(Catalog.Local(root));
        // Not installed yet: the list of the release that would be installed, when GitHub can be reached.
        if (catalog == null) Later(Catalog.Newest, c => { if (c != null && catalog == null) Offer(c); });
        Loaded += (s, e) => { Native.SetForegroundWindow(Handle); ok.Focus(); };
        Closed += (s, e) => gone = true;
    }

    // ---- the model list ----

    // Does the work away from the window, and hands its result to "then" in the window, unless that was closed.
    void Later<T>(Func<T> work, Action<T> then)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            T result;
            try { result = work(); } catch (Exception) { result = default(T); }
            ui.Post(x => { if (!gone) then(result); }, null);
        });
    }

    static void Items(ComboBox box, string[] values)
    {
        if (box.Items.Cast<string>().SequenceEqual(values)) return;
        string text = box.Text;
        box.Items.Clear();
        foreach (string v in values) box.Items.Add(v);
        box.Text = text;
    }

    // Puts Basalt's models into the box. The one that is set is there too when it is not one of them.
    void Offer(Catalog c)
    {
        catalog = c;
        var picks = new List<Pick>();
        if (c != null) foreach (Catalog.Model m in c.Models) foreach (string f in m.Packs) picks.Add(new Pick { Repo = m.Repo, File = f, Model = m });
        Pick set = picks.FirstOrDefault(p => string.Equals(p.Repo, chosen.Repo, StringComparison.OrdinalIgnoreCase) && string.Equals(p.File, chosen.File, StringComparison.OrdinalIgnoreCase));
        if (set == null) picks.Insert(0, set = new Pick { Repo = chosen.Repo, File = chosen.File, Alone = c == null });
        chosen = set;
        filling = true;
        model.Items.Clear();
        foreach (Pick p in picks) model.Items.Add(p);
        model.SelectedItem = set;
        Kinds();
        filling = false;
        Note();
    }

    // The KV cache kinds to pick from: those Basalt recommends for the model, else all.
    void Kinds() { Items(kv, chosen.Model == null || chosen.Model.Kv.Length == 0 ? AnyKv : chosen.Model.Kv); }

    // The model that a line is of, also for a file that the list does not name in a repository that it does.
    string Of(Pick p)
    {
        Catalog.Model m = p.Model ?? (catalog == null ? null : catalog.Find(p.Repo, p.File));
        return m == null ? p.Repo + "/" + p.File : m.Repo + " " + m.Name;
    }

    // A model picked from the list brings what Basalt recommends for it, or the options it had here before.
    // Another file of the same model keeps the options.
    void Choose(Pick p)
    {
        if (p == null) return;
        Catalog.Model m = p.Model;
        string from = Of(chosen), to = Of(p);
        string[] own;
        if (from != to) had[from] = new[] { kv.Text, context.Text, vision.Text };
        chosen = p;
        filling = true;
        Kinds();
        if (from != to && had.TryGetValue(to, out own)) { kv.Text = own[0]; context.Text = own[1]; vision.Text = own[2]; }
        else if (m != null && from != to)
        {
            if (m.Kv.Length > 0 && !m.Kv.Contains(kv.Text.Trim())) kv.Text = m.Kv[0];
            if (m.Context > 0) context.Text = m.Context.ToString();
            vision.Text = m.Images ? "dynamic" : "off";
        }
        filling = false;
        Note();
    }

    // Under the model: that its file is in the folder already, or how much there is to download.
    void Note()
    {
        string r = chosen.Repo, f = chosen.File, where = folder.Text.Trim(), text = "";
        try
        {
            if (Settings.Rooted(where) && File.Exists(Path.Combine(where, f)))
                text = Lang.T("In the folder already, {0} GB.", ModelPack.GB(new FileInfo(Path.Combine(where, f)).Length));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
        Dictionary<string, long> known;
        long size;
        if (text == "" && sizes.TryGetValue(r, out known))
        {
            if (known != null) text = known.TryGetValue(f, out size) ? Lang.T("{0} GB to download.", ModelPack.GB(size)) : Lang.T("Hugging Face has no such file in this repository.");
        }
        else if (text == "")
        {
            sizes[r] = null;
            Later(() =>
            {
                try { return ModelPack.Sizes(r); }
                catch (Exception e) when (e is HttpRequestException || e is IOException || e is JsonException) { return null; }
            }, got => { sizes[r] = got; Note(); });
        }
        fileNote.Text = text;
    }

    // ---- the values ----

    void Fill(Settings s, Options o, string models, bool shared)
    {
        filling = true;
        folder.Text = models;
        chosen = new Pick { Repo = s.ModelRepo, File = s.ModelFile };
        had.Clear();
        alias.Text = o.Alias;
        port.Text = o.Port;
        context.Text = o.Context;
        running.Text = o.Running;
        kv.Text = o.Kv;
        vision.Text = o.Vision.Length > 0 ? o.Vision : "off";
        idle.Text = o.Idle.Length > 0 ? o.Idle : "0";
        lazy.IsChecked = o.Lazy;
        other.Text = o.Other;
        share.IsChecked = shared;
        language.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.Languages, s.Language));
        theme.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.Themes, s.Theme));
        filling = false;
        if (model.Items.Count > 0) Offer(catalog);      // not yet while the window is being made
    }

    Options Typed()
    {
        Options o = Options.Parse(other.Text);
        o.Alias = alias.Text.Trim();
        o.Port = port.Text.Trim();
        o.Context = context.Text.Trim();
        o.Running = running.Text.Trim();
        o.Kv = kv.Text.Trim();
        o.Vision = vision.Text.Trim();
        o.Idle = idle.Text.Trim();
        o.Lazy = lazy.IsChecked == true;
        return o;
    }

    static bool Same(string a, string b)
    {
        return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    void Browse()
    {
        var d = new OpenFolderDialog { Title = Lang.T("The folder that holds the model file, or will hold it.") };
        if (Directory.Exists(folder.Text.Trim())) d.InitialDirectory = Path.GetFullPath(folder.Text.Trim());
        if (d.ShowDialog(this) == true) folder.Text = d.FolderName;
    }

    void Copy()
    {
        var d = new OpenFolderDialog { Title = Lang.T("A folder where BasaltTray already runs. Its settings are put into this window.") };
        if (d.ShowDialog(this) == true) Take(d.FolderName);
    }

    // Shows another folder's settings here. They are saved with OK, like what is typed.
    void Take(string from)
    {
        Say("");
        string args = Path.Combine(from, "basalt-args.txt"), theirKey = Path.Combine(from, "api-key.txt");
        if (Same(Path.GetFullPath(from), Path.GetFullPath(root)) || Same(Path.GetFullPath(from), Path.GetFullPath(settings.Folder))) { Say(Lang.T("That is this folder.")); return; }
        if (!File.Exists(Path.Combine(from, "settings.json")) && !File.Exists(args)) { Say(Lang.T("There are no Basalt settings in {0}.", from)); return; }
        copied = Settings.Peek(from);
        try { if (key.Text.Trim().Length == 0 && File.Exists(theirKey)) key.Text = Server.KeyIn(theirKey); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say(e.Message); }
        // Its model is used where it is, unless this folder has the file itself.
        bool theirs = File.Exists(Path.Combine(copied.Models, copied.ModelFile)) && !File.Exists(Path.Combine(settings.Folder, "models", copied.ModelFile));
        Fill(copied, File.Exists(args) ? Options.Parse(File.ReadAllText(args)) : Typed(), theirs ? copied.Models : Path.Combine(settings.Folder, "models"), copied.Share);
    }

    void Say(string text) { trouble.Text = text; }

    // Everything that can be set here, to see whether something was changed.
    string All()
    {
        return string.Join("\n", chosen.Repo.ToLowerInvariant(), chosen.File.ToLowerInvariant(), folder.Text, Typed(), share.IsChecked, key.Text, language.SelectedIndex, theme.SelectedIndex);
    }

    void Move()
    {
        Say("");
        if (All() != opened) { Say(Lang.T("Save your changes with OK first. Then move.")); return; }
        if (busy()) { Say(Lang.T("Basalt is downloading or installing right now. Try again when that is done.")); return; }
        string not = Relocate();
        if (not != null && !gone) Say(not);
    }

    // Null when everything typed can be used, else what is wrong and where.
    string Wrong(out UIElement where)
    {
        int n;
        double seconds;
        where = folder;
        string f = folder.Text.Trim();
        if (f.Length > 0 && !Settings.Rooted(f)) return Lang.T("Give the folder with its whole path, like D:\\basalt\\models.");
        where = alias;
        if (alias.Text.IndexOf('"') >= 0) return Lang.T("The name cannot have quotes in it.");
        where = port;
        if (!int.TryParse(port.Text.Trim(), out n) || n < 1 || n > 65535) return Lang.T("The port is a number from 1 to 65535.");
        where = context;
        if (context.Text.Trim().Length > 0 && (!int.TryParse(context.Text.Trim(), out n) || n < 1)) return Lang.T("The longest context is a whole number of tokens.");
        where = running;
        if (running.Text.Trim().Length > 0 && (!int.TryParse(running.Text.Trim(), out n) || n < 1)) return Lang.T("Requests at once is a whole number, 1 or more.");
        where = kv;
        if (!Regex.IsMatch(kv.Text.Trim(), @"^[\w.-]*$")) return Lang.T("The KV cache is one word, like int8.");
        where = vision;
        if (!Regex.IsMatch(vision.Text.Trim(), @"^[\w.,-]*$")) return Lang.T("Images is off, dynamic, cpu or a GPU number.");
        where = idle;
        if (idle.Text.Trim().Length > 0 && (!double.TryParse(idle.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds < 0))
            return Lang.T("Give the seconds as a number. 0 keeps the model on the GPU.");
        where = other;
        foreach (string word in Options.Words(other.Text))
        {
            string name = word.Split('=')[0];
            if (name == "--host" || name == "--api-key" || name == "--api-key-file") return Lang.T("{0} is set by the box under Network.", name);
        }
        if (other.Text.Split('"').Length % 2 == 0) return Lang.T("A quote in the other options is not closed.");
        if (Options.Parse(other.Text).Any) return Lang.T("One of the other options has its own field above.");
        where = key;
        if (share.IsChecked == true && key.Text.Trim().Any(c => c <= ' ' || c > '~')) return Lang.T("The API key has plain letters, digits and signs only, without spaces.");
        return null;
    }

    void Accept()
    {
        UIElement where;
        string wrong = Wrong(out where);
        if (wrong == null && busy()) wrong = Lang.T("Basalt is downloading or installing right now. Press OK again when that is done.");
        if (wrong != null)
        {
            Say(wrong);
            if (where == key) key.Enter(); else where.Focus();
            return;
        }
        Saved = true;
        Close();
    }

    // Writes settings.json, basalt-args.txt and, for sharing, the key.
    public void Store()
    {
        if (copied != null) settings.CopyLook(copied);
        string f = folder.Text.Trim();
        settings.ModelFolder = f.Length == 0 || Same(f, Path.Combine(settings.Folder, "models")) ? "" : f;
        settings.ModelRepo = chosen.Repo;
        settings.ModelFile = chosen.File;
        settings.Share = share.IsChecked == true;
        settings.Language = Settings.Languages[Math.Max(0, language.SelectedIndex)];
        settings.Theme = Settings.Themes[Math.Max(0, theme.SelectedIndex)];
        settings.Save();
        server.SaveArgs(Typed().ToString());
        if (share.IsChecked == true && !(unreadKey && key.Text.Trim().Length == 0)) server.SetKey(key.Text.Trim());
    }
}
