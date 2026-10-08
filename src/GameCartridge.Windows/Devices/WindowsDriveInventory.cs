using GameCartridge.Core.Devices;
using GameCartridge.Windows.Native;

namespace GameCartridge.Windows.Devices;

public sealed class WindowsDriveInventory : IDriveInventory
{
    public IReadOnlyList<string> GetDrives() =>
        DriveInfo.GetDrives()
            .Select(d => DriveName.Normalize(d.Name))
            .OfType<string>()
            .ToList();

    public bool IsReady(string drive)
    {
        try
        {
            return new DriveInfo(drive).IsReady;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool IsRemovable(string drive)
    {
        try
        {
            return new DriveInfo(drive).DriveType == DriveType.Removable;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

public static class WindowsPlatform
{
    /// <summary>
    /// Stops Windows from showing "There is no disk in the drive" dialogs when an empty
    /// floppy drive is probed. Call once at process start.
    /// </summary>
    public static void SuppressCriticalErrorDialogs()
    {
        var previous = NativeMethods.SetErrorMode(0);
        NativeMethods.SetErrorMode(previous | NativeMethods.SEM_FAILCRITICALERRORS | NativeMethods.SEM_NOOPENFILEERRORBOX);
    }
}
