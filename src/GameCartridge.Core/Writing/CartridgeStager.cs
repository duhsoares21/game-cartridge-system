using System.Text.Json;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Writing;

/// <summary>A cartridge assembled in a local folder (<c>&lt;Root&gt;\GCART\…</c>) and validated.</summary>
public sealed record StagedCartridge(string Root, CartridgeReadResult Validation, long TotalBytes)
{
    public bool IsValid => Validation.IsLoaded;

    public string GcartFolder => CartridgeLayout.GetFolder(Root);

    public IEnumerable<string> Files =>
        Directory.Exists(GcartFolder) ? Directory.EnumerateFiles(GcartFolder, "*", SearchOption.AllDirectories) : [];
}

/// <summary>
/// Turns a <see cref="CartridgeDefinition"/> into a virtual cartridge folder with canonical file names,
/// then validates it with the same reader the launcher uses — one set of rules everywhere.
/// </summary>
public sealed class CartridgeStager(ILog log)
{
    private const string Category = "Stager";

    /// <summary>Usable bytes on a FAT12 1.44 MB floppy.</summary>
    public const long FloppyCapacity = 1_457_664;

    public async Task<StagedCartridge> StageAsync(CartridgeDefinition definition, string root, CancellationToken cancellationToken)
    {
        var gcart = CartridgeLayout.GetFolder(root);
        if (Directory.Exists(gcart))
            Directory.Delete(gcart, recursive: true);
        Directory.CreateDirectory(gcart);

        var problems = new List<CartridgeIssue>();

        string? Copy(string? source, string baseName, string field, bool required)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                if (required)
                    problems.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingAsset, $"Choose a file for {field}.", field));
                return null;
            }

            if (!File.Exists(source))
            {
                problems.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingAsset, $"\"{source}\" does not exist.", field));
                return null;
            }

            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension == ".jpeg")
                extension = ".jpg";
            var name = baseName + extension;
            File.Copy(source, Path.Combine(gcart, name), overwrite: true);
            return name;
        }

        var banner = Copy(definition.BannerPath, "banner", "artwork.banner", required: true);
        var label = Copy(definition.LabelPath, "label", "artwork.label", required: true);
        var logo = Copy(definition.LogoPath, "logo", "artwork.logo", required: true);
        var background = Copy(definition.BackgroundPath, "bg", "artwork.background", required: false);
        var audio = Copy(definition.AudioPath, definition.AudioMode == AudioMode.Bgm ? "theme" : "insert", "audio.file", required: false);

        var json = definition.ToJson(new StagedFileNames(banner ?? "banner.jpg", label ?? "label.jpg", logo ?? "logo.png", background, audio));
        await File.WriteAllTextAsync(CartridgeLayout.GetMetadataPath(root),
            json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), cancellationToken);

        var validation = await new CartridgeReader(PhysicalFileSystem.Instance, log).ReadAsync(root, cancellationToken);
        if (problems.Count > 0)
            validation = CartridgeReadResult.Failed(root, problems.Concat(validation.Issues.Where(i => i.Code != CartridgeErrorCode.MissingAsset)).ToList());

        var total = Directory.EnumerateFiles(gcart, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        log.Debug(Category, "Cartridge staged", ("root", root), ("valid", validation.IsLoaded), ("bytes", total));
        return new StagedCartridge(root, validation, total);
    }

    /// <summary>Loads an existing cartridge folder (or disk) back into a definition, e.g. to edit it.</summary>
    public static CartridgeDefinition FromCartridge(Cartridge cartridge, string gcartFolder)
    {
        string? Path(string? relative) => relative is null ? null : PathSafety.Resolve(gcartFolder, relative);

        return new CartridgeDefinition
        {
            CartridgeId = cartridge.CartridgeId,
            Name = cartridge.Game.Name,
            Description = cartridge.Game.Description,
            Developer = cartridge.Game.Developer,
            Publisher = cartridge.Game.Publisher,
            ReleaseDate = cartridge.Game.ReleaseDate?.ToString(),
            Genre = cartridge.Game.Genre,
            Origins = cartridge.Origins.Select(o => new OriginEntry { Platform = o.Type, Id = o.Id }).ToList(),
            BannerPath = Path(cartridge.Artwork.Banner),
            LabelPath = Path(cartridge.Artwork.Label),
            LogoPath = Path(cartridge.Artwork.Logo),
            BackgroundPath = Path(cartridge.Artwork.Background),
            AudioPath = Path(cartridge.Audio?.File),
            AudioMode = cartridge.Audio?.Mode ?? AudioMode.Sfx,
            AudioVolume = cartridge.Audio?.Volume ?? 1.0,
            PrimaryColor = cartridge.Appearance?.PrimaryColor,
            SecondaryColor = cartridge.Appearance?.SecondaryColor,
            AccentColor = cartridge.Appearance?.AccentColor
        };
    }
}
