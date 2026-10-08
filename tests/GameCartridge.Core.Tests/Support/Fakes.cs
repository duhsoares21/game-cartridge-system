using GameCartridge.Core.Devices;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Tests.Support;

/// <summary>Device monitor driven by the test (SPEC-005 §11).</summary>
public sealed class FakeDeviceMonitor : IDeviceMonitor
{
    public event EventHandler<DeviceArrivalEventArgs>? DeviceArrived;

    public event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved;

    public bool Started { get; private set; }

    public void RaiseArrival(string drive, DeviceEventSource source = DeviceEventSource.Test) =>
        DeviceArrived?.Invoke(this, new DeviceArrivalEventArgs(drive, source));

    public void RaiseRemoval(string drive, DeviceEventSource source = DeviceEventSource.Test) =>
        DeviceRemoved?.Invoke(this, new DeviceRemovalEventArgs(drive, source));

    public void Start() => Started = true;

    public void Stop() => Started = false;

    public void Dispose() => Stop();
}

/// <summary>Maps drive letters to virtual cartridge folders. A drive is "ready" while it is mapped.</summary>
public sealed class FakeDriveInventory : IDriveInventory
{
    private readonly Dictionary<string, string> _media = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Drives { get; set; } = ["A:", "B:"];

    public void Insert(string drive, string rootPath) => _media[drive] = rootPath;

    public void Eject(string drive) => _media.Remove(drive);

    public string ResolveRoot(string drive) =>
        _media.TryGetValue(drive, out var root) ? root : Path.Combine(Path.GetTempPath(), "gcs-tests", "empty-drive-" + drive.TrimEnd(':'));

    public IReadOnlyList<string> GetDrives() => Drives;

    public bool IsReady(string drive) => _media.ContainsKey(drive);

    public bool IsRemovable(string drive) => true;
}

/// <summary>Wraps the physical file system and can simulate the disk disappearing mid-read.</summary>
public sealed class ControllableFileSystem : IFileSystem
{
    private readonly IFileSystem _inner = PhysicalFileSystem.Instance;

    /// <summary>When set, reads of files whose name matches throw as if the media was removed.</summary>
    public Func<string, bool>? FailReadsWhen { get; set; }

    /// <summary>Completes reads of matching files only when released; simulates a slow floppy.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public int ReadCount;

    public bool DirectoryExists(string path) => _inner.DirectoryExists(path);

    public bool FileExists(string path) => _inner.FileExists(path);

    public FileStat GetFileStat(string path) => _inner.GetFileStat(path);

    public async Task<byte[]> ReadAllBytesAsync(string path, long maxBytes, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref ReadCount);
        await WaitGateAsync(cancellationToken);
        ThrowIfFailing(path);
        return await _inner.ReadAllBytesAsync(path, maxBytes, cancellationToken);
    }

    public async Task<byte[]> ReadPrefixAsync(string path, int count, CancellationToken cancellationToken)
    {
        ThrowIfFailing(path);
        return await _inner.ReadPrefixAsync(path, count, cancellationToken);
    }

    private async Task WaitGateAsync(CancellationToken cancellationToken)
    {
        if (Gate is { } gate)
            await gate.Task.WaitAsync(cancellationToken);
    }

    private void ThrowIfFailing(string path)
    {
        if (FailReadsWhen?.Invoke(path) == true)
            throw new DirectoryNotFoundException($"Could not find a part of the path '{path}'.");
    }
}

public sealed class FakeLauncher(string originType = "steam") : IGameLauncher
{
    public bool WasCalled { get; private set; }

    public GameAvailability Availability { get; set; } = GameAvailability.Installed;

    public string OriginType => originType;

    public GameAvailability CheckAvailability(GameOrigin origin) => Availability;

    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        WasCalled = true;
        return Task.FromResult(LaunchResult.Ok());
    }
}

public static class TestPaths
{
    public static string NewTempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "gcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
