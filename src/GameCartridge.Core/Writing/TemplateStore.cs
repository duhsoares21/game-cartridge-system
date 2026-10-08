using System.Globalization;
using System.Text;
using System.Text.Json;
using GameCartridge.Core.Config;
using GameCartridge.Core.Format;
using GameCartridge.Core.Logging;

namespace GameCartridge.Core.Writing;

/// <summary>A saved game setup from which numbered physical cartridges are produced (SPEC-010 §9).</summary>
public sealed class CartridgeTemplate
{
    public string Name { get; set; } = "";

    /// <summary>Prefix of generated cartridge IDs, e.g. <c>CP2077</c> → <c>CP2077-001</c>.</summary>
    public string IdPrefix { get; set; } = "";

    public CartridgeDefinition Definition { get; set; } = new();
}

/// <summary>
/// Templates live in <c>%LOCALAPPDATA%\GameCartridge\templates\&lt;slug&gt;\</c> together with a copy of
/// their artwork, so they keep working when the original files are moved.
/// </summary>
public sealed class TemplateStore(AppPaths paths, ILog log)
{
    private const string Category = "Templates";
    private const string FileName = "template.json";

    public IReadOnlyList<CartridgeTemplate> List()
    {
        if (!Directory.Exists(paths.TemplatesFolder))
            return [];

        var result = new List<CartridgeTemplate>();
        foreach (var folder in Directory.EnumerateDirectories(paths.TemplatesFolder))
        {
            try
            {
                var file = Path.Combine(folder, FileName);
                if (File.Exists(file) && JsonSerializer.Deserialize<CartridgeTemplate>(File.ReadAllText(file), JsonFileStore<CartridgeTemplate>.Options) is { } template)
                    result.Add(template);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                log.Warn(Category, "Skipping unreadable template", ("folder", folder), ("error", ex.Message));
            }
        }

        return result.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public CartridgeTemplate Save(string name, string idPrefix, CartridgeDefinition definition)
    {
        var folder = Path.Combine(paths.TemplatesFolder, Slug(name));
        Directory.CreateDirectory(folder);

        var copy = definition.Clone();
        copy.CartridgeId = "";
        copy.BannerPath = Keep(copy.BannerPath, "banner");
        copy.LabelPath = Keep(copy.LabelPath, "label");
        copy.LogoPath = Keep(copy.LogoPath, "logo");
        copy.BackgroundPath = Keep(copy.BackgroundPath, "bg");
        copy.AudioPath = Keep(copy.AudioPath, "audio");

        var template = new CartridgeTemplate { Name = name.Trim(), IdPrefix = idPrefix.Trim().ToUpperInvariant(), Definition = copy };
        File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(template, JsonFileStore<CartridgeTemplate>.Options));
        log.Info(Category, "Template saved", ("name", template.Name), ("folder", folder));
        return template;

        string? Keep(string? source, string baseName)
        {
            if (source is null || !File.Exists(source))
                return null;

            var target = Path.Combine(folder, baseName + Path.GetExtension(source).ToLowerInvariant());
            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(source, target, overwrite: true);
            return target;
        }
    }

    public void Delete(string name)
    {
        var folder = Path.Combine(paths.TemplatesFolder, Slug(name));
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    internal static string Slug(string name)
    {
        var builder = new StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
            builder.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "template" : slug;
    }
}

/// <summary>Cartridge numbering: <c>PREFIX-001</c>, <c>PREFIX-002</c>… skipping numbers already used.</summary>
public static class CartridgeNumbering
{
    /// <summary>Suggests a prefix from the game name, e.g. "Cyberpunk 2077" → "CYBERPUNK2077" (max 12 chars).</summary>
    public static string SuggestPrefix(string gameName)
    {
        var letters = new string(gameName.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (letters.Length == 0)
            return "GAME";
        return letters.Length <= 12 ? letters : letters[..12];
    }

    public static string Next(string prefix, IEnumerable<string> existingIds)
    {
        prefix = string.IsNullOrWhiteSpace(prefix) ? "GAME" : prefix.Trim().ToUpperInvariant();
        var used = new HashSet<int>();
        foreach (var id in existingIds)
        {
            if (id.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id.AsSpan(prefix.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                used.Add(number);
        }

        var next = 1;
        while (used.Contains(next))
            next++;

        var candidate = $"{prefix}-{next:000}";
        return CartridgeJsonParser.IsValidCartridgeId(candidate) ? candidate : $"GAME-{next:000}";
    }

    /// <summary>The number part of an ID such as <c>CP2077-003</c> → <c>003</c>; null if there is none.</summary>
    public static string? NumberOf(string cartridgeId)
    {
        var dash = cartridgeId.LastIndexOf('-');
        if (dash < 0 || dash == cartridgeId.Length - 1)
            return null;

        var tail = cartridgeId[(dash + 1)..];
        return tail.All(char.IsAsciiDigit) ? tail : null;
    }
}
