using GameCartridge.Core.Devices;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Model;

namespace GameCartridge.Launcher.Infrastructure;

/// <summary>
/// <c>GameCartridge.exe --preview &lt;folder&gt;</c>: shows a virtual cartridge folder as if it were the
/// disk in drive A:, without hardware. Play runs the launch screen but never starts the game.
/// </summary>
public static class PreviewMode
{
    public const string Argument = "--preview";
    public const string Drive = "A:";

    public static string? GetFolder(string[] args)
    {
        var index = Array.IndexOf(args, Argument);
        return index >= 0 && index + 1 < args.Length ? Path.GetFullPath(args[index + 1]) : null;
    }

    /// <summary>Reports the preview folder as already inserted; it never changes.</summary>
    public sealed class Devices(string folder) : IDeviceMonitor, IDriveInventory
    {
        public event EventHandler<DeviceArrivalEventArgs>? DeviceArrived { add { } remove { } }

        public event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved { add { } remove { } }

        public string ResolveRoot(string drive) => folder;

        public IReadOnlyList<string> GetDrives() => [Drive];

        public bool IsReady(string drive) => string.Equals(drive, Drive, StringComparison.OrdinalIgnoreCase);

        public bool IsRemovable(string drive) => true;

        public void Start() { }

        public void Stop() { }

        public void Dispose() { }
    }

    /// <summary>Real store detection, simulated launch.</summary>
    public sealed class DryRunLauncher(IGameLauncher inner) : IGameLauncher
    {
        public string OriginType => inner.OriginType;

        public GameAvailability CheckAvailability(GameOrigin origin) => inner.CheckAvailability(origin);

        public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken) =>
            Task.FromResult(LaunchResult.Ok());
    }
}
