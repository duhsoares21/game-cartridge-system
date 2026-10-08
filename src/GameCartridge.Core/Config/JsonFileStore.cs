using System.Globalization;
using System.Text.Json;
using GameCartridge.Core.Logging;

namespace GameCartridge.Core.Config;

/// <summary>
/// Loads/saves a JSON settings file. A malformed file is backed up and replaced by defaults —
/// a broken preference file must never crash the launcher.
/// </summary>
public sealed class JsonFileStore<T>(string path, Func<T> createDefault, ILog log) where T : class
{
    private const string Category = "Config";

    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public string Path { get; } = path;

    public T Load()
    {
        if (!File.Exists(Path))
        {
            var defaults = createDefault();
            TrySave(defaults);
            return defaults;
        }

        try
        {
            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(Path), Options);
            if (value is not null)
                return value;

            throw new JsonException("The file contains null.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var backup = $"{Path}.corrupt-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";
            log.Error(Category, "Malformed settings file; restoring defaults", ex, ("path", Path), ("backup", backup));
            TryBackup(backup);
        }
        catch (IOException ex)
        {
            log.Error(Category, "Settings file could not be read; using defaults", ex, ("path", Path));
            return createDefault();
        }

        var regenerated = createDefault();
        TrySave(regenerated);
        return regenerated;
    }

    public bool TrySave(T value)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
            File.Move(temp, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error(Category, "Settings file could not be saved", ex, ("path", Path));
            return false;
        }
    }

    private void TryBackup(string backup)
    {
        try
        {
            File.Copy(Path, backup, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn(Category, "Could not back up malformed settings file", ("path", Path), ("error", ex.Message));
        }
    }
}

public sealed class ConfigurationService
{
    private readonly JsonFileStore<AppConfig> _store;

    public ConfigurationService(AppPaths paths, ILog log)
    {
        _store = new JsonFileStore<AppConfig>(paths.ConfigFile, () => new AppConfig(), log);
        Current = _store.Load().Normalize();
    }

    public AppConfig Current { get; }

    public bool Save() => _store.TrySave(Current);
}
