namespace GameCartridge.Windows.Shell;

/// <summary>
/// Ensures one launcher per user session. A second start signals the first one to come forward
/// and exits. The signal is a named event waited on by the thread pool — no polling.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\GameCartridgeSystem.Launcher";
    private const string EventName = @"Local\GameCartridgeSystem.Launcher.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activate;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle? activate, bool isFirst)
    {
        _mutex = mutex;
        _activate = activate;
        IsFirstInstance = isFirst;
    }

    public bool IsFirstInstance { get; }

    public static SingleInstance Acquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            if (EventWaitHandle.TryOpenExisting(EventName, out var existing))
            {
                existing.Set();
                existing.Dispose();
            }

            return new SingleInstance(mutex, null, isFirst: false);
        }

        return new SingleInstance(mutex, new EventWaitHandle(false, EventResetMode.AutoReset, EventName), isFirst: true);
    }

    /// <summary>Invokes <paramref name="onActivate"/> (on a pool thread) whenever another instance starts.</summary>
    public void ListenForActivation(Action onActivate)
    {
        if (_activate is null)
            return;

        _registration = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _activate?.Dispose();
        if (IsFirstInstance)
            _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
