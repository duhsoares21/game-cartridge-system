using System.Security.Cryptography;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Writing;

/// <summary>Space and readiness of a target drive or folder.</summary>
public interface IDriveSpace
{
    bool IsReady(string root);

    long? GetFreeBytes(string root);

    long? GetTotalBytes(string root);
}

public sealed class FolderDriveSpace : IDriveSpace
{
    public static FolderDriveSpace Instance { get; } = new();

    public bool IsReady(string root) => Directory.Exists(root);

    public long? GetFreeBytes(string root) => null;

    public long? GetTotalBytes(string root) => null;
}

public sealed record WritePreflight(
    bool CanWrite,
    IReadOnlyList<string> Problems,
    bool HasExistingGcart,
    string? ExistingCartridgeId,
    long RequiredBytes,
    long? FreeBytes,
    long? TotalBytes)
{
    /// <summary>Writing must be confirmed because a cartridge (or GCART folder) is already there.</summary>
    public bool NeedsOverwriteConfirmation => HasExistingGcart;
}

public enum WriteStep
{
    Preparing,
    Writing,
    Verifying,
    Done
}

public sealed record WriteProgress(WriteStep Step, string? File, double Fraction);

public sealed record WriteResult(bool Success, string Message, IReadOnlyList<string> VerifiedFiles)
{
    public static WriteResult Fail(string message) => new(false, message, []);
}

/// <summary>
/// Writes a staged cartridge to a floppy (or folder): preflight, write <c>GCART\</c>, then read every
/// file back and compare its SHA-256 with the source, and finally validate with the launcher's reader.
/// Only the <c>GCART</c> folder is ever touched on the target.
/// </summary>
public sealed class CartridgeWriter(IDriveSpace drives, ILog log)
{
    private const string Category = "Writer";

    public WritePreflight Preflight(StagedCartridge staged, string targetRoot, long budgetBytes = CartridgeStager.FloppyCapacity)
    {
        var problems = new List<string>();

        if (!staged.IsValid)
            problems.Add("The cartridge is not valid yet. Fix the validation errors first.");

        if (staged.TotalBytes > budgetBytes)
            problems.Add($"The cartridge needs {Kb(staged.TotalBytes)} but the budget is {Kb(budgetBytes)}. Use smaller images or audio.");

        if (!drives.IsReady(targetRoot))
        {
            problems.Add($"{targetRoot} is not ready. Insert a formatted floppy.");
            return new WritePreflight(false, problems, false, null, staged.TotalBytes, null, null);
        }

        var targetGcart = CartridgeLayout.GetFolder(targetRoot);
        var hasExisting = Directory.Exists(targetGcart);
        string? existingId = null;
        long existingBytes = 0;
        if (hasExisting)
        {
            existingBytes = SafeFolderSize(targetGcart);
            try
            {
                var metadata = CartridgeLayout.GetMetadataPath(targetRoot);
                if (File.Exists(metadata))
                    existingId = CartridgeJsonParser.Parse(File.ReadAllBytes(metadata)).Cartridge?.CartridgeId;
            }
            catch (IOException)
            {
            }
        }

        var free = drives.GetFreeBytes(targetRoot);
        if (free is { } freeBytes && freeBytes + existingBytes < staged.TotalBytes)
            problems.Add($"Not enough space on {targetRoot}: {Kb(freeBytes + existingBytes)} available, {Kb(staged.TotalBytes)} required.");

        return new WritePreflight(problems.Count == 0, problems, hasExisting, existingId, staged.TotalBytes, free, drives.GetTotalBytes(targetRoot));
    }

    public async Task<WriteResult> WriteAsync(StagedCartridge staged, string targetRoot, bool overwrite,
        IProgress<WriteProgress>? progress, CancellationToken cancellationToken)
    {
        var preflight = Preflight(staged, targetRoot, long.MaxValue);
        if (!preflight.CanWrite)
            return WriteResult.Fail(string.Join(" ", preflight.Problems));

        if (preflight.HasExistingGcart && !overwrite)
            return WriteResult.Fail(preflight.ExistingCartridgeId is { } id
                ? $"Cartridge {id} already exists on {targetRoot}. Confirm overwrite to replace it."
                : $"{targetRoot} already has a GCART folder. Confirm overwrite to replace it.");

        var source = staged.GcartFolder;
        var target = CartridgeLayout.GetFolder(targetRoot);
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(source, f))
            // cartridge.json last: a disk is only recognised once everything it references is there.
            .OrderBy(f => string.Equals(f, CartridgeLayout.MetadataFileName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var total = Math.Max(1, files.Sum(f => new FileInfo(Path.Combine(source, f)).Length));

        try
        {
            progress?.Report(new WriteProgress(WriteStep.Preparing, null, 0));
            if (Directory.Exists(target))
            {
                log.Info(Category, "Removing existing GCART", ("target", target), ("existing", preflight.ExistingCartridgeId));
                Directory.Delete(target, recursive: true);
            }

            Directory.CreateDirectory(target);

            long written = 0;
            foreach (var relative in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new WriteProgress(WriteStep.Writing, relative, (double)written / total * 0.7));

                var bytes = await File.ReadAllBytesAsync(Path.Combine(source, relative), cancellationToken);
                var destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                await using (var stream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024, FileOptions.WriteThrough))
                {
                    await stream.WriteAsync(bytes, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                written += bytes.Length;
            }

            var verified = new List<string>();
            long checkedBytes = 0;
            foreach (var relative in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new WriteProgress(WriteStep.Verifying, relative, 0.7 + (double)checkedBytes / total * 0.3));

                var expected = await File.ReadAllBytesAsync(Path.Combine(source, relative), cancellationToken);
                var actual = await File.ReadAllBytesAsync(Path.Combine(target, relative), cancellationToken);
                if (actual.Length != expected.Length || !SHA256.HashData(actual).AsSpan().SequenceEqual(SHA256.HashData(expected)))
                    return WriteResult.Fail($"Verification failed for {relative}: the data read back differs from what was written. The disk may be damaged.");

                verified.Add(relative);
                checkedBytes += expected.Length;
            }

            var reread = await new CartridgeReader(PhysicalFileSystem.Instance, log).ReadAsync(targetRoot, cancellationToken);
            if (!reread.IsLoaded)
                return WriteResult.Fail("The written cartridge could not be read back: " + string.Join(" | ", reread.Errors.Select(e => e.Message)));

            if (reread.Cartridge!.CartridgeId != staged.Validation.Cartridge!.CartridgeId)
                return WriteResult.Fail("The cartridge ID read back does not match.");

            progress?.Report(new WriteProgress(WriteStep.Done, null, 1));
            log.Info(Category, "Cartridge written and verified", ("target", targetRoot), ("cartridgeId", reread.Cartridge.CartridgeId), ("files", verified.Count));
            return new WriteResult(true, $"Cartridge {reread.Cartridge.CartridgeId} written and verified.", verified);
        }
        catch (OperationCanceledException)
        {
            return WriteResult.Fail("Writing was cancelled. The disk is incomplete; write it again.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error(Category, "Write failed", ex, ("target", targetRoot));
            return WriteResult.Fail(ex is UnauthorizedAccessException
                ? "The disk is write-protected or access was denied. Check the write-protect tab."
                : $"Writing failed: {ex.Message}");
        }
    }

    private static long SafeFolderSize(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    internal static string Kb(long bytes) => $"{bytes / 1024.0:0.#} KB";
}
