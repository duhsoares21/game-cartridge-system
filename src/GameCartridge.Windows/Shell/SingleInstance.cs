using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace GameCartridge.Windows.Shell;

/// <summary>
/// Ensures one launcher per user session. A second start signals the first one to come forward — passing the
/// virtual cart it was asked to open, if any — and exits. Uses a named event and a named pipe; no polling.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string DefaultName = "GameCartridgeSystem.Launcher";
    private const int MaxMessageBytes = 64 * 1024;

    private readonly string _pipeName;
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activate;
    private readonly CancellationTokenSource _stop = new();
    private RegisteredWaitHandle? _registration;

    private SingleInstance(string name, Mutex mutex, EventWaitHandle? activate, bool isFirst)
    {
        _pipeName = PipeName(name);
        _mutex = mutex;
        _activate = activate;
        IsFirstInstance = isFirst;
    }

    public bool IsFirstInstance { get; }

    /// <param name="file">File this process was asked to open; handed to the first instance when there is one.</param>
    public static SingleInstance Acquire(string? file = null, string name = DefaultName)
    {
        var mutex = new Mutex(initiallyOwned: true, $@"Local\{name}", out var createdNew);
        var eventName = $@"Local\{name}.Activate";
        if (!createdNew)
        {
            // This process was started by the user, so it may pass on the right to take the foreground.
            AllowSetForegroundWindow(-1);

            if ((file is null || !Send(name, file)) && EventWaitHandle.TryOpenExisting(eventName, out var existing))
            {
                existing.Set();
                existing.Dispose();
            }

            return new SingleInstance(name, mutex, null, isFirst: false);
        }

        return new SingleInstance(name, mutex, new EventWaitHandle(false, EventResetMode.AutoReset, eventName), isFirst: true);
    }

    /// <summary>
    /// Invokes <paramref name="onActivate"/> (on a pool thread) whenever another instance starts, with the file it
    /// was asked to open or null.
    /// </summary>
    public void ListenForActivation(Action<string?> onActivate)
    {
        if (_activate is null)
            return;

        _registration = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(null), null, Timeout.Infinite, executeOnlyOnce: false);
        _ = Task.Run(() => ReceiveAsync(onActivate, _stop.Token));
    }

    public void Dispose()
    {
        _stop.Cancel();
        _registration?.Unregister(null);
        _activate?.Dispose();
        if (IsFirstInstance)
            _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    // Pipes are machine-wide, unlike "Local\" objects: the session keeps users and remote sessions apart.
    private static string PipeName(string name) => $"{name}.{Process.GetCurrentProcess().SessionId}";

    private static bool Send(string name, string file)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName(name), PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(TimeSpan.FromSeconds(5)); // The first instance may still be starting.
            using var writer = new StreamWriter(pipe);
            writer.Write(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ReceiveAsync(Action<string?> onActivate, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var buffer = new byte[MaxMessageBytes];
                var length = await pipe.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, timeout.Token);
                if (length > 0)
                    onActivate(System.Text.Encoding.UTF8.GetString(buffer, 0, length));
            }
            catch (OperationCanceledException)
            {
                // Stopping, or a client that connected and never finished: the loop condition decides.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
