using System.Runtime.InteropServices;
using GameCartridge.Core.Devices;
using GameCartridge.Core.Writing;

namespace GameCartridge.Windows.Devices;

public sealed class WindowsDriveSpace : IDriveSpace
{
    public bool IsReady(string root)
    {
        if (DriveName.Normalize(root) is not { } drive)
            return Directory.Exists(root);

        try
        {
            return new DriveInfo(drive).IsReady;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            return false;
        }
    }

    public long? GetFreeBytes(string root) => Query(root, d => d.AvailableFreeSpace);

    public long? GetTotalBytes(string root) => Query(root, d => d.TotalSize);

    private static long? Query(string root, Func<DriveInfo, long> read)
    {
        if (DriveName.Normalize(root) is not { } drive)
            return null;

        try
        {
            var info = new DriveInfo(drive);
            return info.IsReady ? read(info) : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

public enum FormatOutcome
{
    Formatted,
    Cancelled,
    Failed,
    NotFormattable
}

/// <summary>
/// Formats a disk through Windows' own Format dialog (<c>SHFormatDrive</c>): the user sees the drive,
/// capacity and file system and must press Start. Never runs silently.
/// </summary>
public static class FloppyFormatter
{
    private const uint SHFMT_ID_DEFAULT = 0xFFFF;
    private const uint SHFMT_ERROR = 0xFFFFFFFF;
    private const uint SHFMT_CANCEL = 0xFFFFFFFE;
    private const uint SHFMT_NOFORMAT = 0xFFFFFFFD;

    public static FormatOutcome ShowFormatDialog(IntPtr owner, string drive)
    {
        if (DriveName.Normalize(drive) is not { } normalized)
            return FormatOutcome.Failed;

        var index = (uint)(normalized[0] - 'A');
        var result = SHFormatDrive(owner, index, SHFMT_ID_DEFAULT, 0);
        return result switch
        {
            SHFMT_CANCEL => FormatOutcome.Cancelled,
            SHFMT_NOFORMAT => FormatOutcome.NotFormattable,
            SHFMT_ERROR => FormatOutcome.Failed,
            _ => FormatOutcome.Formatted
        };
    }

    [DllImport("shell32.dll")]
    private static extern uint SHFormatDrive(IntPtr hwnd, uint drive, uint fmtID, uint options);
}
