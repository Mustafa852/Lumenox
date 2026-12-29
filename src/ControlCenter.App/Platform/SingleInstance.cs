namespace ControlCenter.App.Platform;

/// <summary>A second launch brings the first window forward instead of starting another copy.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\Lumenox.SingleInstance";
    private const string ShowName = @"Local\Lumenox.Show";
    private Mutex? _mutex;
    private EventWaitHandle? _show;
    private RegisteredWaitHandle? _registration;

    /// <summary>Returns false when another instance runs; that instance is asked to show itself.</summary>
    public bool TryAcquire(Action show)
    {
        try
        {
            _mutex = new Mutex(initiallyOwned: false, MutexName, out var created);
            if (!created)
            {
                if (EventWaitHandle.TryOpenExisting(ShowName, out var existing))
                {
                    using (existing)
                    {
                        existing.Set();
                    }
                }

                return false;
            }

            _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            _registration = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // An elevated copy owns the name.
            return false;
        }
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _show?.Dispose();
        _mutex?.Dispose();
    }
}
