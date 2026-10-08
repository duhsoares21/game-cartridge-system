namespace GameCartridge.Core.Format;

/// <summary>Stable error codes for cartridge problems. Never renumber; add new codes at the end.</summary>
public enum CartridgeErrorCode
{
    None = 0,
    NotACartridge,
    MissingMetadata,
    InvalidJson,
    UnsupportedVersion,
    MissingField,
    InvalidField,
    UnsupportedOrigin,
    OriginMismatch,
    UnsafePath,
    MissingAsset,
    InvalidAsset,
    AssetTooLarge,
    ReadError,
    DeviceUnavailable,
    Cancelled
}

public enum IssueSeverity
{
    Warning,
    Error
}

/// <summary>A problem found while reading or validating a cartridge.</summary>
/// <param name="Field">JSON path of the offending field, e.g. <c>origin.ids[1]</c>.</param>
public sealed record CartridgeIssue(
    CartridgeErrorCode Code,
    IssueSeverity Severity,
    string Message,
    string? Field = null)
{
    public static CartridgeIssue Error(CartridgeErrorCode code, string message, string? field = null) =>
        new(code, IssueSeverity.Error, message, field);

    public static CartridgeIssue Warning(CartridgeErrorCode code, string message, string? field = null) =>
        new(code, IssueSeverity.Warning, message, field);

    public override string ToString() =>
        Field is null ? $"{Severity} {Code}: {Message}" : $"{Severity} {Code} [{Field}]: {Message}";
}
