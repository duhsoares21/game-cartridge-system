using System.ComponentModel;
using System.Diagnostics;
using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;

namespace GameCartridge.Windows.Launchers;

/// <summary>
/// Locally installed games outside any store. The cartridge carries a logical id (e.g. <c>quake</c>);
/// the executable comes only from the trusted <c>direct-games.json</c> on this PC.
/// </summary>
public sealed class DirectLauncher(AppPaths paths, ILog log) : IGameLauncher, IGameRunTracker
{
    private const string Category = "Direct";
    private readonly DirectGamesStore _store = new(paths, log);

    public string OriginType => Platforms.Direct;

    public DirectGamesStore Store => _store;

    public GameAvailability CheckAvailability(GameOrigin origin) =>
        _store.Find(origin.Id) is { } entry && File.Exists(entry.Executable)
            ? GameAvailability.Installed
            : GameAvailability.NotInstalled;

    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        if (_store.Find(origin.Id) is not { } entry || !File.Exists(entry.Executable))
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.GameNotFound, $"No executable is set for \"{origin.Id}\" on this PC."));

        cancellationToken.ThrowIfCancellationRequested();
        log.Info(Category, "Launching", ("id", origin.Id), ("executable", entry.Executable));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(entry.Executable)
            {
                WorkingDirectory = entry.WorkingDirectory ?? Path.GetDirectoryName(entry.Executable),
                Arguments = entry.Arguments ?? "",
                UseShellExecute = true
            });
            return Task.FromResult(LaunchResult.Ok());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.LaunchDenied, "The launch was cancelled."));
        }
        catch (Exception ex)
        {
            log.Error(Category, "Launch failed", ex, ("id", origin.Id));
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.LaunchFailed, "The game could not be started."));
        }
    }

    public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken) =>
        _store.Find(origin.Id) is { } entry
            ? ProcessTools.WaitForAnyAsync(() => FindGameProcesses(entry), timeout, cancellationToken)
            : Task.FromResult(false);

    public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken) =>
        _store.Find(origin.Id) is { } entry
            ? ProcessTools.WaitForAllExitAsync(() => FindGameProcesses(entry), cancellationToken)
            : Task.CompletedTask;

    private static IReadOnlyList<Process> FindGameProcesses(DirectGameEntry entry)
    {
        var folder = (Path.GetDirectoryName(Path.GetFullPath(entry.Executable)) ?? "").TrimEnd('\\') + "\\";
        return ProcessTools.Find(pid => ProcessTools.GetImagePath(pid) is { } image && image.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
    }
}
