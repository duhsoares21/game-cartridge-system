using GameCartridge.Core.Format;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Reading;

public enum CartridgeStatus
{
    Loaded,
    Invalid,
    Unsupported,
    Unavailable,
    ReadError
}

public enum CartridgeAssetKind
{
    Metadata,
    Banner,
    Label,
    Logo,
    Background,
    Audio
}

/// <summary>A file of the cartridge, verified to exist on the media.</summary>
public sealed record CartridgeAsset(
    CartridgeAssetKind Kind,
    string RelativePath,
    string FullPath,
    long Length,
    DateTime LastWriteUtc);

public sealed record CartridgeReadResult(
    CartridgeStatus Status,
    string RootPath,
    Cartridge? Cartridge,
    IReadOnlyList<CartridgeIssue> Issues,
    IReadOnlyList<CartridgeAsset> Assets)
{
    /// <summary>The <c>.vcart</c> file this cartridge was read from, or null for a disk or folder.</summary>
    public string? VirtualPath { get; init; }

    public bool IsLoaded => Status == CartridgeStatus.Loaded && Cartridge is not null;

    public CartridgeErrorCode ErrorCode =>
        Issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error)?.Code ?? CartridgeErrorCode.None;

    public IEnumerable<CartridgeIssue> Errors => Issues.Where(i => i.Severity == IssueSeverity.Error);

    public IEnumerable<CartridgeIssue> Warnings => Issues.Where(i => i.Severity == IssueSeverity.Warning);

    public CartridgeAsset? GetAsset(CartridgeAssetKind kind) => Assets.FirstOrDefault(a => a.Kind == kind);

    public static CartridgeReadResult Failed(string rootPath, CartridgeIssue issue) =>
        Failed(rootPath, [issue]);

    public static CartridgeReadResult Failed(string rootPath, IReadOnlyList<CartridgeIssue> issues)
    {
        var code = issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error)?.Code ?? CartridgeErrorCode.InvalidJson;
        return new CartridgeReadResult(StatusFor(code), rootPath, null, issues, []);
    }

    public static CartridgeStatus StatusFor(CartridgeErrorCode code) => code switch
    {
        CartridgeErrorCode.None => CartridgeStatus.Loaded,
        CartridgeErrorCode.UnsupportedVersion or CartridgeErrorCode.UnsupportedOrigin => CartridgeStatus.Unsupported,
        CartridgeErrorCode.DeviceUnavailable or CartridgeErrorCode.Cancelled => CartridgeStatus.Unavailable,
        CartridgeErrorCode.ReadError => CartridgeStatus.ReadError,
        _ => CartridgeStatus.Invalid
    };
}
