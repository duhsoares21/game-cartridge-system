using System.Diagnostics.CodeAnalysis;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Windows.Launchers;

namespace GameCartridge.Cli;

/// <summary><c>validate</c>, <c>inspect</c> and <c>list</c>: read-only commands for a drive or a virtual cartridge folder.</summary>
internal static class InspectCommands
{
    public const int ExitValid = 0;
    public const int ExitInvalid = 1;
    public const int ExitUnsupported = 2;
    public const int ExitIoError = 3;
    public const int ExitUsage = 64;

    public static async Task<int> ValidateAsync(string[] args)
    {
        if (!TryOpen(args, out var source, out var exitCode))
            return exitCode;

        using var opened = source;
        var root = source.Root;

        var result = await ReadAsync(root);
        PrintIssues(result);

        if (result.IsLoaded)
        {
            Console.WriteLine($"VALID  {result.Cartridge!.CartridgeId} — {result.Cartridge.Game.Name}");
            PrintBudget(result);
        }
        else
        {
            var (title, message) = CartridgeMessages.Describe(result.ErrorCode);
            Console.WriteLine($"{title}: {message}");
        }

        return ExitCodeFor(result);
    }

    public static async Task<int> InspectAsync(string[] args)
    {
        if (!TryOpen(args, out var source, out var exitCode))
            return exitCode;

        using var opened = source;
        var root = source.Root;

        var result = await ReadAsync(root);
        if (!result.IsLoaded)
        {
            PrintIssues(result);
            return ExitCodeFor(result);
        }

        var c = result.Cartridge!;
        Row("Cartridge ID", c.CartridgeId);
        Row("Format version", c.FormatVersion.ToString());
        Row("Game", c.Game.Name);
        Row("Description", c.Game.Description);
        Row("Developer", c.Game.Developer);
        Row("Publisher", c.Game.Publisher);
        Row("Release date", c.Game.ReleaseDate?.ToDisplayString());
        Row("Genre", c.Game.Genre);
        var launchers = new GameLauncherRegistry([new SteamLauncher(NullLog.Instance), new XboxLauncher(NullLog.Instance), new EpicLauncher(NullLog.Instance)]);
        for (var i = 0; i < c.Origins.Count; i++)
        {
            var availability = launchers.Resolve(c.Origins[i])?.CheckAvailability(c.Origins[i]).ToString() ?? "not supported";
            Row(i == 0 ? "Origin" : "", $"{Platforms.DisplayName(c.Origins[i].Type)}  id={c.Origins[i].Id}  [{availability} on this PC]");
        }
        Row("Banner", c.Artwork.Banner);
        Row("Label", c.Artwork.Label);
        Row("Logo", c.Artwork.Logo);
        Row("Background", c.Artwork.Background ?? "(none — default background)");
        Row("Audio", c.Audio is null ? "(none)" : $"{c.Audio.File}  mode={c.Audio.Mode.ToString().ToLowerInvariant()}  volume={c.Audio.Volume:0.##}");
        if (c.Appearance is { } a)
            Row("Appearance", $"primary={a.PrimaryColor ?? "-"} secondary={a.SecondaryColor ?? "-"} accent={a.AccentColor ?? "-"}");

        PrintIssues(result);
        return ExitValid;
    }

    public static async Task<int> ListAsync(string[] args)
    {
        if (!TryOpen(args, out var source, out var exitCode))
            return exitCode;

        using var opened = source;
        var root = source.Root;

        var folder = CartridgeLayout.GetFolder(root);
        if (!Directory.Exists(folder))
        {
            Console.WriteLine($"No {CartridgeLayout.FolderName} folder in {root}.");
            return ExitInvalid;
        }

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order())
        {
            var info = new FileInfo(file);
            total += info.Length;
            Console.WriteLine($"{info.Length,10:N0}  {Path.GetRelativePath(root, file)}");
        }

        Console.WriteLine($"{total,10:N0}  total");
        Console.WriteLine();
        return await InspectAsync(args);
    }

    private static async Task<CartridgeReadResult> ReadAsync(string root) =>
        await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(root, CancellationToken.None);

    private static bool TryOpen(string[] args, [NotNullWhen(true)] out CartridgeSource? source, out int exitCode)
    {
        source = null;
        exitCode = ExitUsage;
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Expected one argument: a drive (A:), a cartridge folder or a .vcart file.");
            return false;
        }

        source = CartridgeSource.Open(args[0]);
        exitCode = ExitInvalid;
        return source is not null;
    }

    private static int ExitCodeFor(CartridgeReadResult result) => result.Status switch
    {
        CartridgeStatus.Loaded => ExitValid,
        CartridgeStatus.Unsupported => ExitUnsupported,
        CartridgeStatus.Unavailable or CartridgeStatus.ReadError => ExitIoError,
        _ => ExitInvalid
    };

    private static void PrintIssues(CartridgeReadResult result)
    {
        foreach (var issue in result.Issues)
            Console.WriteLine($"  {(issue.Severity == IssueSeverity.Error ? "ERROR" : "warn ")} {issue.Code,-18} {issue.Field ?? ""} {issue.Message}");
    }

    private static void PrintBudget(CartridgeReadResult result)
    {
        const long floppy = 1_457_664; // Usable bytes on a FAT12 1.44 MB disk.
        var used = result.Assets.Sum(a => a.Length);
        Console.WriteLine($"Size   {used / 1024.0:0.0} KB of {floppy / 1024} KB ({100.0 * used / floppy:0}%)");
        if (used > floppy)
            Console.WriteLine("  warn  The files do not fit on a 1.44 MB floppy.");
    }

    private static void Row(string label, string? value)
    {
        if (value is not null)
            Console.WriteLine($"{label,-15} {value}");
    }
}
