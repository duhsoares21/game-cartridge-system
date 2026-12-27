using System.Text.Json;
using GameCartridge.Core.Config;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Library;

/// <summary>A cartridge copied to the local cache, so it can be shown without the disk.</summary>
public sealed record CachedCartridge(
    Cartridge Cartridge,
    string Folder,
    string BannerPath,
    string LabelPath,
    string LogoPath,
    string? BackgroundPath,
    string? AudioPath,
    DateTime FirstSeenUtc,
    DateTime LastSeenUtc,
    int PlayCount,
    DateTime? LastPlayedUtc = null,
    string ContentVersion = "")
{
    public string CartridgeId => Cartridge.CartridgeId;

    /// <summary>The <c>.vcart</c> file this cartridge was last opened from, or null if it only came from disks.</summary>
    public string? VirtualPath { get; init; }

    public bool IsVirtual => VirtualPath is not null;
}

public interface ICartridgeLibrary
{
    /// <summary>Raised (on any thread) after the set of cached cartridges or their stats change.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// Copies the cartridge's files to the local cache. Unchanged files (same size and timestamp)
    /// are not read from the disk again.
    /// </summary>
    Task<CachedCartridge> ImportAsync(CartridgeReadResult result, IProgress<double>? progress, CancellationToken cancellationToken);

    IReadOnlyList<CachedCartridge> GetAll();

    CachedCartridge? Find(string cartridgeId);

    void RecordPlay(string cartridgeId);

    /// <summary>
    /// Forgets a cartridge: deletes its cached files and statistics. The physical disk is not touched;
    /// inserting it again adds it back.
    /// </summary>
    /// <returns>False if the cartridge was not in the library.</returns>
    bool Remove(string cartridgeId);
}

public sealed class CartridgeLibrary : ICartridgeLibrary
{
    private const string Category = "Library";
    private const string FolderPrefix = "cart-";
    private const string ManifestFileName = "manifest.json";

    private readonly AppPaths _paths;
    private readonly IFileSystem _source;
    private readonly ILog _log;
    private readonly JsonFileStore<CartridgeDatabase> _databaseStore;
    private readonly object _gate = new();
    private CartridgeDatabase _database;
    private List<CachedCartridge>? _items;

    public CartridgeLibrary(AppPaths paths, IFileSystem source, ILog log)
    {
        _paths = paths;
        _source = source;
        _log = log;
        _databaseStore = new JsonFileStore<CartridgeDatabase>(paths.CartridgeDatabaseFile, () => new CartridgeDatabase(), log);
        _database = _databaseStore.Load();
    }

    public event EventHandler? Changed;

    public async Task<CachedCartridge> ImportAsync(CartridgeReadResult result, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!result.IsLoaded)
            throw new ArgumentException("Only loaded cartridges can be imported.", nameof(result));

        var cartridge = result.Cartridge!;
        var folder = GetFolder(cartridge.CartridgeId);
        var gcart = Path.Combine(folder, CartridgeLayout.FolderName);
        Directory.CreateDirectory(gcart);

        var manifest = LoadManifest(folder);
        var newManifest = new CacheManifest();
        var totalBytes = Math.Max(1, result.Assets.Sum(a => a.Length));
        long doneBytes = 0;
        var copied = 0;

        foreach (var asset in result.Assets)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var target = PathSafety.Resolve(gcart, asset.RelativePath)
                         ?? throw new InvalidOperationException($"Unsafe asset path '{asset.RelativePath}'.");
            var entry = new CacheManifestEntry(asset.Length, asset.LastWriteUtc);

            var upToDate = manifest.Files.TryGetValue(asset.RelativePath, out var cached)
                           && cached == entry
                           && File.Exists(target)
                           && new FileInfo(target).Length == asset.Length;

            if (!upToDate)
            {
                var bytes = await _source.ReadAllBytesAsync(asset.FullPath, CartridgeLayout.MaxAssetBytes, cancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temp = target + ".tmp";
                await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                File.Move(temp, target, overwrite: true);
                copied++;
            }

            newManifest.Files[asset.RelativePath] = entry;
            doneBytes += asset.Length;
            progress?.Report((double)doneBytes / totalBytes);
        }

        RemoveStaleFiles(gcart, newManifest);
        SaveManifest(folder, newManifest);

        var now = DateTime.UtcNow;
        CachedCartridge item;
        lock (_gate)
        {
            var record = _database.Cartridges.FirstOrDefault(c => c.CartridgeId == cartridge.CartridgeId);
            if (record is null)
            {
                record = new CartridgeRecord { CartridgeId = cartridge.CartridgeId, FirstSeen = now };
                _database.Cartridges.Add(record);
            }

            record.GameName = cartridge.Game.Name;
            record.LastSeen = now;
            record.VirtualPath = result.VirtualPath ?? record.VirtualPath;
            _databaseStore.TrySave(_database);

            item = Build(cartridge, folder, record, newManifest.Version());
            _items = null;
        }

        _log.Info(Category, "Cartridge cached", ("cartridgeId", cartridge.CartridgeId), ("filesCopied", copied), ("files", result.Assets.Count));
        Changed?.Invoke(this, EventArgs.Empty);
        return item;
    }

    public IReadOnlyList<CachedCartridge> GetAll()
    {
        lock (_gate)
        {
            return _items ??= LoadAll();
        }
    }

    public CachedCartridge? Find(string cartridgeId) =>
        GetAll().FirstOrDefault(c => string.Equals(c.CartridgeId, cartridgeId, StringComparison.OrdinalIgnoreCase));

    public bool Remove(string cartridgeId)
    {
        bool removed;
        lock (_gate)
        {
            var folder = GetFolder(cartridgeId);
            removed = Directory.Exists(folder);
            if (removed)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.Warn(Category, "Could not delete cached cartridge files", ("cartridgeId", cartridgeId), ("error", ex.Message));
                    return false;
                }
            }

            if (_database.Cartridges.RemoveAll(c => string.Equals(c.CartridgeId, cartridgeId, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                removed = true;
                _databaseStore.TrySave(_database);
            }

            _items = null;
        }

        if (removed)
        {
            _log.Info(Category, "Cartridge removed from the collection", ("cartridgeId", cartridgeId));
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void RecordPlay(string cartridgeId)
    {
        lock (_gate)
        {
            var record = _database.Cartridges.FirstOrDefault(c => c.CartridgeId == cartridgeId);
            if (record is null)
                return;

            record.PlayCount++;
            record.LastPlayed = DateTime.UtcNow;
            _databaseStore.TrySave(_database);
            _items = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private string GetFolder(string cartridgeId) =>
        // The prefix avoids reserved device names such as "CON" or "NUL".
        Path.Combine(_paths.CartridgeCacheFolder, FolderPrefix + cartridgeId);

    private List<CachedCartridge> LoadAll()
    {
        var result = new List<CachedCartridge>();
        if (!Directory.Exists(_paths.CartridgeCacheFolder))
            return result;

        foreach (var folder in Directory.EnumerateDirectories(_paths.CartridgeCacheFolder, FolderPrefix + "*"))
        {
            try
            {
                var metadata = CartridgeLayout.GetMetadataPath(folder);
                if (!File.Exists(metadata))
                    continue;

                var parsed = CartridgeJsonParser.Parse(File.ReadAllBytes(metadata));
                if (!parsed.Success)
                {
                    _log.Warn(Category, "Ignoring unreadable cache entry", ("folder", folder));
                    continue;
                }

                var cartridge = parsed.Cartridge!;
                var record = _database.Cartridges.FirstOrDefault(c => c.CartridgeId == cartridge.CartridgeId)
                             ?? new CartridgeRecord { CartridgeId = cartridge.CartridgeId, FirstSeen = Directory.GetCreationTimeUtc(folder), LastSeen = File.GetLastWriteTimeUtc(metadata) };

                var item = Build(cartridge, folder, record, LoadManifest(folder).Version());
                if (File.Exists(item.BannerPath) && File.Exists(item.LabelPath) && File.Exists(item.LogoPath))
                    result.Add(item);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn(Category, "Ignoring cache entry", ("folder", folder), ("error", ex.Message));
            }
        }

        return result.OrderByDescending(c => c.LastSeenUtc).ToList();
    }

    private static CachedCartridge Build(Cartridge cartridge, string folder, CartridgeRecord record, string contentVersion)
    {
        var gcart = Path.Combine(folder, CartridgeLayout.FolderName);
        string Local(string relative) => PathSafety.Resolve(gcart, relative) ?? Path.Combine(gcart, "invalid");

        string? Optional(string? relative)
        {
            if (relative is null)
                return null;

            var path = Local(relative);
            return File.Exists(path) ? path : null;
        }

        return new CachedCartridge(
            cartridge,
            folder,
            Local(cartridge.Artwork.Banner),
            Local(cartridge.Artwork.Label),
            Local(cartridge.Artwork.Logo),
            Optional(cartridge.Artwork.Background),
            Optional(cartridge.Audio?.File),
            record.FirstSeen,
            record.LastSeen,
            record.PlayCount,
            record.LastPlayed,
            contentVersion) { VirtualPath = record.VirtualPath };
    }

    private static void RemoveStaleFiles(string gcart, CacheManifest manifest)
    {
        var keep = manifest.Files.Keys
            .Select(rel => PathSafety.Resolve(gcart, rel))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(gcart, "*", SearchOption.AllDirectories))
        {
            if (!keep.Contains(Path.GetFullPath(file)))
                File.Delete(file);
        }
    }

    private static CacheManifest LoadManifest(string folder)
    {
        try
        {
            var path = Path.Combine(folder, ManifestFileName);
            return File.Exists(path)
                ? JsonSerializer.Deserialize<CacheManifest>(File.ReadAllText(path), JsonFileStore<CacheManifest>.Options) ?? new CacheManifest()
                : new CacheManifest();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new CacheManifest();
        }
    }

    private static void SaveManifest(string folder, CacheManifest manifest) =>
        File.WriteAllText(Path.Combine(folder, ManifestFileName), JsonSerializer.Serialize(manifest, JsonFileStore<CacheManifest>.Options));
}

public sealed class CacheManifest
{
    public Dictionary<string, CacheManifestEntry> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Changes whenever any file of the cartridge changes (name, size or timestamp).</summary>
    public string Version()
    {
        var text = string.Join('\n', Files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
            .Select(f => $"{f.Key.ToLowerInvariant()}|{f.Value.Length}|{f.Value.LastWriteUtc.Ticks}"));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
    }
}

public sealed record CacheManifestEntry(long Length, DateTime LastWriteUtc);

/// <summary>Contents of <c>database\cartridges.json</c>. Optional: deleting it loses only statistics.</summary>
public sealed class CartridgeDatabase
{
    public List<CartridgeRecord> Cartridges { get; set; } = [];
}

public sealed class CartridgeRecord
{
    public string CartridgeId { get; set; } = "";

    public string? GameName { get; set; }

    public string? VirtualPath { get; set; }

    public DateTime FirstSeen { get; set; }

    public DateTime LastSeen { get; set; }

    public DateTime? LastPlayed { get; set; }

    public int PlayCount { get; set; }
}
