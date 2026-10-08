namespace GameCartridge.Core.Devices;

public enum DeviceEventSource
{
    /// <summary>WM_DEVICECHANGE volume broadcast.</summary>
    DeviceBroadcast,

    /// <summary>Shell media notification (SHCNE_MEDIAINSERTED / SHCNE_MEDIAREMOVED).</summary>
    ShellNotification,

    /// <summary>One-time enumeration at launcher start.</summary>
    StartupScan,

    /// <summary>The user pressed "Read Cartridge".</summary>
    Manual,

    Test
}

public sealed class DeviceArrivalEventArgs(string drive, DeviceEventSource source) : EventArgs
{
    /// <summary>Normalized drive name, e.g. <c>A:</c>.</summary>
    public string Drive { get; } = drive;

    public DeviceEventSource Source { get; } = source;
}

public sealed class DeviceRemovalEventArgs(string drive, DeviceEventSource source) : EventArgs
{
    public string Drive { get; } = drive;

    public DeviceEventSource Source { get; } = source;
}

/// <summary>
/// Source of media arrival/removal notifications. Implementations translate platform
/// messages; they know nothing about cartridges. Events may be raised on any thread.
/// </summary>
public interface IDeviceMonitor : IDisposable
{
    event EventHandler<DeviceArrivalEventArgs>? DeviceArrived;

    event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved;

    void Start();

    void Stop();
}

/// <summary>Information about drives currently present, used by the one-time startup scan.</summary>
public interface IDriveInventory
{
    /// <summary>Drives (e.g. <c>A:</c>) that exist right now, whether or not media is inserted.</summary>
    IReadOnlyList<string> GetDrives();

    /// <summary>True if the drive has readable media right now.</summary>
    bool IsReady(string drive);

    /// <summary>True if the drive reports itself as removable/floppy-like. Advisory only.</summary>
    bool IsRemovable(string drive);
}

public static class DriveName
{
    /// <summary>Normalizes "a", "A:", "a:\" or "A:/" to "A:". Returns null for anything else.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim().TrimEnd('\\', '/');
        if (text.Length == 1 && char.IsAsciiLetter(text[0]))
            return $"{char.ToUpperInvariant(text[0])}:";

        if (text.Length == 2 && char.IsAsciiLetter(text[0]) && text[1] == ':')
            return $"{char.ToUpperInvariant(text[0])}:";

        return null;
    }

    /// <summary>"A:" → "A:\".</summary>
    public static string ToRootPath(string drive) => drive + "\\";
}
