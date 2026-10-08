using GameCartridge.Core.Model;

namespace GameCartridge.Core.Launching;

/// <summary>Normalized launch errors. The UI never shows raw provider exceptions.</summary>
public enum LaunchErrorCode
{
    None = 0,
    ProviderNotInstalled,
    GameNotFound,
    InvalidIdentifier,
    LaunchDenied,
    LaunchFailed,
    Cancelled,
    Unknown
}

public sealed record LaunchResult(bool Success, LaunchErrorCode ErrorCode, string? Message)
{
    public static LaunchResult Ok() => new(true, LaunchErrorCode.None, null);

    public static LaunchResult Fail(LaunchErrorCode code, string message) => new(false, code, message);
}

public enum GameAvailability
{
    /// <summary>The store/launcher itself is not installed on this PC.</summary>
    ProviderMissing,

    /// <summary>The store is installed but the game is not.</summary>
    NotInstalled,

    Installed,

    /// <summary>The provider cannot tell; launching is still attempted.</summary>
    Unknown
}

/// <summary>Launches games from one distribution platform.</summary>
public interface IGameLauncher
{
    /// <summary>The <see cref="GameOrigin.Type"/> handled, e.g. <c>steam</c>.</summary>
    string OriginType { get; }

    GameAvailability CheckAvailability(GameOrigin origin);

    bool CanLaunch(GameOrigin origin) =>
        CheckAvailability(origin) is GameAvailability.Installed or GameAvailability.Unknown;

    Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken);
}

/// <summary>
/// Optional capability: observe when a launched game actually starts and exits.
/// Without it, "running" only means the launch request was accepted.
/// </summary>
public interface IGameRunTracker
{
    /// <summary>Completes with true once the game is seen running, false if not seen within <paramref name="timeout"/>.</summary>
    Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Completes when the game is no longer running.</summary>
    Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken);
}

public interface IGameLauncherRegistry
{
    IGameLauncher? Resolve(GameOrigin origin);

    IReadOnlyList<IGameLauncher> Launchers { get; }
}

public sealed class GameLauncherRegistry(IEnumerable<IGameLauncher> launchers) : IGameLauncherRegistry
{
    public IReadOnlyList<IGameLauncher> Launchers { get; } = launchers.ToList();

    public IGameLauncher? Resolve(GameOrigin origin) =>
        Launchers.FirstOrDefault(l => string.Equals(l.OriginType, origin.Type, StringComparison.OrdinalIgnoreCase));
}
