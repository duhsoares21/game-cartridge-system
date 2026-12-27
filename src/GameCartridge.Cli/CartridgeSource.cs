using GameCartridge.Core.Devices;
using GameCartridge.Core.Virtual;

namespace GameCartridge.Cli;

/// <summary>A cartridge named on the command line: a drive, a folder or a <c>.vcart</c> file (unpacked to a temp folder).</summary>
internal sealed class CartridgeSource : IDisposable
{
    private readonly bool _isTemporary;

    private CartridgeSource(string root, bool isTemporary)
    {
        Root = root;
        _isTemporary = isTemporary;
    }

    /// <summary>The folder containing <c>GCART</c>.</summary>
    public string Root { get; }

    /// <summary>Returns null, after explaining why, when a virtual cart cannot be opened.</summary>
    public static CartridgeSource? Open(string argument)
    {
        if (DriveName.Normalize(argument) is { } drive)
            return new CartridgeSource(DriveName.ToRootPath(drive), false);

        var path = Path.GetFullPath(argument);
        if (!VirtualCartFile.HasExtension(path) || Directory.Exists(path))
            return new CartridgeSource(path, false);

        var source = new CartridgeSource(Path.Combine(Path.GetTempPath(), "gcs-cli", Guid.NewGuid().ToString("N")), true);
        try
        {
            VirtualCartFile.Extract(path, source.Root);
            return source;
        }
        catch (Exception ex) when (VirtualCartCatalog.IsFileProblem(ex))
        {
            Console.Error.WriteLine($"Cannot open {path}: {ex.Message}");
            source.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        if (_isTemporary && Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }
}
