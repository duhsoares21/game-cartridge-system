using System.Runtime.InteropServices;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using Windows.Management.Deployment;

namespace GameCartridge.Windows.Launchers;

/// <summary>
/// Xbox / Microsoft Store PC games. The cartridge id is the AUMID (<c>PackageFamilyName!AppId</c>).
/// Installation is checked against the user's installed packages; the game is started through
/// Windows' application activation (the same path as the Start menu), which returns its process id.
/// </summary>
public sealed class XboxLauncher(ILog log) : IGameLauncher, IGameRunTracker
{
    private const string Category = "Xbox";

    public string OriginType => Platforms.Xbox;

    internal static string PackageFamilyName(string aumid) => aumid.Split('!', 2)[0];

    public GameAvailability CheckAvailability(GameOrigin origin)
    {
        try
        {
            var installed = new PackageManager().FindPackagesForUser(string.Empty, PackageFamilyName(origin.Id)).Any();
            return installed ? GameAvailability.Installed : GameAvailability.NotInstalled;
        }
        catch (Exception ex)
        {
            log.Warn(Category, "Could not query installed packages", ("id", origin.Id), ("error", ex.Message));
            return GameAvailability.Unknown;
        }
    }

    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        if (!origin.Id.Contains('!'))
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.InvalidIdentifier, $"\"{origin.Id}\" is not an Xbox app id."));

        if (CheckAvailability(origin) == GameAvailability.NotInstalled)
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.GameNotFound, "This game is not installed from the Xbox app on this PC."));

        cancellationToken.ThrowIfCancellationRequested();
        log.Info(Category, "Launching", ("aumid", origin.Id));

        try
        {
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            manager.ActivateApplication(origin.Id, null, 0, out var processId);
            log.Debug(Category, "Activated", ("aumid", origin.Id), ("pid", processId));
            return Task.FromResult(LaunchResult.Ok());
        }
        catch (COMException ex)
        {
            log.Error(Category, "Activation failed", ex, ("aumid", origin.Id), ("hresult", $"0x{ex.HResult:X8}"));
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.LaunchFailed, "Windows could not start this game."));
        }
    }

    public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var family = PackageFamilyName(origin.Id);
        return ProcessTools.WaitForAnyAsync(() => FindPackageProcesses(family), timeout, cancellationToken);
    }

    public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        var family = PackageFamilyName(origin.Id);
        return ProcessTools.WaitForAllExitAsync(() => FindPackageProcesses(family), cancellationToken);
    }

    private static IReadOnlyList<System.Diagnostics.Process> FindPackageProcesses(string family) =>
        ProcessTools.Find(pid => string.Equals(ProcessTools.GetPackageFamilyName(pid), family, StringComparison.OrdinalIgnoreCase));

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
    private class ApplicationActivationManager;

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        // HRESULT failures surface as COMException.
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, int options, out uint processId);

        void ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray,
            [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);

        void ActivateForProtocol([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray, out uint processId);
    }
}
