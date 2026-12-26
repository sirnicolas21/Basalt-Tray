using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;

// Shows one piece of work while the tray is not there to show it: a program with administrator rights at work, and the move to
// Program Files. It closes by itself when all went well, and stays with the reason when not.
sealed partial class WorkWindow : Ui.Pane
{
    readonly Job job;
    readonly Func<Job, string> work;
    bool done;
    int code = 1;

    // work: null when it is done, else what went wrong. log: the file for the steps, or null.
    WorkWindow(string title, string log, Func<Job, string> work)
    {
        InitializeComponent();
        Title = title;
        this.work = work;
        bar.What = Fills.Get;
        job = new Job(log);
        job.Progress = t => Later(() => now.Text = t);
        job.Share = share => Later(() => bar.Share = (float)share);
        bar.Busy = true;
        stop.Click += (s, e) => Close();
        stop.Visibility = log == null ? Visibility.Collapsed : Visibility.Visible;
        bar.Visibility = stop.Visibility;
        ContentRendered += (s, e) => { Native.SetForegroundWindow(Handle); ThreadPool.QueueUserWorkItem(_ => Work()); };
    }

    void Later(Action what) { Dispatcher.BeginInvoke(what); }

    void Work()
    {
        string wrong = null;
        int how = 0;
        try { wrong = work(job); if (wrong != null) how = 1; }
        catch (OperationCanceledException) { how = Mover.Cancelled; }
        catch (Exception e) { job.Log(e.ToString()); wrong = e.Message; how = 1; }
        Later(() =>
        {
            done = true;
            code = how;
            if (wrong == null) { Close(); return; }
            now.Text = wrong;
            bar.Visibility = Visibility.Collapsed;
            stop.Content = Lang.T("Close");
            stop.IsEnabled = true;
            stop.Visibility = Visibility.Visible;
        });
    }

    // While the work goes on, closing asks it to stop, and it closes the window when it has.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!done) { e.Cancel = true; job.Cancelled = true; stop.IsEnabled = false; }
        base.OnClosing(e);
    }

    // Shows the window until the work is over. 0: done, 1: it went wrong, Mover.Cancelled: the user stopped it.
    public static int Do(string title, string log, Func<Job, string> work)
    {
        var w = new WorkWindow(title, log, work);
        w.Wait(IntPtr.Zero);
        return w.code;
    }
}
