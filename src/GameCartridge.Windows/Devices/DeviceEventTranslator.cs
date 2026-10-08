using GameCartridge.Core.Devices;
using static GameCartridge.Windows.Native.NativeMethods;

namespace GameCartridge.Windows.Devices;

public enum DeviceChangeKind
{
    Arrival,
    Removal
}

public readonly record struct DeviceNotification(DeviceChangeKind Kind, string Drive, DeviceEventSource Source);

/// <summary>
/// Pure translation of Win32 notification payloads into drive notifications.
/// Kept free of window handling so it can be unit tested.
/// </summary>
public static class DeviceEventTranslator
{
    /// <summary>Translates a <c>WM_DEVICECHANGE</c> volume broadcast.</summary>
    /// <returns>An empty list for anything that is not a local volume arrival/removal.</returns>
    public static IReadOnlyList<DeviceNotification> TranslateVolumeBroadcast(int eventType, int deviceType, uint unitMask, ushort flags)
    {
        DeviceChangeKind kind;
        switch (eventType)
        {
            case DBT_DEVICEARRIVAL: kind = DeviceChangeKind.Arrival; break;
            case DBT_DEVICEREMOVECOMPLETE: kind = DeviceChangeKind.Removal; break;
            default: return [];
        }

        if (deviceType != DBT_DEVTYP_VOLUME || (flags & DBTF_NET) != 0)
            return [];

        return DrivesFromUnitMask(unitMask)
            .Select(drive => new DeviceNotification(kind, drive, DeviceEventSource.DeviceBroadcast))
            .ToList();
    }

    /// <summary>Translates a shell change notification (<c>SHCNE_*</c>) for a path such as <c>A:\</c>.</summary>
    public static DeviceNotification? TranslateShellEvent(int shellEvent, string? path)
    {
        var drive = DriveName.Normalize(path is { Length: >= 2 } ? path[..2] : path);
        if (drive is null)
            return null;

        if ((shellEvent & (SHCNE_MEDIAINSERTED | SHCNE_DRIVEADD)) != 0)
            return new DeviceNotification(DeviceChangeKind.Arrival, drive, DeviceEventSource.ShellNotification);

        if ((shellEvent & (SHCNE_MEDIAREMOVED | SHCNE_DRIVEREMOVED)) != 0)
            return new DeviceNotification(DeviceChangeKind.Removal, drive, DeviceEventSource.ShellNotification);

        return null;
    }

    /// <summary>Bit 0 = A:, bit 1 = B:, … bit 25 = Z:.</summary>
    public static IReadOnlyList<string> DrivesFromUnitMask(uint unitMask)
    {
        var drives = new List<string>();
        for (var bit = 0; bit < 26; bit++)
        {
            if ((unitMask & (1u << bit)) != 0)
                drives.Add($"{(char)('A' + bit)}:");
        }

        return drives;
    }
}
