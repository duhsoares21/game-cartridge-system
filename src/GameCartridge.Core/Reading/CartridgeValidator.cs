using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Reading;

public sealed record CartridgeValidationResult(
    IReadOnlyList<CartridgeIssue> Issues,
    IReadOnlyList<CartridgeAsset> Assets)
{
    public bool IsValid => Issues.All(i => i.Severity != IssueSeverity.Error);
}

public interface ICartridgeValidator
{
    /// <summary>
    /// Validates the resource references of an already parsed cartridge: safe paths, existence,
    /// size and file signatures. Field-level rules are enforced by <see cref="CartridgeJsonParser"/>.
    /// </summary>
    Task<CartridgeValidationResult> ValidateAsync(Cartridge cartridge, string gcartFolder, CancellationToken cancellationToken);
}

public sealed class CartridgeValidator(IFileSystem fileSystem) : ICartridgeValidator
{
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<CartridgeValidationResult> ValidateAsync(Cartridge cartridge, string gcartFolder, CancellationToken cancellationToken)
    {
        var issues = new List<CartridgeIssue>();
        var assets = new List<CartridgeAsset>();

        var references = new List<(CartridgeAssetKind Kind, string Path, string Field)>
        {
            (CartridgeAssetKind.Banner, cartridge.Artwork.Banner, "artwork.banner"),
            (CartridgeAssetKind.Label, cartridge.Artwork.Label, "artwork.label"),
            (CartridgeAssetKind.Logo, cartridge.Artwork.Logo, "artwork.logo")
        };

        if (cartridge.Artwork.Background is { } background)
            references.Add((CartridgeAssetKind.Background, background, "artwork.background"));

        if (cartridge.Audio is { } audio)
            references.Add((CartridgeAssetKind.Audio, audio.File, "audio.file"));

        foreach (var (kind, relativePath, field) in references)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fullPath = PathSafety.Resolve(gcartFolder, relativePath);
            if (fullPath is null)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.UnsafePath, $"{field} points outside the GCART folder.", field));
                continue;
            }

            if (!fileSystem.FileExists(fullPath))
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingAsset, $"{field} references \"{relativePath}\", which is not on the disk.", field));
                continue;
            }

            var stat = fileSystem.GetFileStat(fullPath);
            if (stat.Length == 0)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidAsset, $"\"{relativePath}\" is empty.", field));
                continue;
            }

            if (stat.Length > CartridgeLayout.MaxAssetBytes)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.AssetTooLarge,
                    $"\"{relativePath}\" is {stat.Length / 1024} KB; the limit is {CartridgeLayout.MaxAssetBytes / 1024} KB.", field));
                continue;
            }

            if (kind != CartridgeAssetKind.Audio && !await HasImageSignatureAsync(fullPath, cancellationToken))
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidAsset,
                    $"\"{relativePath}\" is not a real {Path.GetExtension(relativePath).TrimStart('.').ToUpperInvariant()} image.", field));
                continue;
            }

            assets.Add(new CartridgeAsset(kind, relativePath, fullPath, stat.Length, stat.LastWriteUtc));
        }

        return new CartridgeValidationResult(issues, assets);
    }

    private async Task<bool> HasImageSignatureAsync(string path, CancellationToken cancellationToken)
    {
        var header = await fileSystem.ReadPrefixAsync(path, PngSignature.Length, cancellationToken);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var signature = extension == ".png" ? PngSignature : JpegSignature;
        return header.AsSpan().StartsWith(signature);
    }
}
