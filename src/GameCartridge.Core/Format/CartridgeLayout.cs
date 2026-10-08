namespace GameCartridge.Core.Format;

/// <summary>Constants of the physical cartridge layout (GCS Cartridge Format v1).</summary>
public static class CartridgeLayout
{
    public const string FolderName = "GCART";
    public const string MetadataFileName = "cartridge.json";

    public const int SupportedFormatVersion = 1;

    /// <summary>Upper bound for <c>cartridge.json</c>; real files are well under 10 KB.</summary>
    public const long MaxMetadataBytes = 64 * 1024;

    /// <summary>Upper bound for a single asset; protects against oversized emulated media.</summary>
    public const long MaxAssetBytes = 3 * 1024 * 1024;

    public const int MaxCartridgeIdLength = 64;

    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png"];
    public static readonly string[] LogoExtensions = [".png"];
    public static readonly string[] AudioExtensions = [".wav", ".mp3", ".m4a", ".aac", ".wma"];

    public static string GetFolder(string rootPath) => Path.Combine(rootPath, FolderName);

    public static string GetMetadataPath(string rootPath) =>
        Path.Combine(rootPath, FolderName, MetadataFileName);
}
