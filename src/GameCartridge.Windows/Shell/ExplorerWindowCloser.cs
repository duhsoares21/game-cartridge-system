using GameCartridge.Core.Devices;
using GameCartridge.Core.Logging;

namespace GameCartridge.Windows.Shell;

/// <summary>
/// Closes File Explorer windows that something other than AutoPlay (e.g. a disk-image tool) opens on a
/// cartridge drive right after a disk is inserted. Only windows showing that drive are touched.
/// Uses the Shell's own window list (<c>Shell.Application.Windows()</c>); must run on an STA thread.
/// </summary>
public sealed class ExplorerWindowCloser(ILog log)
{
    private const string Category = "Explorer";

    /// <summary>Closes Explorer windows currently showing <paramref name="drive"/> (or a folder on it).</summary>
    /// <returns>How many windows were closed.</returns>
    public int CloseWindowsOn(string drive)
    {
        var closed = 0;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
                return 0;

            dynamic shell = Activator.CreateInstance(type)!;
            dynamic windows = shell.Windows();
            int count = windows.Count;

            // Iterate backwards: closing a window shrinks the collection.
            for (var i = count - 1; i >= 0; i--)
            {
                dynamic? window = null;
                try
                {
                    window = windows.Item(i);
                    if (window is null)
                        continue;

                    string? url = window.LocationURL;
                    if (!IsOnDrive(url, drive))
                        continue;

                    window.Quit();
                    closed++;
                    log.Info(Category, "Closed Explorer window opened on cartridge drive", ("drive", drive), ("location", url));
                }
                catch (Exception ex)
                {
                    log.Debug(Category, "Skipped a shell window", ("error", ex.Message));
                }
            }
        }
        catch (Exception ex)
        {
            log.Debug(Category, "Shell windows unavailable", ("error", ex.Message));
        }

        return closed;
    }

    /// <summary>True for <c>file:///A:/</c> or <c>file:///A:/folder</c> when <paramref name="drive"/> is <c>A:</c>.</summary>
    internal static bool IsOnDrive(string? locationUrl, string drive)
    {
        if (string.IsNullOrEmpty(locationUrl) || !Uri.TryCreate(locationUrl, UriKind.Absolute, out var uri) || !uri.IsFile)
            return false;

        var local = uri.LocalPath;
        return local.Length >= 2 && string.Equals(DriveName.Normalize(local[..2]), DriveName.Normalize(drive), StringComparison.OrdinalIgnoreCase)
               && !local.StartsWith(@"\\", StringComparison.Ordinal);
    }
}
