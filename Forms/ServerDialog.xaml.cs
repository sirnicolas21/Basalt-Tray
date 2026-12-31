using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

// Asks for a server's name, address and key.
sealed partial class ServerDialog : Ui.Pane
{
    public Settings.Remote Result;      // null: it was cancelled

    readonly Settings settings;
    readonly Settings.Remote old;
    readonly string here;           // where this PC's own Basalt answers: that one is not added as a server
    readonly SynchronizationContext ui;
    bool testing, gone;

    public ServerDialog(Settings settings, Settings.Remote old, string called, string at, string here)
    {
        InitializeComponent();
        ui = new DispatcherSynchronizationContext(Dispatcher);
        this.settings = settings;
        this.old = old;
        this.here = here;
        Title = old == null ? Lang.T("Add a server") : Lang.T("Edit the server");
        address.Text = at.StartsWith("http://") && at.EndsWith(":11434") ? at.Substring(7, at.Length - 13) : at.StartsWith("http://") ? at.Substring(7) : at;
        name.Text = called;
        key.Text = old == null ? "" : old.Key;
        note.Text = Lang.T("The other PC must let other devices connect: that is the box under Network in its own Settings. Over plain http the key travels "
            + "unprotected, which is fine on your own network. Across the internet use https or a VPN.");

        show.Click += (s, e) => key.Shown = show.IsChecked == true;
        test.Click += (s, e) => Test();
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Loaded += (s, e) => { if (at.Length == 0) address.Focus(); else key.Enter(); };
        Closed += (s, e) => gone = true;
    }

    void Say(string words, bool bad) { Ui.Tone.Say(result, words, bad); }

    // The address as it is kept, or null after saying what is wrong with it.
    string Typed()
    {
        string a = Settings.Address(address.Text), wrong = null;
        // Following this PC under another name would stop its Basalt, and then ask it.
        // (A port of this PC's own that someone wrote into basalt-args.txt may be no port at all: then there is none to compare.)
        Uri to, own;
        if (a == null) wrong = Lang.T("Give the address like 192.168.1.20 or pc-name:11434.");
        else if (settings.Servers.Any(r => r.Address == a && (old == null || r.Address != old.Address))) wrong = Lang.T("That server is on the list already.");
        else if (Uri.TryCreate(a, UriKind.Absolute, out to) && Uri.TryCreate(here, UriKind.Absolute, out own) && to.Port == own.Port && Discover.Own(to.Host)) wrong = Lang.T("That is this PC's own Basalt, which the list has as This PC.");
        if (wrong == null) return a;
        Say(wrong, true);
        address.Focus();
        return null;
    }

    void Accept()
    {
        string a = Typed();
        if (a == null) return;
        string called = name.Text.Trim(), k = key.Text.Trim();
        if (called.Length > 60) called = called.Substring(0, 60);
        // A key that only another Windows account can read stays in the file as it is, until one is typed in its place.
        string kept = old != null && old.Address == a && k.Length == 0 ? old.Kept : null;
        Result = new Settings.Remote(called.Length > 0 ? called : new Uri(a).Host, a, k, kept);
        Close();
    }

    void Test()
    {
        string a = Typed(), k = key.Text.Trim();
        if (a == null || testing) return;
        testing = true;
        test.IsEnabled = false;
        Say(Lang.T("Asking {0}", a), false);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Probe r = Probe.Safe(a, k, true, false);
            // Something that is no Basalt answers there: a speech server can be on the list too, for voice. It is asked without the key.
            bool speech = r.Look.Health == null && !r.Look.Silent && !r.Look.Starting && !r.Look.Refused && !r.Look.Unsafe && Speech.Cannot(a, "") == null;
            ui.Post(x => Tested(r, speech), null);
        });
    }

    // What the test brought, on the dialog's own thread.
    void Tested(Probe r, bool speech)
    {
        if (gone) return;
        testing = false;
        test.IsEnabled = true;
        Dictionary<string, object> h = r.Look.Health;
        // Its own words for turning the address away are shown as it sent them, cut to what fits here.
        string said = r.Look.Said == null ? "" : " " + (r.Look.Said.Length > 150 ? r.Look.Said.Substring(0, 150) + "…" : r.Look.Said);
        if (h == null && speech) { Say(Lang.T("A speech server answers there. It can be given the tag for voice."), false); return; }
        if (h == null) { Say(r.Look.Why + "." + said, true); return; }
        string model = Probe.Word(h, "model");
        string runs = model.Length > 0 ? Lang.T("Basalt answers in {0} ms, with {1}.", r.Look.Ms, model) : Lang.T("Basalt answers in {0} ms.", r.Look.Ms);
        if (r.NoKey) Say(runs + " " + Lang.T("It asks for an API key") + ".", true);
        else if (r.BadKey) Say(runs + " " + Lang.T("The API key is not accepted") + ".", true);
        else if (r.Figures == null) Say(runs + " " + Lang.T("Its figures did not come, so the key was not tried."), true);
        else Say(runs + " " + (Probe.Flag(h, "api_key") ? Lang.T("The API key is accepted.") : Lang.T("It asks for no API key.")), false);
    }
}
