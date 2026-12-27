using System.Buffers.Binary;
using System.IO.Compression;
using GameCartridge.Core.Format;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Virtual;

/// <summary>
/// The virtual cart file (<c>.vcart</c>, GCS Virtual Cart Format v1): one file holding the same <c>GCART</c>
/// structure as a floppy.
/// <code>
/// ICO image         the cart's own floppy icon (Explorer reads it because the file starts as a valid .ico)
/// "GCSVCART"        8 bytes
/// uint32 LE         format version (1)
/// uint32 LE         ZIP length
/// ZIP               GCART/cartridge.json + the files it references
/// </code>
/// </summary>
public static class VirtualCartFile
{
    public const string Extension = ".vcart";
    public const int FormatVersion = 1;

    /// <summary>Upper bound for a whole file; valid carts (six assets of up to 3 MB) stay well below.</summary>
    public const long MaxFileBytes = 32 * 1024 * 1024;

    private const int MaxEntries = 32;
    private const int HeaderLength = 16;
    private const string EntryPrefix = CartridgeLayout.FolderName + "/";

    private static ReadOnlySpan<byte> Magic => "GCSVCART"u8;

    public static bool HasExtension(string? path) =>
        path is not null && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The cart file passed on a command line (what Explorer does on double-click), or null.</summary>
    public static string? FindArgument(IEnumerable<string> args) =>
        args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal) && HasExtension(a)) is { } file ? Path.GetFullPath(file) : null;

    /// <summary>Writes a valid cartridge as a virtual cart. The target is replaced only once the new file is complete.</summary>
    public static void Write(string path, CartridgeReadResult cartridge, byte[] icon)
    {
        if (!cartridge.IsLoaded)
            throw new ArgumentException("Only valid cartridges can be saved as virtual carts.", nameof(cartridge));
        if (IconLength(icon) != icon.Length)
            throw new ArgumentException("The icon is not a well-formed ICO image.", nameof(icon));

        using var zipStream = new MemoryStream();
        using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var asset in cartridge.Assets.DistinctBy(a => a.RelativePath, StringComparer.OrdinalIgnoreCase))
                zip.CreateEntryFromFile(asset.FullPath, EntryPrefix + asset.RelativePath.Replace('\\', '/'), CompressionLevel.Optimal);
        }

        Span<byte> header = stackalloc byte[HeaderLength];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], (uint)zipStream.Length);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(icon);
                file.Write(header);
                zipStream.WriteTo(file);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Unpacks the cart to <c>&lt;root&gt;\GCART</c>. The content is not trusted: only safe relative paths inside
    /// <c>GCART</c>, with the size limits of a cartridge, are written.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a virtual cart, is damaged, or breaks a limit.</exception>
    /// <exception cref="NotSupportedException">The cart was made for a newer format version.</exception>
    public static void Extract(string path, string root)
    {
        byte[] data;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            if (file.Length > MaxFileBytes)
                throw new InvalidDataException("The file is too large to be a virtual cart.");
            data = new byte[file.Length];
            file.ReadExactly(data);
        }

        var start = IconLength(data);
        if (start < 0 || data.Length - start < HeaderLength || !data.AsSpan(start, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("The file is not a virtual cart.");

        var version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start + 8));
        if (version != FormatVersion)
            throw new NotSupportedException($"Virtual cart format {version} is not supported.");

        var length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start + 12));
        if (length > data.Length - start - HeaderLength)
            throw new InvalidDataException("The virtual cart is incomplete.");

        var gcart = CartridgeLayout.GetFolder(root);
        Directory.CreateDirectory(gcart);

        using var zip = new ZipArchive(new MemoryStream(data, start + HeaderLength, (int)length, writable: false), ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("The virtual cart has too many files.");

        foreach (var entry in zip.Entries)
        {
            var target = entry.FullName.StartsWith(EntryPrefix, StringComparison.Ordinal)
                ? PathSafety.Resolve(gcart, entry.FullName[EntryPrefix.Length..])
                : null;
            if (target is null)
                throw new InvalidDataException($"Unsafe path in the virtual cart: '{entry.FullName}'.");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var source = entry.Open())
            using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                CopyLimited(source, output, CartridgeLayout.MaxAssetBytes);
            File.SetLastWriteTimeUtc(target, entry.LastWriteTime.UtcDateTime);
        }
    }

    /// <summary>Limits the real unpacked size; the size declared in the ZIP is not trusted.</summary>
    private static void CopyLimited(Stream source, Stream target, long limit)
    {
        var buffer = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            total += read;
            if (total > limit)
                throw new InvalidDataException("A file in the virtual cart is too large.");
            target.Write(buffer, 0, read);
        }
    }

    /// <summary>Length of the ICO image at the start of <paramref name="data"/> (end of its last picture), or -1.</summary>
    private static long IconEnd(ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x0001_0000)
            return -1;

        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        long end = 6 + 16 * count;
        if (count == 0 || end > data.Length)
            return -1;

        for (var i = 0; i < count; i++)
        {
            var entry = data.Slice(6 + 16 * i, 16);
            end = Math.Max(end, (long)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]) + BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]));
        }

        return end <= data.Length ? end : -1;
    }

    private static int IconLength(ReadOnlySpan<byte> data) => (int)IconEnd(data);
}
