using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace GameCartridge.Windows.Launchers;

/// <summary>
/// Waits for a registry condition using <c>RegNotifyChangeKeyValue</c> — the thread sleeps until
/// Windows reports a change to the key, so there is no polling.
/// </summary>
internal static class RegistryWatcher
{
    private const int REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
    private const int REG_NOTIFY_THREAD_AGNOSTIC = 0x10000000;

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, bool bWatchSubtree, int dwNotifyFilter,
        SafeWaitHandle hEvent, bool fAsynchronous);

    /// <returns>True once <paramref name="condition"/> holds; false on timeout or if the key does not exist.</returns>
    public static async Task<bool> WaitUntilAsync(RegistryKey hive, string subKey, Func<RegistryKey, bool> condition,
        TimeSpan? timeout, CancellationToken cancellationToken)
    {
        using var key = hive.OpenSubKey(subKey, writable: false);
        if (key is null)
            return false;

        using var changed = new AutoResetEvent(false);
        var deadline = timeout is null ? (DateTime?)null : DateTime.UtcNow + timeout.Value;

        while (true)
        {
            // Arm the notification before checking, so a change between check and wait is not lost.
            var status = RegNotifyChangeKeyValue(key.Handle, false, REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_THREAD_AGNOSTIC,
                changed.SafeWaitHandle, true);
            if (status != 0)
                return condition(key);

            if (condition(key))
                return true;

            var remaining = deadline is null ? Timeout.InfiniteTimeSpan : deadline.Value - DateTime.UtcNow;
            if (deadline is not null && remaining <= TimeSpan.Zero)
                return false;

            if (!await WaitOneAsync(changed, remaining, cancellationToken))
                return condition(key);
        }
    }

    private static Task<bool> WaitOneAsync(WaitHandle handle, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(handle,
            (_, timedOut) => completion.TrySetResult(!timedOut), null, timeout, executeOnlyOnce: true);
        var cancellation = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));

        return completion.Task.ContinueWith(task =>
        {
            registration.Unregister(null);
            cancellation.Dispose();
            return task;
        }, TaskScheduler.Default).Unwrap();
    }
}
