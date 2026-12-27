using System.Security.Cryptography;
using System.Text;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Virtual;

/// <summary>A readable virtual cart file. <see cref="Cartridge"/> points at the unpacked copy of its artwork.</summary>
public sealed record VirtualCart(string Path, CachedCartridge Cartridge);

/// <summary>
/// Finds the virtual carts of this PC (the virtual carts folder plus carts opened from elsewhere) and unpacks
/// them to a local cache. The folder is watched with change notifications — no polling.
/// </summary>
public sealed class VirtualCartCatalog : IDisposable
{
    private const string Category = "VirtualCarts";

    private readonly ILog _log;
    private readonly CartridgeReader _reader;
    private readonly object _gate = new();
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VirtualCart> _read = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private FileSystemWatcher? _watcher;

    public VirtualCartCatalog(string folder, string cacheFolder, ILog log)
    {
        Folder = folder;
        CacheFolder = cacheFolder;
        _log = log;
        _reader = new CartridgeReader(PhysicalFileSystem.Instance, log);
    }

    /// <summary>Raised (on any thread, possibly several times in a row) when files in the folder change.</summary>
    public event EventHandler? Changed;

    /// <summary>Where virtual carts are created and looked for (subfolders included).</summary>
    public string Folder { get; }

    /// <summary>Where the carts are unpacked. Each process that runs at the same time needs its own.</summary>
    public string CacheFolder { get; }

    /// <summary>Result of the last <see cref="RefreshAsync"/>.</summary>
    public IReadOnlyList<VirtualCart> Items { get; private set; } = [];

    /// <summary>Creates the folder if needed and starts raising <see cref="Changed"/>.</summary>
    public void Watch()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            _watcher = new FileSystemWatcher(Folder, "*" + VirtualCartFile.Extension) { IncludeSubdirectories = true };
            FileSystemEventHandler changed = (_, _) => Changed?.Invoke(this, EventArgs.Empty);
            _watcher.Created += changed;
            _watcher.Changed += changed;
            _watcher.Deleted += changed;
            _watcher.Renamed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log.Warn(Category, "Cannot watch the virtual carts folder", ("folder", Folder), ("error", ex.Message));
        }
    }

    /// <summary>
    /// Unpacks a cart (once per file version) and returns the root containing its <c>GCART</c> folder.
    /// Throws what <see cref="VirtualCartFile.Extract"/> throws.
    /// </summary>
    public string Unpack(string path)
    {
        path = Path.GetFullPath(path);
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("The virtual cart file was not found.", path);

        var root = Path.Combine(CacheFolder, Hash($"{path.ToUpperInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"));
        lock (_gate)
        {
            _used.Add(root);
            if (Directory.Exists(root))
                return root;

            var temp = root + ".tmp";
            try
            {
                if (Directory.Exists(temp))
                    Directory.Delete(temp, recursive: true);
                VirtualCartFile.Extract(path, temp);
                Directory.Move(temp, root);
            }
            catch
            {
                TryDelete(temp);
                throw;
            }
        }

        return root;
    }

    /// <summary>Lists every readable cart in the folder and in <paramref name="otherPaths"/>.</summary>
    public async Task<IReadOnlyList<VirtualCart>> RefreshAsync(IEnumerable<string> otherPaths)
    {
        await _refresh.WaitAsync();
        try
        {
            var items = new List<VirtualCart>();
            foreach (var path in FindFiles().Concat(otherPaths.Where(File.Exists).Select(Path.GetFullPath)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var root = Unpack(path);
                    if (!_read.TryGetValue(root, out var item))
                    {
                        var result = await _reader.ReadAsync(root, CancellationToken.None);
                        if (!result.IsLoaded)
                        {
                            _log.Warn(Category, "Ignoring invalid virtual cart", ("file", path), ("issues", string.Join(" | ", result.Errors)));
                            continue;
                        }

                        _read[root] = item = new VirtualCart(path, ToCached(path, root, result));
                    }

                    items.Add(item);
                }
                catch (Exception ex) when (IsFileProblem(ex))
                {
                    _log.Warn(Category, "Ignoring unreadable virtual cart", ("file", path), ("error", ex.Message));
                }
            }

            RemoveUnusedCache();
            return Items = items;
        }
        finally
        {
            _refresh.Release();
        }
    }

    /// <summary>
    /// File for a cartridge in <see cref="Folder"/>: the game name, or the name plus the cartridge ID when another
    /// cartridge already uses that name. The file may exist only if it holds the same cartridge.
    /// </summary>
    public string GetPathFor(string gameName, string cartridgeId)
    {
        var name = string.Concat(gameName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c));
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
        if (name.Length > 80)
            name = name[..80].TrimEnd();

        var path = Path.Combine(Folder, (name.Length == 0 ? cartridgeId : name) + VirtualCartFile.Extension);
        return !File.Exists(path) || string.Equals(ReadId(path), cartridgeId, StringComparison.OrdinalIgnoreCase)
            ? path
            : Path.Combine(Folder, $"{name} ({cartridgeId}){VirtualCartFile.Extension}");
    }

    public void Dispose() => _watcher?.Dispose();

    /// <summary>Errors caused by the cart file itself, as opposed to bugs.</summary>
    public static bool IsFileProblem(Exception ex) =>
        ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException;

    private string? ReadId(string path)
    {
        try
        {
            return CartridgeJsonParser.Parse(File.ReadAllBytes(CartridgeLayout.GetMetadataPath(Unpack(path)))).Cartridge?.CartridgeId;
        }
        catch (Exception ex) when (IsFileProblem(ex))
        {
            return null;
        }
    }

    private IEnumerable<string> FindFiles()
    {
        try
        {
            return Directory.Exists(Folder)
                ? Directory.GetFiles(Folder, "*" + VirtualCartFile.Extension, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn(Category, "Cannot list the virtual carts folder", ("folder", Folder), ("error", ex.Message));
            return [];
        }
    }

    private static CachedCartridge ToCached(string path, string root, CartridgeReadResult result)
    {
        string? Asset(CartridgeAssetKind kind) => result.GetAsset(kind)?.FullPath;
        var written = File.GetLastWriteTimeUtc(path);
        return new CachedCartridge(result.Cartridge!, root, Asset(CartridgeAssetKind.Banner)!, Asset(CartridgeAssetKind.Label)!,
            Asset(CartridgeAssetKind.Logo)!, Asset(CartridgeAssetKind.Background), Asset(CartridgeAssetKind.Audio), written, written, 0,
            ContentVersion: Path.GetFileName(root)) { VirtualPath = path };
    }

    /// <summary>Deletes unpacked copies left by earlier runs. Copies handed out by this process may be in use.</summary>
    private void RemoveUnusedCache()
    {
        if (!Directory.Exists(CacheFolder))
            return;

        lock (_gate)
        {
            foreach (var folder in Directory.GetDirectories(CacheFolder).Where(f => !_used.Contains(f)))
                TryDelete(folder);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
}
