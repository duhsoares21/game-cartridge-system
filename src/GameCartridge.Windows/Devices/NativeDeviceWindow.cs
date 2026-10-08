using System.Runtime.InteropServices;
using GameCartridge.Core.Logging;
using static GameCartridge.Windows.Native.NativeMethods;

namespace GameCartridge.Windows.Devices;

/// <summary>
/// Invisible top-level window, on its own thread, that receives device notifications.
/// A message-only window cannot be used: <c>WM_DEVICECHANGE</c> volume events are broadcast
/// to top-level windows only. Shell media notifications are delivered to the same window.
/// </summary>
internal sealed class NativeDeviceWindow : IDisposable
{
    private const string Category = "DeviceWindow";
    private const uint WM_SHELL_MEDIA = WM_USER + 0x47;

    private readonly ILog _log;
    private readonly Action<DeviceNotification> _onNotification;
    private readonly string _className = "GameCartridge.DeviceWindow." + Guid.NewGuid().ToString("N");
    private readonly WndProc _wndProc;
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private IntPtr _hwnd;
    private uint _shellRegistration;
    private Exception? _startError;

    public NativeDeviceWindow(ILog log, Action<DeviceNotification> onNotification)
    {
        _log = log;
        _onNotification = onNotification;
        _wndProc = WindowProc; // Keep the delegate alive for the lifetime of the window.
    }

    public void Start()
    {
        if (_thread is not null)
            return;

        _thread = new Thread(MessageLoop) { IsBackground = true, Name = "GCS device notifications" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();

        if (_startError is not null)
            throw new InvalidOperationException("Could not create the device notification window.", _startError);
    }

    public void Stop()
    {
        if (_thread is null)
            return;

        if (_hwnd != IntPtr.Zero)
            PostMessageW(_hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    public void Dispose()
    {
        Stop();
        _ready.Dispose();
    }

    private void MessageLoop()
    {
        var hInstance = GetModuleHandleW(null);
        try
        {
            var wndClass = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = _className
            };

            if (RegisterClassExW(ref wndClass) == 0)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

            // WS_OVERLAPPED, never shown. Parent = null so it is a top-level window.
            _hwnd = CreateWindowExW(0, _className, "GCS Device Notifications", 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

            RegisterShellNotifications();
        }
        catch (Exception ex)
        {
            _startError = ex;
            _ready.Set();
            return;
        }

        _ready.Set();
        _log.Debug(Category, "Device notification window started", ("shellRegistration", _shellRegistration));

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        UnregisterClassW(_className, hInstance);
        _log.Debug(Category, "Device notification window stopped");
    }

    private void RegisterShellNotifications()
    {
        if (SHGetSpecialFolderLocation(IntPtr.Zero, CSIDL_DESKTOP, out var desktopPidl) != 0)
        {
            _log.Warn(Category, "Shell media notifications unavailable (no desktop PIDL)");
            return;
        }

        try
        {
            var entry = new SHChangeNotifyEntry { pidl = desktopPidl, fRecursive = true };
            _shellRegistration = SHChangeNotifyRegister(_hwnd,
                SHCNRF_InterruptLevel | SHCNRF_ShellLevel | SHCNRF_NewDelivery,
                SHCNE_MEDIAINSERTED | SHCNE_MEDIAREMOVED | SHCNE_DRIVEADD | SHCNE_DRIVEREMOVED,
                WM_SHELL_MEDIA, 1, ref entry);

            if (_shellRegistration == 0)
                _log.Warn(Category, "SHChangeNotifyRegister failed; relying on WM_DEVICECHANGE only");
        }
        finally
        {
            CoTaskMemFree(desktopPidl);
        }
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_DEVICECHANGE:
                    HandleDeviceChange(wParam, lParam);
                    return new IntPtr(1);

                case WM_SHELL_MEDIA:
                    HandleShellNotification(wParam, lParam);
                    return IntPtr.Zero;

                case WM_CLOSE:
                    if (_shellRegistration != 0)
                    {
                        SHChangeNotifyDeregister(_shellRegistration);
                        _shellRegistration = 0;
                    }

                    DestroyWindow(hWnd);
                    return IntPtr.Zero;

                case WM_DESTROY:
                    _hwnd = IntPtr.Zero;
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            // Never let an exception unwind through native code.
            _log.Error(Category, "Unhandled error in device notification handler", ex);
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HandleDeviceChange(IntPtr wParam, IntPtr lParam)
    {
        var eventType = (int)wParam.ToInt64();
        if (eventType is not (DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE) || lParam == IntPtr.Zero)
            return;

        // DEV_BROADCAST_HDR { DWORD size; DWORD devicetype; DWORD reserved; }
        // DEV_BROADCAST_VOLUME continues with { DWORD unitmask; WORD flags; }
        var deviceType = Marshal.ReadInt32(lParam, 4);
        if (deviceType != DBT_DEVTYP_VOLUME)
        {
            _log.Trace(Category, "Ignored non-volume device event", ("event", $"0x{eventType:X4}"), ("deviceType", deviceType));
            return;
        }

        var unitMask = (uint)Marshal.ReadInt32(lParam, 12);
        var flags = (ushort)Marshal.ReadInt16(lParam, 16);

        _log.Trace(Category, "WM_DEVICECHANGE", ("event", $"0x{eventType:X4}"), ("unitMask", $"0x{unitMask:X8}"), ("flags", flags));

        foreach (var notification in DeviceEventTranslator.TranslateVolumeBroadcast(eventType, deviceType, unitMask, flags))
            _onNotification(notification);
    }

    private void HandleShellNotification(IntPtr wParam, IntPtr lParam)
    {
        var hLock = SHChangeNotification_Lock(wParam, (uint)lParam.ToInt64(), out var pidls, out var shellEvent);
        if (hLock == IntPtr.Zero)
            return;

        string? path = null;
        try
        {
            var firstPidl = Marshal.ReadIntPtr(pidls);
            if (firstPidl != IntPtr.Zero)
            {
                var buffer = new char[260];
                if (SHGetPathFromIDListW(firstPidl, buffer))
                    path = new string(buffer).TrimEnd('\0');
            }
        }
        finally
        {
            SHChangeNotification_Unlock(hLock);
        }

        _log.Trace(Category, "Shell notification", ("event", $"0x{shellEvent:X8}"), ("path", path));

        if (DeviceEventTranslator.TranslateShellEvent(shellEvent, path) is { } notification)
            _onNotification(notification);
    }
}
