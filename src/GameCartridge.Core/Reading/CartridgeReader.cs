using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;

namespace GameCartridge.Core.Reading;

public enum ReadStage
{
    ReadingMetadata,
    Validating
}

public interface ICartridgeReader
{
    /// <summary>
    /// Reads and validates the cartridge whose <c>GCART</c> folder lives under <paramref name="rootPath"/>
    /// (a drive root such as <c>A:\</c> or a virtual cartridge directory). Never throws for media problems.
    /// </summary>
    Task<CartridgeReadResult> ReadAsync(string rootPath, CancellationToken cancellationToken,
        IProgress<ReadStage>? progress = null);
}

public sealed class CartridgeReader : ICartridgeReader
{
    private const string Category = "Reader";

    /// <summary>Bounded retry for transient I/O errors (spinning media, drive settling).</summary>
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(800)];

    private readonly IFileSystem _fileSystem;
    private readonly ICartridgeValidator _validator;
    private readonly ILog _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public CartridgeReader(IFileSystem fileSystem, ILog log, ICartridgeValidator? validator = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _fileSystem = fileSystem;
        _log = log;
        _validator = validator ?? new CartridgeValidator(fileSystem);
        _delay = delay ?? Task.Delay;
    }

    public async Task<CartridgeReadResult> ReadAsync(string rootPath, CancellationToken cancellationToken,
        IProgress<ReadStage>? progress = null)
    {
        try
        {
            return await ReadCoreAsync(rootPath, cancellationToken, progress);
        }
        catch (OperationCanceledException)
        {
            _log.Debug(Category, "Read cancelled", ("root", rootPath));
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.Cancelled, "The read was cancelled."));
        }
        catch (Exception ex) when (IsMediaGone(ex))
        {
            _log.Warn(Category, "Media became unavailable during read", ("root", rootPath), ("error", ex.Message));
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.DeviceUnavailable, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Category, "Cartridge read failed", ex, ("root", rootPath));
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.ReadError, ex.Message));
        }
    }

    private async Task<CartridgeReadResult> ReadCoreAsync(string rootPath, CancellationToken cancellationToken,
        IProgress<ReadStage>? progress)
    {
        progress?.Report(ReadStage.ReadingMetadata);

        if (!await RetryAsync(() => Task.FromResult(_fileSystem.DirectoryExists(rootPath)), cancellationToken))
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.DeviceUnavailable, $"{rootPath} is not ready."));

        var folder = CartridgeLayout.GetFolder(rootPath);
        if (!_fileSystem.DirectoryExists(folder))
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.NotACartridge, $"No {CartridgeLayout.FolderName} folder on the disk."));

        var metadataPath = CartridgeLayout.GetMetadataPath(rootPath);
        if (!_fileSystem.FileExists(metadataPath))
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.MissingMetadata, $"{CartridgeLayout.FolderName}\\{CartridgeLayout.MetadataFileName} is missing."));

        var metadataStat = _fileSystem.GetFileStat(metadataPath);
        if (metadataStat.Length > CartridgeLayout.MaxMetadataBytes)
            return CartridgeReadResult.Failed(rootPath,
                CartridgeIssue.Error(CartridgeErrorCode.InvalidJson, $"cartridge.json is larger than {CartridgeLayout.MaxMetadataBytes / 1024} KB."));

        var json = await RetryAsync(
            () => _fileSystem.ReadAllBytesAsync(metadataPath, CartridgeLayout.MaxMetadataBytes, cancellationToken),
            cancellationToken);

        var parsed = CartridgeJsonParser.Parse(json);
        foreach (var warning in parsed.Issues.Where(i => i.Severity == IssueSeverity.Warning))
            _log.Warn(Category, "Cartridge metadata warning", ("root", rootPath), ("issue", warning.ToString()));

        if (!parsed.Success)
        {
            _log.Debug(Category, "Cartridge metadata rejected", ("root", rootPath), ("issues", string.Join(" | ", parsed.Issues)));
            return CartridgeReadResult.Failed(rootPath, parsed.Issues);
        }

        progress?.Report(ReadStage.Validating);

        var cartridge = parsed.Cartridge!;
        var validation = await RetryAsync(() => _validator.ValidateAsync(cartridge, folder, cancellationToken), cancellationToken);
        var issues = parsed.Issues.Concat(validation.Issues).ToList();

        if (!validation.IsValid)
        {
            _log.Debug(Category, "Cartridge assets rejected", ("root", rootPath), ("issues", string.Join(" | ", validation.Issues)));
            return CartridgeReadResult.Failed(rootPath, issues);
        }

        var assets = new List<CartridgeAsset>
        {
            new(CartridgeAssetKind.Metadata, CartridgeLayout.MetadataFileName, metadataPath, metadataStat.Length, metadataStat.LastWriteUtc)
        };
        assets.AddRange(validation.Assets);

        _log.Debug(Category, "Cartridge read", ("root", rootPath), ("cartridgeId", cartridge.CartridgeId), ("game", cartridge.Game.Name));
        return new CartridgeReadResult(CartridgeStatus.Loaded, rootPath, cartridge, issues, assets);
    }

    private async Task<T> RetryAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (IOException ex) when (attempt < RetryDelays.Length && !IsMediaGone(ex) && ex is not FileNotFoundException)
            {
                _log.Debug(Category, "Transient I/O error, retrying", ("attempt", attempt + 1), ("error", ex.Message));
                await _delay(RetryDelays[attempt], cancellationToken);
            }
        }
    }

    /// <summary>
    /// Errors that mean the disk (or drive) is no longer there, as opposed to a damaged disk.
    /// </summary>
    internal static bool IsMediaGone(Exception ex) => ex switch
    {
        DriveNotFoundException or DirectoryNotFoundException => true,
        // ERROR_NOT_READY (21) and ERROR_DEVICE_NOT_CONNECTED (1167) surface as IOException HResults.
        IOException io when (io.HResult & 0xFFFF) is 21 or 1167 => true,
        _ => false
    };
}
