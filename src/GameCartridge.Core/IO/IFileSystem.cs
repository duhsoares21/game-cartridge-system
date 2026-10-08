namespace GameCartridge.Core.IO;

public readonly record struct FileStat(long Length, DateTime LastWriteUtc);

/// <summary>
/// File access used to read cartridges. Physical media can disappear at any moment,
/// so every member may throw <see cref="IOException"/> and callers must tolerate it.
/// </summary>
public interface IFileSystem
{
    bool DirectoryExists(string path);

    bool FileExists(string path);

    FileStat GetFileStat(string path);

    /// <summary>Reads a whole file, failing with <see cref="IOException"/> if it is larger than <paramref name="maxBytes"/>.</summary>
    Task<byte[]> ReadAllBytesAsync(string path, long maxBytes, CancellationToken cancellationToken);

    /// <summary>Reads up to <paramref name="count"/> bytes from the start of a file.</summary>
    Task<byte[]> ReadPrefixAsync(string path, int count, CancellationToken cancellationToken);
}

public sealed class PhysicalFileSystem : IFileSystem
{
    public static PhysicalFileSystem Instance { get; } = new();

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool FileExists(string path) => File.Exists(path);

    public FileStat GetFileStat(string path)
    {
        var info = new FileInfo(path);
        return new FileStat(info.Length, info.LastWriteTimeUtc);
    }

    public async Task<byte[]> ReadAllBytesAsync(string path, long maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16 * 1024, useAsync: true);
        if (stream.Length > maxBytes)
            throw new IOException($"'{Path.GetFileName(path)}' is {stream.Length} bytes; the limit is {maxBytes} bytes.");

        var buffer = new byte[stream.Length];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        return buffer;
    }

    public async Task<byte[]> ReadPrefixAsync(string path, int count, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        var buffer = new byte[Math.Min(count, stream.Length)];
        await stream.ReadExactlyAsync(buffer, cancellationToken);
        return buffer;
    }
}
