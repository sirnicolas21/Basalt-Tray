using System;
using System.Collections.Generic;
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

// What a new folder does not have yet: which model, where it is kept, the server's options, network sharing,
// and the program's language and light or dark look.
// It opens by itself in a folder that was never set up, and from the tray menu.
// The models to pick from are the ones Basalt lists itself (Catalog), with the options it recommends for each.
// Any other repository is named in the models window.
class SettingsWindow : Form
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

    const int Edge = 16, Field = 180, Wide = 320, Row = 30, Line = 23;

    readonly string root;
    readonly Settings settings;
    readonly Server server;
    readonly Func<bool> busy;
    readonly List<KeyValuePair<Control, Rectangle>> places = new List<KeyValuePair<Control, Rectangle>>();    // at 100%
    readonly List<Label> heads = new List<Label>();
    readonly List<Font> fonts = new List<Font>();
    readonly ToolTip tips = new ToolTip();
    static readonly string[] AnyKv = { "fp16", "fp8", "int8", "nvfp4", "k8v4", "k8v5" };

    readonly TextBox folder, key, alias, port, context, running, idle, other;
    readonly ComboBox model, kv, vision, language, theme;
    readonly Label fileNote;
    readonly CheckBox lazy, share, show;
    readonly SynchronizationContext ui = new WindowsFormsSynchronizationContext();
    // What Hugging Face has in a repository: file sizes. A null entry: asked, and not known (yet).
    readonly Dictionary<string, Dictionary<string, long>> sizes = new Dictionary<string, Dictionary<string, long>>(StringComparer.OrdinalIgnoreCase);
    Catalog catalog;        // null: Basalt's list of models is not known, so there is only the model that is set
    Pick chosen;
    // The options that each model had in this window when another one was picked, to come back with it.
    readonly Dictionary<string, string[]> had = new Dictionary<string, string[]>();
    bool filling;           // the fields are being set by the program, not by the user
    Font plain, bold;
    int y = 14;
    float scale = 1;
    Settings copied;        // another folder's settings, taken on OK
    bool unreadKey;         // there is a key file that cannot be read

    public bool Saved;

    public SettingsWindow(string root, Settings settings, Server server, bool first, Func<bool> busy)
    {
        this.root = root;
        this.settings = settings;
        this.server = server;
        this.busy = busy;
        Text = Lang.T("Basalt settings");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        Icon = AppIcon.Icon;
        StartPosition = FormStartPosition.Manual;

        if (first)
        {
            Put(new Label { Text = Lang.T("This folder is not set up yet. Check the settings, or copy them from a folder where Basalt already runs. "
                + "Nothing is downloaded before you say yes.") }, Edge, y, Field + Wide - Edge, 50);
            y += 56;
        }

        Head(Lang.T("Model"));
        Caption(Lang.T("Model"));
        model = Put(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, Field, y, Wide, Line);
        y += Row - 4;
        fileNote = Put(new Label { ForeColor = SystemColors.GrayText }, Field, y, Wide, 20);
        y += 26;
        Caption(Lang.T("Folder"));
        folder = Put(new TextBox(), Field, y, Wide - 84, Line);
        Button browse = Put(new Button { Text = Lang.T("Browse…"), FlatStyle = FlatStyle.System }, Field + Wide - 78, y - 1, 78, Line + 2);
        browse.Click += (s, e) => Browse();
        y += Row - 4;
        Put(new Label { Text = Lang.T("A model file that is already there is used as it is."), ForeColor = SystemColors.GrayText }, Field, y, Wide, 20);
        y += 26;

        Head(Lang.T("Server"));
        alias = Box(Lang.T("Name for clients"));
        port = Box(Lang.T("Port"), 90);
        context = Box(Lang.T("Longest context"), 90, Lang.T("tokens"));
        running = Box(Lang.T("Requests at once"), 90);
        Caption(Lang.T("KV cache"));
        kv = Put(new ComboBox(), Field, y, 90, Line);
        kv.Items.AddRange(AnyKv);
        y += Row;
        Caption(Lang.T("Images"));
        vision = Put(new ComboBox(), Field, y, 90, Line);
        vision.Items.AddRange(new object[] { "off", "dynamic", "cpu" });
        y += Row;
        idle = Box(Lang.T("Free the GPU after"), 90, Lang.T("seconds without a request (0: never)"));
        lazy = Tick(Lang.T("Load the model at the first request, not at start"));
        other = Box(Lang.T("Other options"));

        Head(Lang.T("Network"));
        share = Tick(Lang.T("Let other devices on the network connect, with the API key"));
        Caption(Lang.T("API key"));
        key = Put(new TextBox { UseSystemPasswordChar = true, PlaceholderText = Lang.T("Empty: a new one is made") }, Field, y, Wide - 96, Line);
        show = Put(new CheckBox { Text = Lang.T("Show"), FlatStyle = FlatStyle.System }, Field + Wide - 88, y, 88, Line);
        y += Row;
        show.CheckedChanged += (s, e) => key.UseSystemPasswordChar = !show.Checked;
        share.CheckedChanged += (s, e) => key.Enabled = show.Enabled = share.Checked;
        key.Enabled = show.Enabled = false;

        Head(Lang.T("Program"));
        Caption(Lang.T("Language and theme"));
        language = Put(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, Field, y, 155, Line);
        language.Items.AddRange(new object[] { Lang.T("Same as Windows"), "English", "Ελληνικά" });
        theme = Put(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, Field + 165, y, 155, Line);
        theme.Items.AddRange(new object[] { Lang.T("Same as Windows"), Lang.T("Light"), Lang.T("Dark") });
        y += Row;

        y += 10;
        Button copy = Put(new Button { Text = Lang.T("Copy from another folder…"), FlatStyle = FlatStyle.System }, Edge, y, 210, 27);
        Button ok = Put(new Button { Text = Lang.T("OK"), FlatStyle = FlatStyle.System }, Field + Wide - 174, y, 84, 27);
        Button cancel = Put(new Button { Text = Lang.T("Cancel"), FlatStyle = FlatStyle.System }, Field + Wide - 84, y, 84, 27);
        y += 27 + Edge;
        copy.Click += (s, e) => Copy();
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = ok;

        tips.SetToolTip(model, Lang.T("The models this Basalt can run. Picking one sets the options Basalt recommends for it. Where a model is listed twice, the larger file is more exact and needs more memory."));
        tips.SetToolTip(folder, Lang.T("Where the model file is kept. Another Basalt folder's models folder works too."));
        tips.SetToolTip(alias, Lang.T("The model name that programs ask for."));
        tips.SetToolTip(port, Lang.T("11434 is Ollama's port, so programs made for Ollama find Basalt there."));
        tips.SetToolTip(context, Lang.T("The longest conversation, in tokens. More takes more VRAM."));
        tips.SetToolTip(running, Lang.T("Requests that run at the same time. The others wait."));
        tips.SetToolTip(kv, Lang.T("How a conversation is kept on the GPU. For a model from the list, these are the kinds Basalt recommends, the first one most."));
        tips.SetToolTip(vision, Lang.T("Reading images: off, dynamic (on the GPU while an image is read) or cpu (slow)."));
        tips.SetToolTip(other, Lang.T("Any other option of basalt serve, as on its command line."));
        tips.SetToolTip(share, Lang.T("Without it only this PC can use Basalt. The key is kept in api-key.txt. The tray menu copies it."));
        tips.SetToolTip(browse, Lang.T("Picks the folder that the model files are in."));
        tips.SetToolTip(copy, Lang.T("Takes the settings of another Basalt folder over into this window. Nothing is saved before OK."));
        tips.SetToolTip(show, Lang.T("Shows the key while this is ticked."));
        tips.SetToolTip(key, Lang.T("The key that other devices give. Type or paste your own, or leave it empty to get a new one."));

        Fill(settings, Options.Parse(server.Args()), settings.Models, settings.Share);
        try { if (File.Exists(server.KeyFile)) key.Text = Server.KeyIn(server.KeyFile); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { unreadKey = true; }
        model.SelectedIndexChanged += (s, e) => { if (!filling) Choose(model.SelectedItem as Pick); };
        folder.TextChanged += (s, e) => { if (!filling) Note(); };
        Offer(Catalog.Local(root));
        // Not installed yet: the list of the release that would be installed, when GitHub can be reached.
        if (catalog == null) Later(Catalog.Newest, c => { if (c != null && catalog == null) Offer(c); });
        Screen screen = Screen.FromPoint(Cursor.Position);
        Location = screen.WorkingArea.Location;
        Arrange(Native.Scale(screen.Bounds));
    }

    // ---- layout: every place is kept at 100% and scaled for the monitor ----

    T Put<T>(T c, int x, int top, int w, int h) where T : Control
    {
        places.Add(new KeyValuePair<Control, Rectangle>(c, new Rectangle(x, top, w, h)));
        Controls.Add(c);
        return c;
    }

    void Head(string text)
    {
        y += 6;
        heads.Add(Put(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft }, Edge, y, Field + Wide - Edge, Line));
        y += Row - 2;
    }

    void Caption(string text)
    {
        Put(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft }, Edge, y, Field - Edge - 4, Line);
    }

    TextBox Box(string name, int width = Wide, string unit = null)
    {
        Caption(name);
        TextBox t = Put(new TextBox(), Field, y, width, Line);
        if (unit != null) Put(new Label { Text = unit, TextAlign = ContentAlignment.MiddleLeft }, Field + width + 6, y, Wide - width - 6, Line);
        y += Row;
        return t;
    }

    CheckBox Tick(string text)
    {
        CheckBox c = Put(new CheckBox { Text = text, FlatStyle = FlatStyle.System }, Edge, y, Field + Wide - Edge, Line);
        y += Row;
        return c;
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    void Arrange(float to)
    {
        scale = to;
        // The fonts of an earlier scale are kept until the window closes: a control may still hold one.
        fonts.Add(plain = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel));
        fonts.Add(bold = new Font(plain, FontStyle.Bold));
        if (AutoScroll) AutoScrollPosition = Point.Empty;       // the places below are counted from the top
        SuspendLayout();
        Font = plain;
        foreach (Label h in heads) h.Font = bold;
        foreach (var p in places) p.Key.SetBounds(S(p.Value.X), S(p.Value.Y), S(p.Value.Width), S(p.Value.Height));
        ResumeLayout();
        // Windows selects the text of a list box that gets a new size.
        foreach (ComboBox c in new[] { kv, vision }) if (c.IsHandleCreated && !c.Focused) c.SelectionLength = 0;
        Fit();
    }

    // Windows measures the frame for the main monitor's scale, so the inside is measured after it was set.
    void Fit()
    {
        var want = new Size(S(Field + Wide + Edge), S(y));
        // A screen that is not high enough for all of it: the window ends where the screen does, and its inside scrolls.
        int free = Screen.FromPoint(Location).WorkingArea.Height - (Height - ClientSize.Height) - S(8);
        bool scrolls = want.Height > free;
        AutoScrollMinSize = scrolls ? new Size(0, want.Height) : Size.Empty;
        AutoScroll = scrolls;
        if (scrolls) want = new Size(want.Width + SystemInformation.VerticalScrollBarWidth, free);
        ClientSize = want;
        if (IsHandleCreated && ClientSize != want) Size = new Size(Width + want.Width - ClientSize.Width, Height + want.Height - ClientSize.Height);
    }

    // WinForms takes a font to be meant for the main monitor, and resizes it when the window is made on
    // another one. So the layout is set once more here, after that, with the sizes this monitor needs.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange(scale);
        Rectangle a = Screen.FromPoint(Location).WorkingArea;
        Location = new Point(a.X + (a.Width - Width) / 2, a.Y + Math.Max(0, (a.Height - Height) / 2));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetForegroundWindow(Handle);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != 0x02E0) { base.WndProc(ref m); return; }
        // Dragged to a monitor with another scale: Windows names the new scale and place.
        float to = ((int)m.WParam.ToInt64() & 0xFFFF) / 96f;
        var at = new Point(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4));
        base.WndProc(ref m);        // WinForms resizes the fonts its own way first
        Arrange(to);
        Location = at;
        Fit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); foreach (Font f in fonts) f.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- the model list ----

    // Does the work away from the window, and hands its result to "then" in the window, unless that was closed.
    void Later<T>(Func<T> work, Action<T> then)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            T result;
            try { result = work(); } catch (Exception) { result = default(T); }
            ui.Post(x => { if (!IsDisposed) then(result); }, null);
        });
    }

    static void Items(ComboBox box, string[] values)
    {
        if (box.Items.Cast<string>().SequenceEqual(values)) return;
        string text = box.Text;
        box.Items.Clear();
        box.Items.AddRange(values);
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
        model.Items.AddRange(picks.ToArray());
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
        lazy.Checked = o.Lazy;
        other.Text = o.Other;
        share.Checked = shared;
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
        o.Lazy = lazy.Checked;
        return o;
    }

    static bool Same(string a, string b)
    {
        return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    void Browse()
    {
        using (var d = new FolderBrowserDialog { Description = Lang.T("The folder that holds the model file, or will hold it.") })
        {
            if (Directory.Exists(folder.Text.Trim())) d.SelectedPath = folder.Text.Trim();
            if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
        }
    }

    void Copy()
    {
        using (var d = new FolderBrowserDialog { Description = Lang.T("A folder where BasaltTray already runs. Its settings are put into this window."), ShowNewFolderButton = false })
            if (d.ShowDialog(this) == DialogResult.OK) Take(d.SelectedPath);
    }

    // Shows another folder's settings here. They are saved with OK, like what is typed.
    void Take(string from)
    {
        string args = Path.Combine(from, "basalt-args.txt"), theirKey = Path.Combine(from, "api-key.txt");
        if (Same(Path.GetFullPath(from), Path.GetFullPath(root))) { Say(Lang.T("That is this folder.")); return; }
        if (!File.Exists(Path.Combine(from, "settings.json")) && !File.Exists(args)) { Say(Lang.T("There are no Basalt settings in {0}.", from)); return; }
        copied = Settings.Peek(from);
        try { if (key.Text.Trim().Length == 0 && File.Exists(theirKey)) key.Text = Server.KeyIn(theirKey); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say(e.Message); }
        // Its model is used where it is, unless this folder has the file itself.
        bool theirs = File.Exists(Path.Combine(copied.Models, copied.ModelFile)) && !File.Exists(Path.Combine(root, "models", copied.ModelFile));
        Fill(copied, File.Exists(args) ? Options.Parse(File.ReadAllText(args)) : Typed(), theirs ? copied.Models : Path.Combine(root, "models"), copied.Share);
    }

    void Say(string text) { MessageBox.Show(this, text, "Basalt", MessageBoxButtons.OK, MessageBoxIcon.Information); }

    // Null when everything typed can be used, else what is wrong and where.
    string Wrong(out Control where)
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
        if (share.Checked && key.Text.Trim().Any(c => c <= ' ' || c > '~')) return Lang.T("The API key has plain letters, digits and signs only, without spaces.");
        return null;
    }

    void Accept()
    {
        Control where;
        string wrong = Wrong(out where);
        if (wrong == null && busy()) wrong = Lang.T("Basalt is downloading or installing right now. Press OK again when that is done.");
        if (wrong != null)
        {
            MessageBox.Show(this, wrong, "Basalt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            where.Focus();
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
        settings.ModelFolder = f.Length == 0 || Same(f, Path.Combine(root, "models")) ? "" : f;
        settings.ModelRepo = chosen.Repo;
        settings.ModelFile = chosen.File;
        settings.Share = share.Checked;
        settings.Language = Settings.Languages[Math.Max(0, language.SelectedIndex)];
        settings.Theme = Settings.Themes[Math.Max(0, theme.SelectedIndex)];
        settings.Save();
        server.SaveArgs(Typed().ToString());
        if (share.Checked && !(unreadKey && key.Text.Trim().Length == 0)) server.SetKey(key.Text.Trim());
    }
}
