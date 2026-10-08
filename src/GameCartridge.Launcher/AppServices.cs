using GameCartridge.Core.Audio;
using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Session;

namespace GameCartridge.Launcher;

/// <summary>System notifications outside the window (Windows toasts).</summary>
public interface INotifier
{
    bool Show(string title, string message);
}

/// <summary>What the view models need from the main window.</summary>
public interface IWindowHost
{
    /// <summary>True when the window is visible, not minimized and focused.</summary>
    bool IsForeground { get; }

    void BringToFront();

    /// <summary>Lets the user choose a game executable (for <c>direct</c> cartridges). Null when cancelled.</summary>
    Task<string?> PickExecutableAsync(string title) => Task.FromResult<string?>(null);
}

/// <summary>Everything the launcher UI depends on. Built once in <see cref="App"/>.</summary>
public sealed record AppServices(
    AppConfig Config,
    ILog Log,
    ICartridgeLibrary Library,
    CartridgeSessionManager Sessions,
    IGameLauncherRegistry Launchers,
    LaunchSession Launch,
    CartridgeAudioController Audio,
    INotifier Notifier,
    string Version,
    DirectGamesStore? DirectGames = null);
