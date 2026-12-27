using GameCartridge.Core.Audio;
using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Session;
using GameCartridge.Core.Virtual;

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

    /// <summary>Lets the user choose a <c>.vcart</c> file. Null when cancelled.</summary>
    Task<string?> PickVirtualCartAsync() => Task.FromResult<string?>(null);

    /// <summary>Opens Explorer on a folder, or on the folder of a file with the file selected.</summary>
    void ShowInExplorer(string path) { }

    /// <summary>Moves a file to the Recycle Bin.</summary>
    bool Recycle(string file) => false;

    /// <summary>Tells Explorer that a virtual cart was created or replaced.</summary>
    void VirtualCartChanged(string file) { }

    /// <summary>Starts the Cartridge Writer. False when it is not installed next to the launcher.</summary>
    bool OpenWriter() => false;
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
    DirectGamesStore? DirectGames = null,
    VirtualCartCatalog? VirtualCarts = null);
