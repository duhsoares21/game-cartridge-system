using System.Text.Json.Nodes;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Writing;

public sealed class OriginEntry
{
    public string Platform { get; set; } = Platforms.Steam;

    public string Id { get; set; } = "";
}

/// <summary>
/// Everything needed to produce a cartridge: metadata plus paths to the source artwork/audio files
/// on this PC. The Writer, the CLI <c>create</c> command and templates all use this shape.
/// </summary>
public sealed class CartridgeDefinition
{
    public string CartridgeId { get; set; } = "";

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public string? Developer { get; set; }

    public string? Publisher { get; set; }

    /// <summary><c>YYYY</c>, <c>YYYY-MM</c> or <c>YYYY-MM-DD</c>.</summary>
    public string? ReleaseDate { get; set; }

    public string? Genre { get; set; }

    public List<OriginEntry> Origins { get; set; } = [];

    public string? BannerPath { get; set; }

    public string? LabelPath { get; set; }

    public string? LogoPath { get; set; }

    public string? BackgroundPath { get; set; }

    public string? AudioPath { get; set; }

    public AudioMode AudioMode { get; set; } = AudioMode.Sfx;

    public double AudioVolume { get; set; } = 1.0;

    public string? PrimaryColor { get; set; }

    public string? SecondaryColor { get; set; }

    public string? AccentColor { get; set; }

    public CartridgeDefinition Clone() => new()
    {
        CartridgeId = CartridgeId,
        Name = Name,
        Description = Description,
        Developer = Developer,
        Publisher = Publisher,
        ReleaseDate = ReleaseDate,
        Genre = Genre,
        Origins = Origins.Select(o => new OriginEntry { Platform = o.Platform, Id = o.Id }).ToList(),
        BannerPath = BannerPath,
        LabelPath = LabelPath,
        LogoPath = LogoPath,
        BackgroundPath = BackgroundPath,
        AudioPath = AudioPath,
        AudioMode = AudioMode,
        AudioVolume = AudioVolume,
        PrimaryColor = PrimaryColor,
        SecondaryColor = SecondaryColor,
        AccentColor = AccentColor
    };

    /// <summary>Builds <c>cartridge.json</c>. <paramref name="files"/> maps asset kind to the file name inside GCART.</summary>
    public JsonObject ToJson(StagedFileNames files)
    {
        var game = new JsonObject { ["name"] = Name.Trim() };
        AddIfSet(game, "description", Description);
        AddIfSet(game, "developer", Developer);
        AddIfSet(game, "publisher", Publisher);
        AddIfSet(game, "releaseDate", ReleaseDate);
        AddIfSet(game, "genre", Genre);

        var artwork = new JsonObject
        {
            ["banner"] = files.Banner,
            ["label"] = files.Label,
            ["logo"] = files.Logo
        };
        AddIfSet(artwork, "background", files.Background);

        var json = new JsonObject
        {
            ["formatVersion"] = 1,
            ["cartridgeId"] = CartridgeId.Trim(),
            ["game"] = game,
            ["origin"] = new JsonObject
            {
                ["platforms"] = new JsonArray(Origins.Select(o => (JsonNode)JsonValue.Create(o.Platform.Trim().ToLowerInvariant())!).ToArray()),
                ["ids"] = new JsonArray(Origins.Select(o => (JsonNode)JsonValue.Create(o.Id.Trim())!).ToArray())
            },
            ["artwork"] = artwork
        };

        if (files.Audio is not null)
        {
            json["audio"] = new JsonObject
            {
                ["file"] = files.Audio,
                ["mode"] = AudioMode == AudioMode.Bgm ? "bgm" : "sfx",
                ["volume"] = Math.Round(Math.Clamp(AudioVolume, 0, 1), 2)
            };
        }

        if (PrimaryColor is not null || SecondaryColor is not null || AccentColor is not null)
        {
            var appearance = new JsonObject();
            AddIfSet(appearance, "primaryColor", PrimaryColor);
            AddIfSet(appearance, "secondaryColor", SecondaryColor);
            AddIfSet(appearance, "accentColor", AccentColor);
            json["appearance"] = appearance;
        }

        return json;
    }

    private static void AddIfSet(JsonObject target, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            target[name] = value.Trim();
    }
}

public sealed record StagedFileNames(string Banner, string Label, string Logo, string? Background, string? Audio);
