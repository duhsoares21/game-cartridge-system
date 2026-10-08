using GameCartridge.Core.Devices;
using GameCartridge.Core.Logging;

namespace GameCartridge.Windows.Devices;

/// <summary>
/// <see cref="IDeviceMonitor"/> backed by <c>WM_DEVICECHANGE</c> and shell media notifications.
/// Both sources can report the same insertion; de-duplication is the session manager's job.
/// Events are raised on the notification thread.
/// </summary>
public sealed class WindowsDeviceMonitor : IDeviceMonitor
{
    private readonly NativeDeviceWindow _window;

    public WindowsDeviceMonitor(ILog log)
    {
        _window = new NativeDeviceWindow(log, OnNotification);
    }

    public event EventHandler<DeviceArrivalEventArgs>? DeviceArrived;

    public event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved;

    public void Start() => _window.Start();

    public void Stop() => _window.Stop();

    public void Dispose() => _window.Dispose();

    private void OnNotification(DeviceNotification notification)
    {
        if (notification.Kind == DeviceChangeKind.Arrival)
            DeviceArrived?.Invoke(this, new DeviceArrivalEventArgs(notification.Drive, notification.Source));
        else
            DeviceRemoved?.Invoke(this, new DeviceRemovalEventArgs(notification.Drive, notification.Source));
    }
}
