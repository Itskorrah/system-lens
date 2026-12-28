namespace SystemLens.Windows.Tests;

/// <summary>Clears memory all the time, so that anything the code under test forgets to hold on to is gone at once and not once in a while.</summary>
internal sealed class EagerMemoryCleanup : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _stop;

    public EagerMemoryCleanup()
    {
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(5);
            }
        })
        { IsBackground = true, Name = "Eager memory clean-up" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join();
    }
}
