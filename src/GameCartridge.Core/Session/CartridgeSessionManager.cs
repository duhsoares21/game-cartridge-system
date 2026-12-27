using GameCartridge.Core.Devices;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Virtual;

namespace GameCartridge.Core.Session;

/// <summary>
/// Owns the cartridge sessions of every eligible drive. Device events (from any thread) are
/// processed one at a time on an internal queue; media I/O runs off that queue so a removal can
/// cancel a read in progress. Notifications are posted through <see cref="IUiDispatcher"/>.
/// </summary>
public sealed class CartridgeSessionManager : IDisposable
{
    private const string Category = "Session";

    /// <summary>Bounded wait for a freshly inserted disk to become readable.</summary>
    private static readonly TimeSpan[] ReadyDelays = [TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1000)];

    private readonly IDeviceMonitor _monitor;
    private readonly IDriveInventory _inventory;
    private readonly ICartridgeReader _reader;
    private readonly ICartridgeLibrary _library;
    private readonly IFileSystem _fileSystem;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<IReadOnlyCollection<string>> _eligibleDrives;
    private readonly ILog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<string, string> _resolveRoot;
    private readonly Func<string, string> _unpackVirtualCart;
    private readonly SerialQueue _queue;

    // Owned by the queue.
    private readonly Dictionary<string, DriveSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _reads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _loadedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _duplicateArrivalWindow;
    private long _sequence;
    private int _pendingWork;

    private volatile IReadOnlyList<DriveSlot> _snapshot = [];
    private bool _started;
    private bool _disposed;

    public CartridgeSessionManager(
        IDeviceMonitor monitor,
        IDriveInventory inventory,
        ICartridgeReader reader,
        ICartridgeLibrary library,
        IFileSystem fileSystem,
        IUiDispatcher dispatcher,
        Func<IReadOnlyCollection<string>> eligibleDrives,
        ILog log,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<string, string>? resolveRoot = null,
        TimeSpan? duplicateArrivalWindow = null,
        Func<string, string>? unpackVirtualCart = null)
    {
        _unpackVirtualCart = unpackVirtualCart ?? (_ => throw new NotSupportedException("Virtual carts are not available."));
        _resolveRoot = resolveRoot ?? DriveName.ToRootPath;
        _duplicateArrivalWindow = duplicateArrivalWindow ?? TimeSpan.FromSeconds(6);
        _monitor = monitor;
        _inventory = inventory;
        _reader = reader;
        _library = library;
        _fileSystem = fileSystem;
        _dispatcher = dispatcher;
        _eligibleDrives = eligibleDrives;
        _log = log;
        _delay = delay ?? Task.Delay;
        _queue = new SerialQueue(ex => _log.Error(Category, "Unhandled error in session queue", ex));
    }

    /// <summary>All slots that are not empty, ordered by drive letter. Raised on the UI dispatcher.</summary>
    public event EventHandler<IReadOnlyList<DriveSlot>>? SlotsChanged;

    /// <summary>A valid cartridge was newly inserted (not a duplicate notification).</summary>
    public event EventHandler<DriveSlot>? CartridgeInserted;

    /// <summary>A loaded cartridge left its drive. The argument is the slot as it was before removal.</summary>
    public event EventHandler<DriveSlot>? CartridgeRemoved;

    /// <summary>Thread-safe snapshot of the non-empty slots.</summary>
    public IReadOnlyList<DriveSlot> Slots => _snapshot;

    public void Start()
    {
        if (_started)
            return;

        _started = true;
        _monitor.DeviceArrived += OnDeviceArrived;
        _monitor.DeviceRemoved += OnDeviceRemoved;
        _monitor.Start();

        // One-time scan so that an already inserted cartridge is found. This is not polling.
        Reconcile(DeviceEventSource.StartupScan);
    }

    /// <summary>"Read Cartridge": re-checks every eligible drive once.</summary>
    public void RequestScan() => Reconcile(DeviceEventSource.Manual);

    /// <summary>Opens a <c>.vcart</c> file as if it were inserted. It replaces the virtual cart that was open.</summary>
    public void OpenVirtualCart(string path) => _queue.Enqueue(() => HandleVirtualCart(path));

    public void EjectVirtualCart() => _queue.Enqueue(() => ApplyRemoval(DriveSlot.VirtualSlot, DeviceEventSource.Manual));

    /// <summary>Completes when every queued event and media operation has finished. For tests.</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            await _queue.FlushAsync();
            if (Volatile.Read(ref _pendingWork) == 0)
            {
                await _queue.FlushAsync();
                if (Volatile.Read(ref _pendingWork) == 0)
                    return;
            }

            await Task.Delay(10);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _monitor.DeviceArrived -= OnDeviceArrived;
        _monitor.DeviceRemoved -= OnDeviceRemoved;
        _monitor.Stop();

        _queue.Enqueue(() =>
        {
            foreach (var cts in _reads.Values)
                cts.Cancel();
        });
        _queue.Dispose();
    }

    // ---- event entry points (any thread) -----------------------------------------------------

    private void OnDeviceArrived(object? sender, DeviceArrivalEventArgs e) =>
        _queue.Enqueue(() => HandleArrival(e.Drive, e.Source));

    private void OnDeviceRemoved(object? sender, DeviceRemovalEventArgs e) =>
        _queue.Enqueue(() => HandleRemovalNotification(e.Drive, e.Source));

    private void Reconcile(DeviceEventSource source)
    {
        foreach (var drive in _eligibleDrives())
        {
            RunBackground(() =>
            {
                var present = _inventory.GetDrives().Contains(drive, StringComparer.OrdinalIgnoreCase) && _inventory.IsReady(drive);
                _queue.Enqueue(() =>
                {
                    if (present)
                        HandleArrival(drive, source);
                    else if (GetSlot(drive).State != CartridgeState.NoCartridge)
                        ApplyRemoval(drive, source);
                });
                return Task.CompletedTask;
            });
        }
    }

    // ---- queue handlers ----------------------------------------------------------------------

    private void HandleArrival(string drive, DeviceEventSource source)
    {
        if (!IsEligible(drive))
        {
            _log.Trace(Category, "Arrival ignored: drive not configured", ("drive", drive), ("source", source));
            return;
        }

        var slot = GetSlot(drive);

        if (slot.IsBusy)
        {
            _log.Trace(Category, "Duplicate arrival ignored", ("drive", drive), ("source", source), ("state", slot.State));
            return;
        }

        if (slot.State == CartridgeState.Loaded)
        {
            // Mounting a disk produces a burst of notifications (volume broadcast + shell, often twice).
            // Right after loading, they are echoes of the same insertion: ignore them without touching the disk.
            if (_loadedAt.TryGetValue(drive, out var loadedAt) && Environment.TickCount64 - loadedAt < _duplicateArrivalWindow.TotalMilliseconds)
            {
                _log.Trace(Category, "Duplicate arrival right after loading ignored", ("drive", drive), ("source", source));
                return;
            }

            // Already presenting a cartridge: verify quietly (duplicate notification, or a disk
            // swapped without a removal event). No sound, no "reading" screen, unless it changed.
            _log.Debug(Category, "Arrival for loaded drive; re-checking quietly", ("drive", drive), ("source", source));
            StartRead(drive, slot.InsertionId, quiet: true, waitForReady: false);
            return;
        }

        var insertion = Guid.NewGuid();
        _log.Info(Category, "Media inserted", ("drive", drive), ("source", source), ("insertion", insertion));

        if (!Transition(slot, CartridgeState.Detecting, s => s with
            {
                InsertionId = insertion,
                Sequence = ++_sequence,
                Cartridge = null,
                Failure = null,
                Step = LoadingStep.Detecting,
                Progress = 0
            }))
            return;

        var waitForReady = source is DeviceEventSource.DeviceBroadcast or DeviceEventSource.ShellNotification;
        StartRead(drive, insertion, quiet: false, waitForReady);
    }

    private void HandleVirtualCart(string path)
    {
        const string name = DriveSlot.VirtualSlot;
        CancelRead(name);

        // The previous virtual cart leaves silently: the user is changing carts, not removing one.
        if (GetSlot(name).State != CartridgeState.NoCartridge)
        {
            Transition(GetSlot(name), CartridgeState.Removing, s => s, publish: false);
            Transition(GetSlot(name), CartridgeState.NoCartridge, _ => DriveSlot.Empty(name), publish: false);
        }

        var insertion = Guid.NewGuid();
        _log.Info(Category, "Virtual cart opened", ("file", path), ("insertion", insertion));
        if (Transition(GetSlot(name), CartridgeState.Detecting, s => s with
            {
                InsertionId = insertion,
                Sequence = ++_sequence,
                Step = LoadingStep.Detecting,
                VirtualPath = path
            }))
            StartRead(name, insertion, quiet: false, waitForReady: false);
    }

    private void HandleRemovalNotification(string drive, DeviceEventSource source)
    {
        if (!IsEligible(drive))
            return;

        var slot = GetSlot(drive);
        if (slot.State == CartridgeState.NoCartridge)
            return;

        if (slot.IsBusy)
        {
            // Removal during a read: no need to verify, the read is cancelled either way.
            ApplyRemoval(drive, source);
            return;
        }

        // Shell notifications can arrive late and out of order. Confirm the media is really gone.
        var insertion = slot.InsertionId;
        RunBackground(() =>
        {
            var stillPresent = IsMediaPresent(drive);
            _queue.Enqueue(() =>
            {
                var current = GetSlot(drive);
                if (current.InsertionId != insertion || current.State == CartridgeState.NoCartridge)
                    return;

                if (stillPresent)
                {
                    _log.Debug(Category, "Removal ignored: media still present", ("drive", drive), ("source", source));
                    return;
                }

                ApplyRemoval(drive, source);
            });
            return Task.CompletedTask;
        });
    }

    private void ApplyRemoval(string drive, DeviceEventSource source)
    {
        var slot = GetSlot(drive);
        if (slot.State == CartridgeState.NoCartridge)
            return;

        _loadedAt.Remove(drive);
        CancelRead(drive);
        _log.Info(Category, "Media removed", ("drive", drive), ("source", source), ("cartridgeId", slot.Cartridge?.CartridgeId));

        Transition(slot, CartridgeState.Removing, s => s, publish: false);
        Transition(GetSlot(drive), CartridgeState.NoCartridge, _ => DriveSlot.Empty(drive));

        if (slot.IsLoaded)
            Notify(() => CartridgeRemoved?.Invoke(this, slot));
    }

    // ---- media I/O ---------------------------------------------------------------------------

    private void StartRead(string drive, Guid insertion, bool quiet, bool waitForReady)
    {
        CancelRead(drive);
        var cts = new CancellationTokenSource();
        _reads[drive] = cts;
        var token = cts.Token;
        var virtualPath = GetSlot(drive).VirtualPath;

        // Only the latest read of a drive may change its slot; older completions are dropped.
        void Post(Action action) => _queue.Enqueue(() =>
        {
            if (_reads.TryGetValue(drive, out var current) && current == cts)
                action();
        });

        RunBackground(async () =>
        {
            string root;
            try
            {
                root = virtualPath is null ? _resolveRoot(drive) : _unpackVirtualCart(virtualPath);
            }
            catch (Exception ex) when (virtualPath is not null && VirtualCartCatalog.IsFileProblem(ex))
            {
                var code = ex switch
                {
                    InvalidDataException => CartridgeErrorCode.NotACartridge,
                    NotSupportedException => CartridgeErrorCode.UnsupportedVersion,
                    _ => CartridgeErrorCode.ReadError
                };
                Post(() => CompleteFailure(drive, insertion, quiet, CartridgeReadResult.Failed(virtualPath, CartridgeIssue.Error(code, ex.Message))));
                return;
            }

            if (waitForReady && !await WaitUntilReadyAsync(drive, token))
            {
                Post(() => CompleteFailure(drive, insertion, quiet,
                    CartridgeReadResult.Failed(root, CartridgeIssue.Error(CartridgeErrorCode.DeviceUnavailable, $"{drive} is not ready."))));
                return;
            }

            var progress = new InlineProgress<ReadStage>(stage => Post(() => UpdateLoading(drive, insertion, quiet, stage)));
            var result = await _reader.ReadAsync(root, token, progress) with { VirtualPath = virtualPath };

            if (!result.IsLoaded)
            {
                Post(() => CompleteFailure(drive, insertion, quiet, result));
                return;
            }

            Post(() => UpdateLoading(drive, insertion, quiet, null));

            CachedCartridge cached;
            try
            {
                var importProgress = new InlineProgress<double>(p => Post(() => UpdateProgress(drive, insertion, quiet, p)));
                cached = await _library.ImportAsync(result, importProgress, token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                var code = ex switch
                {
                    OperationCanceledException => CartridgeErrorCode.Cancelled,
                    _ when CartridgeReader.IsMediaGone(ex) => CartridgeErrorCode.DeviceUnavailable,
                    _ => CartridgeErrorCode.ReadError
                };
                _log.Warn(Category, "Could not load cartridge assets", ("drive", drive), ("code", code), ("error", ex.Message));
                Post(() => CompleteFailure(drive, insertion, quiet,
                    CartridgeReadResult.Failed(root, CartridgeIssue.Error(code, ex.Message))));
                return;
            }

            Post(() => CompleteSuccess(drive, insertion, quiet, cached));
        });
    }

    private async Task<bool> WaitUntilReadyAsync(string drive, CancellationToken token)
    {
        if (_inventory.IsReady(drive))
            return true;

        foreach (var delay in ReadyDelays)
        {
            await _delay(delay, token);
            if (_inventory.IsReady(drive))
                return true;
        }

        return false;
    }

    private bool IsMediaPresent(string drive)
    {
        try
        {
            return _inventory.IsReady(drive) && _fileSystem.FileExists(CartridgeLayout.GetMetadataPath(_resolveRoot(drive)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ---- read completion (queue) -------------------------------------------------------------

    private void UpdateLoading(string drive, Guid insertion, bool quiet, ReadStage? stage)
    {
        var slot = GetSlot(drive);
        if (quiet || slot.InsertionId != insertion || !slot.IsBusy)
            return;

        switch (stage)
        {
            case ReadStage.ReadingMetadata:
                if (slot.State == CartridgeState.Detecting)
                    Transition(slot, CartridgeState.Reading, s => s with { Step = LoadingStep.ReadingMetadata, Progress = 0.1 });
                break;
            case ReadStage.Validating:
                if (slot.State == CartridgeState.Reading)
                    Transition(slot, CartridgeState.Validating, s => s with { Step = LoadingStep.Validating, Progress = 0.25 });
                break;
            case null:
                Replace(slot with { Step = LoadingStep.LoadingAssets, Progress = 0.35 });
                break;
        }
    }

    private void UpdateProgress(string drive, Guid insertion, bool quiet, double progress)
    {
        var slot = GetSlot(drive);
        if (quiet || slot.InsertionId != insertion || !slot.IsBusy)
            return;

        Replace(slot with { Progress = 0.35 + 0.65 * Math.Clamp(progress, 0, 1) });
    }

    private void CompleteSuccess(string drive, Guid insertion, bool quiet, CachedCartridge cached)
    {
        _reads.Remove(drive);
        var slot = GetSlot(drive);
        if (slot.InsertionId != insertion)
            return; // Stale: the disk was removed or replaced meanwhile.

        if (quiet)
        {
            if (slot.State != CartridgeState.Loaded)
                return;

            if (string.Equals(slot.Cartridge?.CartridgeId, cached.CartridgeId, StringComparison.OrdinalIgnoreCase))
            {
                // Same cartridge: only notify the UI if its files actually changed.
                if (slot.Cartridge?.ContentVersion != cached.ContentVersion)
                    Replace(slot with { Cartridge = cached });
                return;
            }

            // A different cartridge is now in the drive: the old one was removed without notice.
            _log.Info(Category, "Different cartridge detected in loaded drive", ("drive", drive),
                ("old", slot.Cartridge?.CartridgeId), ("new", cached.CartridgeId));
            Notify(() => CartridgeRemoved?.Invoke(this, slot));
            slot = slot with { InsertionId = Guid.NewGuid(), Sequence = ++_sequence };
            Transition(slot, CartridgeState.Detecting, s => s, publish: false);
            Transition(GetSlot(drive), CartridgeState.Reading, s => s, publish: false);
            Transition(GetSlot(drive), CartridgeState.Validating, s => s, publish: false);
        }
        else if (slot.State == CartridgeState.Reading)
        {
            Transition(slot, CartridgeState.Validating, s => s, publish: false);
        }

        var loadedSlot = GetSlot(drive);
        if (!Transition(loadedSlot, CartridgeState.Loaded, s => s with { Cartridge = cached, Failure = null, Step = LoadingStep.None, Progress = 1 }))
            return;

        var loaded = GetSlot(drive);
        _loadedAt[drive] = Environment.TickCount64;
        _log.Info(Category, "Cartridge loaded", ("drive", drive), ("cartridgeId", cached.CartridgeId), ("game", cached.Cartridge.Game.Name));
        Notify(() => CartridgeInserted?.Invoke(this, loaded));
    }

    private void CompleteFailure(string drive, Guid insertion, bool quiet, CartridgeReadResult result)
    {
        _reads.Remove(drive);
        var slot = GetSlot(drive);
        if (slot.InsertionId != insertion || slot.State == CartridgeState.NoCartridge)
            return;

        var gone = result.ErrorCode is CartridgeErrorCode.DeviceUnavailable or CartridgeErrorCode.Cancelled;

        if (quiet)
        {
            // The loaded disk is no longer readable as the same cartridge.
            if (gone)
            {
                ApplyRemoval(drive, DeviceEventSource.DeviceBroadcast);
                return;
            }

            Notify(() => CartridgeRemoved?.Invoke(this, slot));
            slot = slot with { Sequence = ++_sequence };
            Transition(slot, CartridgeState.Detecting, s => s, publish: false);
            slot = GetSlot(drive);
        }

        if (gone)
        {
            _log.Debug(Category, "No readable media", ("drive", drive), ("code", result.ErrorCode));
            Transition(slot, CartridgeState.NoCartridge, _ => DriveSlot.Empty(drive));
            return;
        }

        _log.Info(Category, "Cartridge rejected", ("drive", drive), ("code", result.ErrorCode), ("detail", string.Join(" | ", result.Errors)));
        Transition(slot, CartridgeState.Error, s => s with { Cartridge = null, Failure = result, Step = LoadingStep.None, Progress = 0 });
    }

    // ---- state helpers (queue) ---------------------------------------------------------------

    private bool IsEligible(string drive) =>
        _eligibleDrives().Contains(drive, StringComparer.OrdinalIgnoreCase);

    private DriveSlot GetSlot(string drive) =>
        _slots.TryGetValue(drive, out var slot) ? slot : DriveSlot.Empty(drive);

    private bool Transition(DriveSlot slot, CartridgeState target, Func<DriveSlot, DriveSlot> update, bool publish = true)
    {
        if (!CartridgeStateMachine.CanTransition(slot.State, target))
        {
            _log.Warn(Category, "Illegal transition rejected", ("drive", slot.Drive), ("from", slot.State), ("to", target));
            return false;
        }

        _log.Trace(Category, "Transition", ("drive", slot.Drive), ("from", slot.State), ("to", target));
        Replace(update(slot) with { State = target }, publish);
        return true;
    }

    private void Replace(DriveSlot slot, bool publish = true)
    {
        if (slot.State == CartridgeState.NoCartridge)
            _slots.Remove(slot.Drive);
        else
            _slots[slot.Drive] = slot;

        if (!publish)
            return;

        var snapshot = _slots.Values.OrderBy(s => s.Drive, StringComparer.OrdinalIgnoreCase).ToList();
        _snapshot = snapshot;
        Notify(() => SlotsChanged?.Invoke(this, snapshot));
    }

    private void CancelRead(string drive)
    {
        if (_reads.Remove(drive, out var cts))
            cts.Cancel();
    }

    private void Notify(Action action) => _dispatcher.Post(action);

    private void RunBackground(Func<Task> work)
    {
        Interlocked.Increment(ref _pendingWork);
        Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _log.Error(Category, "Background media operation failed", ex);
            }
            finally
            {
                Interlocked.Decrement(ref _pendingWork);
            }
        });
    }

    /// <summary>IProgress that invokes synchronously (Progress&lt;T&gt; would capture a sync context).</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
