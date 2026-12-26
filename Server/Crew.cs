using System;
using System.Collections.Concurrent;
using System.Threading;

// The servers window's own few threads. A server that is slow to answer, or does not answer at all, keeps one of these waiting,
// and not one of the shared ones that the tray's and the overlay's own looks run on.
sealed class Crew
{
    readonly int most;
    readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
    volatile bool over;
    int threads, open;      // open: the jobs that were given and are not done yet

    public Crew(int most) { this.most = most; }

    // Called on the window's thread.
    public void Do(Action job)
    {
        if (over) return;
        int now = Interlocked.Increment(ref open);
        work.Add(job);
        if (threads >= most || threads >= now) return;
        threads++;
        new Thread(Run) { IsBackground = true, Name = "Basalt servers" }.Start();
    }

    void Run()
    {
        foreach (Action job in work.GetConsumingEnumerable())
        {
            try { if (!over) job(); }
            catch (Exception) { }       // a job ends its own errors. Should one not, this thread goes on, and the tray with it
            Interlocked.Decrement(ref open);
        }
    }

    // The window closes: what still waits is not done, and the threads end.
    public void End() { over = true; work.CompleteAdding(); }
}
