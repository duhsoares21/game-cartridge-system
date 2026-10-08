using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using GameCartridge.Core.Devices;
using GameCartridge.Core.Logging;

namespace GameCartridge.Windows.Shell;

/// <summary>
/// Stops Windows AutoPlay (e.g. Explorer opening a window) when media is inserted in a cartridge drive.
/// Uses the documented <c>IQueryCancelAutoPlay</c> hook registered in the Running Object Table, so it works
/// while the launcher is in the background or in the tray. It only affects the configured drives and only
/// while the launcher runs; no Windows setting is changed.
/// </summary>
public sealed class AutoPlayBlocker : IDisposable
{
    private const string Category = "AutoPlay";
    private const int ROTFLAGS_REGISTRATIONKEEPSALIVE = 0x1;
    private static readonly Guid ClsidQueryCancelAutoPlay = new("331F1768-05A9-4ddd-B86E-DAE34DDC998A");

    private readonly ILog _log;
    private readonly Handler _handler;
    private IRunningObjectTable? _rot;
    private int _cookie;

    /// <param name="shouldBlock">Called with the drive (e.g. <c>A:</c>); true cancels AutoPlay for it.</param>
    public AutoPlayBlocker(Func<string, bool> shouldBlock, ILog log)
    {
        _log = log;
        _handler = new Handler(shouldBlock, log);
    }

    public bool IsRegistered => _cookie != 0;

    /// <summary>Must be called on an STA thread with a message loop (the UI thread).</summary>
    public void Register()
    {
        if (_cookie != 0)
            return;

        try
        {
            Check(GetRunningObjectTable(0, out var rot));
            var clsid = ClsidQueryCancelAutoPlay;
            Check(CreateClassMoniker(ref clsid, out var moniker));
            _cookie = rot.Register(ROTFLAGS_REGISTRATIONKEEPSALIVE, _handler, moniker);
            _rot = rot;
            _log.Info(Category, "AutoPlay suppression registered for cartridge drives");
        }
        catch (Exception ex)
        {
            _log.Warn(Category, "AutoPlay suppression unavailable", ("error", ex.Message));
            _cookie = 0;
        }
    }

    public void Unregister()
    {
        if (_cookie == 0 || _rot is null)
            return;

        try
        {
            _rot.Revoke(_cookie);
        }
        catch (Exception ex)
        {
            _log.Debug(Category, "Revoke failed", ("error", ex.Message));
        }

        _cookie = 0;
        _log.Info(Category, "AutoPlay suppression removed");
    }

    public void Dispose() => Unregister();

    private static void Check(int hresult)
    {
        if (hresult < 0)
            Marshal.ThrowExceptionForHR(hresult);
    }

    /// <summary>The object Windows asks before running AutoPlay.</summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    internal sealed class Handler(Func<string, bool> shouldBlock, ILog log) : IQueryCancelAutoPlay
    {
        private const int S_OK = 0;
        private const int S_FALSE = 1;

        public int AllowAutoPlay(string path, uint contentType, string label, uint serialNumber)
        {
            try
            {
                var drive = DriveName.Normalize(path is { Length: >= 2 } ? path[..2] : path);
                if (drive is not null && shouldBlock(drive))
                {
                    log.Debug(Category, "AutoPlay cancelled", ("drive", drive), ("label", label));
                    return S_FALSE;
                }
            }
            catch (Exception ex)
            {
                log.Debug(Category, "AutoPlay check failed", ("error", ex.Message));
            }

            return S_OK;
        }
    }

    [ComImport, Guid("DDEFE873-6997-4e68-BE26-39B633ADBE12"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IQueryCancelAutoPlay
    {
        [PreserveSig]
        int AllowAutoPlay([MarshalAs(UnmanagedType.LPWStr)] string path, uint contentType,
            [MarshalAs(UnmanagedType.LPWStr)] string label, uint serialNumber);
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);

    [DllImport("ole32.dll")]
    private static extern int CreateClassMoniker(ref Guid clsid, out IMoniker moniker);
}
