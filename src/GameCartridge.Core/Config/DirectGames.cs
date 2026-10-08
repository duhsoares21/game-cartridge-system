using GameCartridge.Core.Logging;

namespace GameCartridge.Core.Config;

/// <summary>
/// <c>database\direct-games.json</c>: trusted local mapping from a cartridge's logical <c>direct</c> id to an
/// executable on this PC. Only the user edits it (or picks the file in the launcher) — never the floppy.
/// </summary>
public sealed class DirectGamesConfig
{
    public Dictionary<string, DirectGameEntry> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class DirectGameEntry
{
    public string Executable { get; set; } = "";

    public string? WorkingDirectory { get; set; }

    public string? Arguments { get; set; }
}

public sealed class DirectGamesStore(AppPaths paths, ILog log)
{
    private readonly JsonFileStore<DirectGamesConfig> _store = new(paths.DirectGamesFile, () => new DirectGamesConfig(), log);

    public DirectGameEntry? Find(string id)
    {
        var games = _store.Load().Games;
        return games.TryGetValue(id, out var entry) ? entry : games.FirstOrDefault(g => string.Equals(g.Key, id, StringComparison.OrdinalIgnoreCase)).Value;
    }

    public void Set(string id, string executable)
    {
        var config = _store.Load();
        config.Games = new Dictionary<string, DirectGameEntry>(config.Games, StringComparer.OrdinalIgnoreCase)
        {
            [id] = new DirectGameEntry { Executable = executable, WorkingDirectory = Path.GetDirectoryName(executable) }
        };
        _store.TrySave(config);
    }
}
