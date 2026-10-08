using GameCartridge.Core.Logging;
using Microsoft.Win32;

namespace GameCartridge.Windows.Shell;

/// <summary>"Launch at login" through the per-user <c>Run</c> key (no admin rights needed).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GameCartridgeSystem";
    public const string TrayArgument = "--tray";

    public static void Apply(bool enabled, string executablePath, ILog log)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(ValueName, $"\"{executablePath}\" {TrayArgument}");
            else if (key.GetValue(ValueName) is not null)
                key.DeleteValue(ValueName);
        }
        catch (Exception ex)
        {
            log.Warn("AutoStart", "Could not update the login startup entry", ("error", ex.Message));
        }
    }
}
