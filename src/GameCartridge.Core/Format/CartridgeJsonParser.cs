using System.Text.Json;
using System.Text.RegularExpressions;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Format;

public sealed record CartridgeParseResult(Cartridge? Cartridge, IReadOnlyList<CartridgeIssue> Issues)
{
    public bool Success => Cartridge is not null && Issues.All(i => i.Severity != IssueSeverity.Error);
}

/// <summary>
/// Parses <c>cartridge.json</c> into a <see cref="Cartridge"/>.
/// Unknown properties are ignored; property names are matched case-insensitively.
/// Problems in required fields are errors; problems in optional fields are warnings and the field is dropped.
/// </summary>
public static partial class CartridgeJsonParser
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 16
    };

    public static CartridgeParseResult Parse(ReadOnlySpan<byte> utf8Json)
    {
        // Tolerate a UTF-8 BOM written by some editors.
        if (utf8Json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            utf8Json = utf8Json[3..];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json.ToArray(), DocumentOptions);
        }
        catch (JsonException ex)
        {
            return Fail(CartridgeIssue.Error(CartridgeErrorCode.InvalidJson,
                $"cartridge.json is not valid JSON (line {ex.LineNumber + 1}, position {ex.BytePositionInLine + 1})."));
        }

        using (document)
        {
            return Parse(document.RootElement);
        }
    }

    public static CartridgeParseResult Parse(string json) =>
        Parse(System.Text.Encoding.UTF8.GetBytes(json));

    private static CartridgeParseResult Parse(JsonElement root)
    {
        var issues = new List<CartridgeIssue>();

        if (root.ValueKind != JsonValueKind.Object)
            return Fail(CartridgeIssue.Error(CartridgeErrorCode.InvalidJson, "cartridge.json must contain a JSON object."));

        // The version is checked first so that a future format gets a clear "unsupported" message
        // instead of a cascade of field errors.
        if (!TryGet(root, "formatVersion", out var versionElement))
            return Fail(CartridgeIssue.Error(CartridgeErrorCode.MissingField, "formatVersion is required.", "formatVersion"));

        if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out var formatVersion) || formatVersion < 1)
            return Fail(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, "formatVersion must be a positive integer.", "formatVersion"));

        if (formatVersion > CartridgeLayout.SupportedFormatVersion)
            return Fail(CartridgeIssue.Error(CartridgeErrorCode.UnsupportedVersion,
                $"This cartridge uses format version {formatVersion}; this launcher supports version {CartridgeLayout.SupportedFormatVersion}.",
                "formatVersion"));

        var cartridgeId = ReadCartridgeId(root, issues);
        var game = ReadGame(root, issues);
        var origins = ReadOrigins(root, issues);
        var artwork = ReadArtwork(root, issues);
        var audio = ReadAudio(root, issues);
        var appearance = ReadAppearance(root, issues);

        if (issues.Any(i => i.Severity == IssueSeverity.Error) || cartridgeId is null || game is null || artwork is null)
            return new CartridgeParseResult(null, issues);

        var cartridge = new Cartridge(formatVersion, cartridgeId, game, origins, artwork, audio, appearance);
        return new CartridgeParseResult(cartridge, issues);
    }

    private static string? ReadCartridgeId(JsonElement root, List<CartridgeIssue> issues)
    {
        var id = RequiredString(root, "cartridgeId", "cartridgeId", issues);
        if (id is null)
            return null;

        if (!IsValidCartridgeId(id))
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField,
                $"cartridgeId must be 1-{CartridgeLayout.MaxCartridgeIdLength} characters of letters, digits, '.', '_' or '-' (e.g. \"CP2077-001\").",
                "cartridgeId"));
            return null;
        }

        return id;
    }

    public static bool IsValidCartridgeId(string? id) =>
        id is not null && CartridgeIdPattern().IsMatch(id);

    private static GameInfo? ReadGame(JsonElement root, List<CartridgeIssue> issues)
    {
        if (!RequiredObject(root, "game", issues, out var game))
            return null;

        var name = RequiredString(game, "name", "game.name", issues, maxLength: 128);
        if (name is null)
            return null;

        ReleaseDate? releaseDate = null;
        var releaseText = OptionalString(game, "releaseDate", "game.releaseDate", issues, 10);
        if (releaseText is not null)
        {
            if (ReleaseDate.TryParse(releaseText, out var parsed))
                releaseDate = parsed;
            else
                issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField,
                    "releaseDate must be \"YYYY\", \"YYYY-MM\" or \"YYYY-MM-DD\"; it was ignored.", "game.releaseDate"));
        }

        return new GameInfo(
            name,
            OptionalString(game, "description", "game.description", issues, 1000),
            OptionalString(game, "developer", "game.developer", issues, 128),
            OptionalString(game, "publisher", "game.publisher", issues, 128),
            releaseDate,
            OptionalString(game, "genre", "game.genre", issues, 128));
    }

    private static IReadOnlyList<GameOrigin> ReadOrigins(JsonElement root, List<CartridgeIssue> issues)
    {
        var origins = new List<GameOrigin>();
        if (!RequiredObject(root, "origin", issues, out var origin))
            return origins;

        var platforms = RequiredStringArray(origin, "platforms", "origin.platforms", issues);
        var ids = RequiredStringArray(origin, "ids", "origin.ids", issues);
        if (platforms is null || ids is null)
            return origins;

        if (platforms.Count != ids.Count)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.OriginMismatch,
                $"origin.platforms has {platforms.Count} entries but origin.ids has {ids.Count}; they must match index by index.",
                "origin"));
            return origins;
        }

        for (var i = 0; i < platforms.Count; i++)
        {
            var platform = platforms[i].Trim().ToLowerInvariant();
            var id = ids[i].Trim();

            if (platform.Length == 0)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, "Platform names must not be empty.", $"origin.platforms[{i}]"));
                continue;
            }

            if (!Platforms.IsSupported(platform))
            {
                issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.UnsupportedOrigin,
                    $"Platform \"{platform}\" is not supported by this launcher and was ignored.", $"origin.platforms[{i}]"));
                continue;
            }

            if (id.Length == 0)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingField, $"The {platform} id must not be empty.", $"origin.ids[{i}]"));
                continue;
            }

            if (OriginIdRules.Check(platform, id) is { } reason)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, reason, $"origin.ids[{i}]"));
                continue;
            }

            if (origins.Any(o => o.Type == platform))
            {
                issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField,
                    $"Platform \"{platform}\" is listed more than once; only the first entry is used.", $"origin.platforms[{i}]"));
                continue;
            }

            origins.Add(new GameOrigin(platform, id));
        }

        if (origins.Count == 0 && !issues.Any(i => i.Severity == IssueSeverity.Error))
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.UnsupportedOrigin,
                $"None of the cartridge platforms is supported. Supported: {string.Join(", ", Platforms.Supported)}.",
                "origin.platforms"));
        }

        return origins;
    }

    private static ArtworkInfo? ReadArtwork(JsonElement root, List<CartridgeIssue> issues)
    {
        if (!RequiredObject(root, "artwork", issues, out var artwork))
            return null;

        var banner = RequiredPath(artwork, "banner", "artwork.banner", CartridgeLayout.ImageExtensions, issues);
        var label = RequiredPath(artwork, "label", "artwork.label", CartridgeLayout.ImageExtensions, issues);
        var logo = RequiredPath(artwork, "logo", "artwork.logo", CartridgeLayout.LogoExtensions, issues);

        string? background = null;
        if (TryGet(artwork, "background", out var bg) && bg.ValueKind != JsonValueKind.Null)
            background = RequiredPath(artwork, "background", "artwork.background", CartridgeLayout.ImageExtensions, issues);

        return banner is null || label is null || logo is null
            ? null
            : new ArtworkInfo(banner, label, logo, background);
    }

    private static AudioInfo? ReadAudio(JsonElement root, List<CartridgeIssue> issues)
    {
        if (!TryGet(root, "audio", out var audio) || audio.ValueKind == JsonValueKind.Null)
            return null;

        if (audio.ValueKind != JsonValueKind.Object)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, "audio must be an object.", "audio"));
            return null;
        }

        var file = RequiredPath(audio, "file", "audio.file", CartridgeLayout.AudioExtensions, issues);

        var mode = AudioMode.Sfx;
        var modeText = OptionalString(audio, "mode", "audio.mode", issues, 8);
        if (modeText is not null)
        {
            switch (modeText.Trim().ToLowerInvariant())
            {
                case "sfx": mode = AudioMode.Sfx; break;
                case "bgm": mode = AudioMode.Bgm; break;
                default:
                    issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, "audio.mode must be \"sfx\" or \"bgm\".", "audio.mode"));
                    return null;
            }
        }

        var volume = 1.0;
        if (TryGet(audio, "volume", out var volumeElement) && volumeElement.ValueKind != JsonValueKind.Null)
        {
            if (volumeElement.ValueKind == JsonValueKind.Number && volumeElement.TryGetDouble(out var v) && v is >= 0 and <= 1)
                volume = v;
            else
                issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField, "audio.volume must be a number between 0 and 1; 1 was used.", "audio.volume"));
        }

        return file is null ? null : new AudioInfo(file, mode, volume);
    }

    private static AppearanceInfo? ReadAppearance(JsonElement root, List<CartridgeIssue> issues)
    {
        if (!TryGet(root, "appearance", out var appearance) || appearance.ValueKind != JsonValueKind.Object)
            return null;

        string? Color(string name)
        {
            var value = OptionalString(appearance, name, $"appearance.{name}", issues, 9);
            if (value is null)
                return null;

            if (HexColor().IsMatch(value))
                return value.ToUpperInvariant();

            issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField,
                $"appearance.{name} must be a #RRGGBB color; it was ignored.", $"appearance.{name}"));
            return null;
        }

        var result = new AppearanceInfo(Color("primaryColor"), Color("secondaryColor"), Color("accentColor"));
        return result is { PrimaryColor: null, SecondaryColor: null, AccentColor: null } ? null : result;
    }

    // ---- helpers ---------------------------------------------------------------------------

    private static CartridgeParseResult Fail(CartridgeIssue issue) => new(null, [issue]);

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool RequiredObject(JsonElement parent, string name, List<CartridgeIssue> issues, out JsonElement value)
    {
        if (!TryGet(parent, name, out value) || value.ValueKind == JsonValueKind.Null)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingField, $"{name} is required.", name));
            return false;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{name} must be an object.", name));
            return false;
        }

        return true;
    }

    private static string? RequiredString(JsonElement parent, string name, string field, List<CartridgeIssue> issues, int maxLength = 256)
    {
        if (!TryGet(parent, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingField, $"{field} is required.", field));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{field} must be a string.", field));
            return null;
        }

        var text = value.GetString()!.Trim();
        if (text.Length == 0)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingField, $"{field} must not be empty.", field));
            return null;
        }

        if (text.Length > maxLength)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{field} must be at most {maxLength} characters.", field));
            return null;
        }

        return text;
    }

    private static string? OptionalString(JsonElement parent, string name, string field, List<CartridgeIssue> issues, int maxLength)
    {
        if (!TryGet(parent, name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;

        if (value.ValueKind != JsonValueKind.String)
        {
            issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField, $"{field} must be a string; it was ignored.", field));
            return null;
        }

        var text = value.GetString()!.Trim();
        if (text.Length == 0)
            return null;

        if (text.Length > maxLength)
        {
            issues.Add(CartridgeIssue.Warning(CartridgeErrorCode.InvalidField, $"{field} is longer than {maxLength} characters and was truncated.", field));
            text = text[..maxLength];
        }

        return text;
    }

    private static List<string>? RequiredStringArray(JsonElement parent, string name, string field, List<CartridgeIssue> issues)
    {
        if (!TryGet(parent, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.MissingField, $"{field} is required.", field));
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{field} must be a non-empty array.", field));
            return null;
        }

        if (value.GetArrayLength() > 16)
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{field} must have at most 16 entries.", field));
            return null;
        }

        var result = new List<string>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidField, $"{field} entries must be strings.", $"{field}[{index}]"));
                return null;
            }

            result.Add(item.GetString()!);
            index++;
        }

        return result;
    }

    private static string? RequiredPath(JsonElement parent, string name, string field, string[] extensions, List<CartridgeIssue> issues)
    {
        var path = RequiredString(parent, name, field, issues, maxLength: 128);
        if (path is null)
            return null;

        if (!PathSafety.IsSafeRelativePath(path))
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.UnsafePath,
                $"{field} must be a file name inside GCART (no drive letters, '\\\\', '..' or ':').", field));
            return null;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (!extensions.Contains(extension))
        {
            issues.Add(CartridgeIssue.Error(CartridgeErrorCode.InvalidAsset,
                $"{field} must be one of: {string.Join(", ", extensions)}.", field));
            return null;
        }

        return path;
    }

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,63}$")]
    private static partial Regex CartridgeIdPattern();
}
