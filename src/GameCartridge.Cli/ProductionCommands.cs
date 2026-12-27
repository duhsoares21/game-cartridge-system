using System.Diagnostics;
using System.Globalization;
using GameCartridge.Core.Devices;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Virtual;
using GameCartridge.Core.Writing;
using GameCartridge.Production;
using GameCartridge.Windows.Devices;

namespace GameCartridge.Cli;

/// <summary><c>create</c>, <c>write</c>, <c>label</c> and <c>preview</c>.</summary>
internal static class ProductionCommands
{
    /// <summary>
    /// gcartridge create --name "Cyberpunk 2077" --origin steam --id 1091500 [--origin epic --id Ginger]
    ///   --banner b.jpg --label l.jpg --logo logo.png [--background bg.jpg] [--sound s.mp3 --sound-mode bgm]
    ///   [--cartridge CP2077-001] [--accent #FCEE0A] [--description ...] --out ./Cyberpunk2077
    /// </summary>
    public static async Task<int> CreateAsync(string[] args)
    {
        var definition = new CartridgeDefinition();
        string? output = null;

        for (var i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");

            switch (args[i])
            {
                case "--name": definition.Name = Value(); break;
                case "--description": definition.Description = Value(); break;
                case "--developer": definition.Developer = Value(); break;
                case "--publisher": definition.Publisher = Value(); break;
                case "--release": definition.ReleaseDate = Value(); break;
                case "--genre": definition.Genre = Value(); break;
                case "--origin": definition.Origins.Add(new OriginEntry { Platform = Value() }); break;
                case "--id":
                    if (definition.Origins.Count == 0 || definition.Origins[^1].Id.Length > 0)
                        throw new ArgumentException("--id must follow an --origin.");
                    definition.Origins[^1].Id = Value();
                    break;
                case "--banner": definition.BannerPath = Path.GetFullPath(Value()); break;
                case "--label": definition.LabelPath = Path.GetFullPath(Value()); break;
                case "--logo": definition.LogoPath = Path.GetFullPath(Value()); break;
                case "--background": definition.BackgroundPath = Path.GetFullPath(Value()); break;
                case "--sound": definition.AudioPath = Path.GetFullPath(Value()); break;
                case "--sound-mode": definition.AudioMode = Value() == "bgm" ? AudioMode.Bgm : AudioMode.Sfx; break;
                case "--volume": definition.AudioVolume = double.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--cartridge": definition.CartridgeId = Value(); break;
                case "--accent": definition.AccentColor = Value(); break;
                case "--primary": definition.PrimaryColor = Value(); break;
                case "--secondary": definition.SecondaryColor = Value(); break;
                case "--out": output = Path.GetFullPath(Value()); break;
                default:
                    Console.Error.WriteLine($"Unknown option '{args[i]}'.");
                    return InspectCommands.ExitUsage;
            }
        }

        if (output is null || string.IsNullOrWhiteSpace(definition.Name))
        {
            Console.Error.WriteLine("create needs at least --name and --out.");
            return InspectCommands.ExitUsage;
        }

        if (string.IsNullOrWhiteSpace(definition.CartridgeId))
            definition.CartridgeId = CartridgeNumbering.Next(CartridgeNumbering.SuggestPrefix(definition.Name), []);

        var staged = await new CartridgeStager(NullLog.Instance).StageAsync(definition, output, CancellationToken.None);
        foreach (var issue in staged.Validation.Issues)
            Console.WriteLine($"  {(issue.Severity == IssueSeverity.Error ? "ERROR" : "warn ")} {issue.Field ?? ""} {issue.Message}");

        Console.WriteLine(staged.IsValid
            ? $"CREATED {definition.CartridgeId} in {output} ({staged.TotalBytes / 1024.0:0.0} KB)"
            : "The cartridge folder was created but is not valid yet.");
        return staged.IsValid ? InspectCommands.ExitValid : InspectCommands.ExitInvalid;
    }

    /// <summary>gcartridge write A:\ ./Cyberpunk2077 [--overwrite]</summary>
    public static async Task<int> WriteAsync(string[] args)
    {
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var overwrite = args.Contains("--overwrite");
        if (positional.Count != 2)
        {
            Console.Error.WriteLine("Usage: write <target A:> <cartridge folder | .vcart> [--overwrite]");
            return InspectCommands.ExitUsage;
        }

        var target = DriveName.Normalize(positional[0]) is { } drive ? DriveName.ToRootPath(drive) : Path.GetFullPath(positional[0]);
        using var opened = CartridgeSource.Open(positional[1]);
        if (opened is null)
            return InspectCommands.ExitInvalid;
        var source = opened.Root;

        // Same validation as the GUI Writer: read the folder, re-stage it into a clean temp folder.
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(source, CancellationToken.None);
        if (!read.IsLoaded)
        {
            foreach (var error in read.Errors)
                Console.WriteLine($"  ERROR {error.Field ?? ""} {error.Message}");
            return InspectCommands.ExitInvalid;
        }

        var staging = Path.Combine(Path.GetTempPath(), "gcs-write", Guid.NewGuid().ToString("N"));
        var staged = await new CartridgeStager(NullLog.Instance).StageAsync(
            CartridgeStager.FromCartridge(read.Cartridge!, CartridgeLayout.GetFolder(source)), staging, CancellationToken.None);

        var writer = new CartridgeWriter(DriveName.Normalize(positional[0]) is not null ? new WindowsDriveSpace() : FolderDriveSpace.Instance, NullLog.Instance);
        var preflight = writer.Preflight(staged, target);
        Console.WriteLine($"Cartridge {staged.Validation.Cartridge!.CartridgeId} — {staged.TotalBytes / 1024.0:0.0} KB → {target}");
        foreach (var problem in preflight.Problems)
            Console.WriteLine($"  ERROR {problem}");
        if (!preflight.CanWrite)
            return InspectCommands.ExitInvalid;

        if (preflight.NeedsOverwriteConfirmation && !overwrite)
        {
            Console.WriteLine($"  {(preflight.ExistingCartridgeId is { } id ? $"Cartridge {id} already exists" : "A GCART folder already exists")} on {target}. Re-run with --overwrite to replace it.");
            return InspectCommands.ExitInvalid;
        }

        var result = await writer.WriteAsync(staged, target, overwrite, new ConsoleProgress(), CancellationToken.None);
        Console.WriteLine();
        Console.WriteLine(result.Success ? $"COMPLETE  {result.Message}" : $"FAILED    {result.Message}");
        Directory.Delete(staging, true);
        return result.Success ? InspectCommands.ExitValid : InspectCommands.ExitIoError;
    }

    /// <summary>gcartridge pack ./Cyberpunk2077|A: [--out "Cyberpunk 2077.vcart"] [--overwrite]</summary>
    public static async Task<int> PackAsync(string[] args)
    {
        string? input = null, output = null;
        var overwrite = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length)
                output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--overwrite")
                overwrite = true;
            else
                input = args[i];
        }

        if (input is null || (output is not null && !VirtualCartFile.HasExtension(output)))
        {
            Console.Error.WriteLine("Usage: pack <cartridge folder | A:> [--out <file.vcart>] [--overwrite]");
            return InspectCommands.ExitUsage;
        }

        using var source = CartridgeSource.Open(input);
        if (source is null)
            return InspectCommands.ExitInvalid;

        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(source.Root, CancellationToken.None);
        output ??= Path.Combine(Directory.GetCurrentDirectory(), (read.Cartridge?.CartridgeId ?? "cartridge") + VirtualCartFile.Extension);
        if (read.IsLoaded && File.Exists(output) && !overwrite)
        {
            Console.Error.WriteLine($"{output} already exists. Re-run with --overwrite to replace it.");
            return InspectCommands.ExitInvalid;
        }

        try
        {
            var result = await VirtualCartBuilder.BuildAsync(source.Root, output, NullLog.Instance);
            foreach (var error in result.Errors)
                Console.WriteLine($"  ERROR {error.Field ?? ""} {error.Message}");
            if (!result.IsLoaded)
                return InspectCommands.ExitInvalid;
        }
        catch (Exception ex) when (VirtualCartCatalog.IsFileProblem(ex))
        {
            Console.Error.WriteLine(ex.Message);
            return InspectCommands.ExitIoError;
        }

        Console.WriteLine($"PACKED {output} ({new FileInfo(output).Length / 1024.0:0.0} KB)");
        return InspectCommands.ExitValid;
    }

    /// <summary>gcartridge label ./Cyberpunk2077|A: [--out ./labels] [--dpi 600]</summary>
    public static async Task<int> LabelAsync(string[] args)
    {
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        string? output = null;
        var dpi = 600;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length)
                output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--dpi" && i + 1 < args.Length)
                dpi = Math.Clamp(int.Parse(args[++i], CultureInfo.InvariantCulture), 150, 1200);
        }

        positional.RemoveAll(p => p == output || p == dpi.ToString(CultureInfo.InvariantCulture));
        if (positional.Count < 1)
        {
            Console.Error.WriteLine("Usage: label <cartridge folder | A: | .vcart> [--out folder] [--dpi 600]");
            return InspectCommands.ExitUsage;
        }

        using var opened = CartridgeSource.Open(positional[0]);
        if (opened is null)
            return InspectCommands.ExitInvalid;
        var root = opened.Root;
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(root, CancellationToken.None);
        if (!read.IsLoaded)
        {
            Console.WriteLine("The cartridge is not valid; run validate for details.");
            return InspectCommands.ExitInvalid;
        }

        var cartridge = read.Cartridge!;
        output ??= Path.Combine(Directory.GetCurrentDirectory(), "labels", cartridge.CartridgeId);
        var content = new LabelContent(
            cartridge.Game.Name,
            string.Join(" · ", cartridge.Origins.Select(o => Platforms.DisplayName(o.Type))),
            cartridge.CartridgeId,
            CartridgeNumbering.NumberOf(cartridge.CartridgeId),
            read.GetAsset(CartridgeAssetKind.Label)?.FullPath,
            cartridge.Appearance?.AccentColor);

        foreach (var file in LabelExporter.Export(content, output, dpi))
            Console.WriteLine(file);
        Console.WriteLine("Print the PDF at 100% scale (disable 'fit to page'), test on plain paper first.");
        return InspectCommands.ExitValid;
    }

    /// <summary>gcartridge preview ./Cyberpunk2077 — opens the launcher in preview mode, no media needed.</summary>
    public static int Preview(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: preview <cartridge folder>");
            return InspectCommands.ExitUsage;
        }

        var launcher = Path.Combine(AppContext.BaseDirectory, "GameCartridge.exe");
        if (!File.Exists(launcher))
        {
            Console.Error.WriteLine($"GameCartridge.exe was not found next to the CLI ({AppContext.BaseDirectory}).");
            return InspectCommands.ExitIoError;
        }

        Process.Start(new ProcessStartInfo(launcher) { ArgumentList = { "--preview", Path.GetFullPath(args[0]) }, UseShellExecute = false });
        return InspectCommands.ExitValid;
    }

    private sealed class ConsoleProgress : IProgress<WriteProgress>
    {
        public void Report(WriteProgress value) =>
            Console.Write($"\r  {value.Step,-10} {value.Fraction,4:P0}  {value.File ?? "",-40}");
    }
}
