using System.Runtime.InteropServices;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Virtual;
using Microsoft.Win32;

namespace GameCartridge.Windows.Shell;

/// <summary>
/// Explorer integration of virtual carts, per user (no admin rights). <c>DefaultIcon = %1</c> makes Explorer read
/// the icon from each file, which works because a <c>.vcart</c> starts with an ICO image. No shell extension is needed.
/// </summary>
public static class VirtualCartShell
{
    private const string ProgId = "GameCartridge.VirtualCart";

    public static void Register(string executablePath, ILog log, string classesKey = @"Software\Classes")
    {
        try
        {
            var changed = Set($@"{classesKey}\{VirtualCartFile.Extension}", ProgId);
            changed |= Set($@"{classesKey}\{ProgId}", "Virtual Cart");
            changed |= Set($@"{classesKey}\{ProgId}\DefaultIcon", "%1");
            changed |= Set($@"{classesKey}\{ProgId}\shell\open\command", $"\"{executablePath}\" \"%1\"");
            if (changed)
                SHChangeNotify(SHCNE_ASSOCCHANGED, 0, null, IntPtr.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Warn("Shell", "Could not register the virtual cart file type", ("error", ex.Message));
        }
    }

    /// <summary>Makes Explorer read the icon of a new or replaced cart again.</summary>
    public static void NotifyChanged(string file) => SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, file, IntPtr.Zero);

    /// <summary>Moves a file to the Recycle Bin. Returns false if it is still there.</summary>
    public static bool Recycle(string file)
    {
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = file + "\0", // The list ends with an extra null.
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING
        };
        return SHFileOperation(ref operation) == 0 && !File.Exists(file);
    }

    private static bool Set(string path, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        if (key.GetValue(null) as string == value)
            return false;

        key.SetValue(null, value);
        return true;
    }

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string? item1, IntPtr item2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);
}
