namespace GameCartridge.Core.Model;

/// <summary>Platform (store) identifiers supported by cartridge format v1.</summary>
public static class Platforms
{
    public const string Steam = "steam";
    public const string Xbox = "xbox";
    public const string Epic = "epic";
    public const string Direct = "direct";

    public static IReadOnlyList<string> Supported { get; } = [Steam, Xbox, Epic, Direct];

    public static bool IsSupported(string type) => Supported.Contains(type);

    public static string DisplayName(string type) => type switch
    {
        Steam => "Steam",
        Xbox => "Xbox",
        Epic => "Epic Games",
        Direct => "PC",
        _ => type
    };
}
