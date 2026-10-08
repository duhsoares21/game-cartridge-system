using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Session;

namespace GameCartridge.Core.Launching;

public enum LaunchState
{
    Idle,

    /// <summary>Launch screen shown; the request has not been sent yet and can be cancelled.</summary>
    Countdown,

    /// <summary>The request is being handed to the store.</summary>
    Dispatching,

    /// <summary>The store accepted the request (and, when trackable, the game is running).</summary>
    Running
}

public sealed record LaunchSnapshot(
    LaunchState State,
    CachedCartridge? Cartridge,
    GameOrigin? Origin,
    TimeSpan Countdown)
{
    public static LaunchSnapshot Idle { get; } = new(LaunchState.Idle, null, null, TimeSpan.Zero);

    public bool CanCancel => State == LaunchState.Countdown;
}

/// <summary>
/// One game launch at a time:
/// <c>Idle → Countdown → Dispatching → Running → Idle</c>.
/// Cancel only works during the countdown; once the store has the request the game is not stopped.
/// </summary>
public sealed class LaunchSession(
    IGameLauncherRegistry registry,
    ICartridgeLibrary library,
    IUiDispatcher dispatcher,
    ILog log,
    Func<TimeSpan> countdown,
    Func<TimeSpan> startTimeout,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private const string Category = "Launch";

    /// <summary>When the store gives no way to observe the game, "Running" is shown this long.</summary>
    internal static readonly TimeSpan UntrackedRunningTime = TimeSpan.FromSeconds(8);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly object _gate = new();
    private CancellationTokenSource? _countdown;
    private LaunchSnapshot _current = LaunchSnapshot.Idle;

    /// <summary>Raised on the UI dispatcher.</summary>
    public event EventHandler<LaunchSnapshot>? StateChanged;

    /// <summary>Raised on the UI dispatcher when a launch request fails.</summary>
    public event EventHandler<LaunchResult>? LaunchFailed;

    public LaunchSnapshot Current
    {
        get { lock (_gate) return _current; }
    }

    public bool IsActive => Current.State != LaunchState.Idle;

    /// <summary>Starts the launch flow. Returns once the game is accepted, cancelled or failed (not when it exits).</summary>
    public async Task<LaunchResult> StartAsync(CachedCartridge cartridge, GameOrigin origin)
    {
        var launcher = registry.Resolve(origin);
        if (launcher is null)
            return Fail(LaunchResult.Fail(LaunchErrorCode.ProviderNotInstalled, $"{Platforms.DisplayName(origin.Type)} is not supported yet."));

        CancellationTokenSource cts;
        var wait = countdown();
        lock (_gate)
        {
            if (_current.State != LaunchState.Idle)
                return LaunchResult.Fail(LaunchErrorCode.LaunchDenied, "A game is already being launched.");

            cts = _countdown = new CancellationTokenSource();
        }

        log.Info(Category, "Launch requested", ("cartridgeId", cartridge.CartridgeId), ("origin", origin.Type), ("id", origin.Id));
        Set(new LaunchSnapshot(LaunchState.Countdown, cartridge, origin, wait));

        try
        {
            if (wait > TimeSpan.Zero)
                await _delay(wait, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            log.Info(Category, "Launch cancelled during countdown", ("cartridgeId", cartridge.CartridgeId));
            Set(LaunchSnapshot.Idle);
            return LaunchResult.Fail(LaunchErrorCode.Cancelled, "The launch was cancelled.");
        }

        lock (_gate)
        {
            if (cts.IsCancellationRequested)
                return LaunchResult.Fail(LaunchErrorCode.Cancelled, "The launch was cancelled.");

            _countdown = null;
        }

        Set(new LaunchSnapshot(LaunchState.Dispatching, cartridge, origin, wait));

        LaunchResult result;
        try
        {
            result = await launcher.LaunchAsync(origin, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Error(Category, "Launcher threw", ex, ("origin", origin.Type));
            result = LaunchResult.Fail(LaunchErrorCode.Unknown, "The game could not be started.");
        }

        if (!result.Success)
        {
            Set(LaunchSnapshot.Idle);
            return Fail(result);
        }

        library.RecordPlay(cartridge.CartridgeId);
        Set(new LaunchSnapshot(LaunchState.Running, cartridge, origin, wait));
        _ = TrackAsync(launcher, origin);
        return result;
    }

    /// <summary>Cancels a launch that is still in its countdown. Returns false once the game was requested.</summary>
    public bool Cancel()
    {
        lock (_gate)
        {
            if (_current.State != LaunchState.Countdown || _countdown is null)
                return false;

            _countdown.Cancel();
            return true;
        }
    }

    private async Task TrackAsync(IGameLauncher launcher, GameOrigin origin)
    {
        try
        {
            if (launcher is IGameRunTracker tracker)
            {
                var started = await tracker.WaitForStartAsync(origin, startTimeout(), CancellationToken.None).ConfigureAwait(false);
                if (started)
                {
                    log.Info(Category, "Game is running", ("origin", origin.Type), ("id", origin.Id));
                    await tracker.WaitForExitAsync(origin, CancellationToken.None).ConfigureAwait(false);
                    log.Info(Category, "Game exited", ("origin", origin.Type), ("id", origin.Id));
                }
                else
                {
                    log.Warn(Category, "Game was not seen running before the timeout", ("origin", origin.Type), ("id", origin.Id));
                }
            }
            else
            {
                await _delay(UntrackedRunningTime, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            log.Error(Category, "Game tracking failed", ex, ("origin", origin.Type));
        }

        Set(LaunchSnapshot.Idle);
    }

    private LaunchResult Fail(LaunchResult result)
    {
        log.Warn(Category, "Launch failed", ("code", result.ErrorCode), ("message", result.Message));
        dispatcher.Post(() => LaunchFailed?.Invoke(this, result));
        return result;
    }

    private void Set(LaunchSnapshot snapshot)
    {
        lock (_gate)
            _current = snapshot;

        log.Debug(Category, "Launch state", ("state", snapshot.State));
        dispatcher.Post(() => StateChanged?.Invoke(this, snapshot));
    }
}
