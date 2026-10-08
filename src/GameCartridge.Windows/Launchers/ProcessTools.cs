using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GameCartridge.Windows.Launchers;

/// <summary>
/// Finds and watches game processes started by a store. Exit is observed through process
/// handles (event-driven). Finding a process that a store starts on its own has no Windows
/// event available to a normal user, so it uses a short, bounded series of checks.
/// </summary>
internal static class ProcessTools
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    /// <summary>Checks at 1, 2, 4, 8, 16, 32 s… until the timeout — bounded, never continuous.</summary>
    public static async Task<bool> WaitForAnyAsync(Func<IReadOnlyList<Process>> find, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            var found = find();
            var any = found.Count > 0;
            foreach (var process in found)
                process.Dispose();
            if (any)
                return true;

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return false;

            await Task.Delay(delay < remaining ? delay : remaining, cancellationToken);
            delay *= 2;
        }
    }

    /// <summary>Completes when no process matched by <paramref name="find"/> is left.</summary>
    public static async Task WaitForAllExitAsync(Func<IReadOnlyList<Process>> find, CancellationToken cancellationToken)
    {
        while (true)
        {
            var processes = find();
            if (processes.Count == 0)
                return;

            try
            {
                // Games often hand over to a child process: when one exits, look again.
                await Task.WhenAny(processes.Select(p => WaitForExitSafeAsync(p, cancellationToken)));
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }
    }

    public static IReadOnlyList<Process> Find(Func<int, bool> match)
    {
        var result = new List<Process>();
        foreach (var process in Process.GetProcesses())
        {
            bool matched;
            try
            {
                matched = process.Id > 4 && match(process.Id);
            }
            catch
            {
                matched = false;
            }

            if (matched)
                result.Add(process);
            else
                process.Dispose();
        }

        return result;
    }

    public static string? GetImagePath(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static string? GetPackageFamilyName(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            uint length = 256;
            var buffer = new StringBuilder((int)length);
            return GetPackageFamilyName(handle, ref length, buffer) == 0 ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static async Task WaitForExitSafeAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // No access to this process handle (e.g. elevated game): re-check later instead.
            await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder name);
}
