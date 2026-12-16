namespace Cue.Windows;

/// <summary>
/// Keeps Cue to one copy per signed-in session ("Local\\" names are per session). A second launch signals the first (which shows its window) and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private readonly RegisteredWaitHandle? _wait;

    public SingleInstance(string name, Action onSecondLaunch)
    {
        _mutex = new Mutex(initiallyOwned: true, $"Local\\{name}", out var first);
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, $"Local\\{name}-show");
        IsFirst = first;
        if (first)
            _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => onSecondLaunch(), null, Timeout.Infinite, executeOnlyOnce: false);
        else
            _signal.Set();
    }

    public bool IsFirst { get; }

    public void Dispose()
    {
        _wait?.Unregister(null);
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _signal.Dispose();
    }
}
