using System.Runtime.InteropServices;
using System.Security;
using GameCartridge.Core.Logging;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace GameCartridge.Windows.Shell;

/// <summary>
/// Native Windows toast notifications for an unpackaged app: the AppUserModelID is registered
/// under <c>HKCU\Software\Classes\AppUserModelId</c> so Windows knows the app's name and icon.
/// </summary>
public sealed class ToastNotifier
{
    private const string Category = "Toast";
    public const string AppUserModelId = "GameCartridgeSystem.Launcher";

    private readonly ILog _log;
    private readonly bool _available;

    public ToastNotifier(ILog log, string displayName, string? iconPath)
    {
        _log = log;
        try
        {
            SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppUserModelId}");
            key.SetValue("DisplayName", displayName);
            if (iconPath is not null)
                key.SetValue("IconUri", iconPath);
            _available = true;
        }
        catch (Exception ex)
        {
            _log.Warn(Category, "Toast notifications unavailable", ("error", ex.Message));
        }
    }

    public bool Show(string title, string message)
    {
        if (!_available)
            return false;

        try
        {
            var xml = new XmlDocument();
            xml.LoadXml($"""
                <toast>
                  <visual>
                    <binding template="ToastGeneric">
                      <text>{SecurityElement.Escape(title)}</text>
                      <text>{SecurityElement.Escape(message)}</text>
                    </binding>
                  </visual>
                  <audio silent="true"/>
                </toast>
                """);
            ToastNotificationManager.CreateToastNotifier(AppUserModelId).Show(new ToastNotification(xml));
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn(Category, "Toast could not be shown", ("error", ex.Message));
            return false;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SetCurrentProcessExplicitAppUserModelID(string appId);
}
