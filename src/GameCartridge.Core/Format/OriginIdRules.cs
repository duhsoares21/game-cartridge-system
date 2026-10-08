using System.Text.RegularExpressions;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Format;

/// <summary>Per-platform syntax rules for the logical identifiers stored in <c>origin.ids</c>.</summary>
public static partial class OriginIdRules
{
    /// <summary>Returns null when the id is acceptable, otherwise a human-readable reason.</summary>
    public static string? Check(string platform, string id) => platform switch
    {
        Platforms.Steam => SteamAppId().IsMatch(id)
            ? null
            : "Steam ids must be the numeric AppID (e.g. \"1091500\").",
        Platforms.Xbox => XboxAumid().IsMatch(id)
            ? null
            : "Xbox ids must be the AUMID \"<PackageFamilyName>!<AppId>\" (e.g. \"BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game\").",
        Platforms.Epic => EpicAppName().IsMatch(id)
            ? null
            : "Epic ids must be the AppName (letters, digits, '.', '_', '-', ':').",
        Platforms.Direct => DirectId().IsMatch(id)
            ? null
            : "Direct ids must be a logical name (letters, digits, '.', '_', '-'), never a path.",
        _ => null
    };

    [GeneratedRegex(@"^[0-9]{1,10}$")]
    private static partial Regex SteamAppId();

    [GeneratedRegex(@"^[A-Za-z0-9.\-]+_[A-Za-z0-9]{13}![A-Za-z0-9.\-_]+$")]
    private static partial Regex XboxAumid();

    [GeneratedRegex(@"^[A-Za-z0-9._:\-]{1,200}$")]
    private static partial Regex EpicAppName();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,63}$")]
    private static partial Regex DirectId();
}
