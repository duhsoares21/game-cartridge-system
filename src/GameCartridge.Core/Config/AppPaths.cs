namespace GameCartridge.Core.Config;

/// <summary>Local storage layout under <c>%LOCALAPPDATA%\GameCartridge</c>.</summary>
public sealed class AppPaths(string root)
{
    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameCartridge"));

    public string Root { get; } = root;

    public string ConfigFile => Path.Combine(Root, "config.json");

    public string DatabaseFolder => Path.Combine(Root, "database");

    public string CartridgeDatabaseFile => Path.Combine(DatabaseFolder, "cartridges.json");

    public string DirectGamesFile => Path.Combine(DatabaseFolder, "direct-games.json");

    public string CartridgeCacheFolder => Path.Combine(Root, "cache", "cartridges");

    /// <summary>Unpacked copies of virtual carts. Safe to delete while the launcher is closed.</summary>
    public string VirtualCartCacheFolder => Path.Combine(Root, "cache", "virtual");

    public string LogsFolder => Path.Combine(Root, "logs");

    public string TemplatesFolder => Path.Combine(Root, "templates");
}
