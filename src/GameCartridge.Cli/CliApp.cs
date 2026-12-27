using GameCartridge.Core.Devices;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Windows.Devices;
using GameCartridge.Windows.Launchers;

namespace GameCartridge.Cli;

internal static class CliApp
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        WindowsPlatform.SuppressCriticalErrorDialogs();

        return args[0].ToLowerInvariant() switch
        {
            "watch" => await WatchCommand.RunAsync(args[1..]),
            "validate" => await InspectCommands.ValidateAsync(args[1..]),
            "inspect" => await InspectCommands.InspectAsync(args[1..]),
            "list" => await InspectCommands.ListAsync(args[1..]),
            "create" => await ProductionCommands.CreateAsync(args[1..]),
            "write" => await ProductionCommands.WriteAsync(args[1..]),
            "pack" => await ProductionCommands.PackAsync(args[1..]),
            "label" => await ProductionCommands.LabelAsync(args[1..]),
            "preview" => ProductionCommands.Preview(args[1..]),
            _ => Unknown(args[0])
        };
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unknown command '{command}'.");
        PrintUsage();
        return 64;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            Game Cartridge System CLI

            Usage:
              GameCartridge.Cli create --name <game> --origin <steam|xbox|epic|direct> --id <id> [--origin .. --id ..]
                  --banner <file> --label <file> --logo <file> [--background <file>] [--sound <file> --sound-mode sfx|bgm]
                  [--cartridge <ID>] [--accent #RRGGBB] [--description ..] [--release YYYY-MM-DD] --out <folder>
                  Builds and validates a virtual cartridge folder.
              GameCartridge.Cli write <A:> <folder | file.vcart> [--overwrite]
                  Writes a cartridge folder to a disk and verifies every file (same checks as the Writer).
              GameCartridge.Cli pack <folder | A:> [--out <file.vcart>] [--overwrite]
                  Saves a cartridge as a virtual cart: one file with its own icon, opened with a double-click.
              GameCartridge.Cli label <folder | A: | file.vcart> [--out <folder>] [--dpi 600]
                  Renders print-ready front and spine labels (PNG + PDF with crop marks).
              GameCartridge.Cli preview <folder>
                  Opens the launcher showing the cartridge, without physical media.
              GameCartridge.Cli validate <A: | folder | file.vcart>
                  Validates a cartridge. Exit codes: 0 valid, 1 invalid, 2 unsupported, 3 I/O error.
              GameCartridge.Cli inspect <A: | folder | file.vcart>
                  Prints the cartridge metadata.
              GameCartridge.Cli list <A: | folder | file.vcart>
                  Lists the GCART files with sizes, then the metadata.
              GameCartridge.Cli watch [--drives A:,B:] [--launch] [--verbose]
                  Listens for cartridge insertion/removal (no polling) and prints what it reads.
                  --launch   launch the game (Steam, Xbox or Epic) when a valid cartridge is inserted.
            """);
    }
}

internal static class WatchCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        var drives = new HashSet<string>(["A:", "B:"], StringComparer.OrdinalIgnoreCase);
        var launch = false;
        var level = LogLevel.Information;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--drives" when i + 1 < args.Length:
                    drives = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(DriveName.Normalize).OfType<string>()
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    break;
                case "--launch":
                    launch = true;
                    break;
                case "--verbose":
                    level = LogLevel.Trace;
                    break;
                default:
                    Console.Error.WriteLine($"Unknown option '{args[i]}'.");
                    return 64;
            }
        }

        using var log = new TextLog(level, null, Console.WriteLine);
        var reader = new CartridgeReader(PhysicalFileSystem.Instance, log);
        var registry = new GameLauncherRegistry([new SteamLauncher(log), new XboxLauncher(log), new EpicLauncher(log)]);
        var inventory = new WindowsDriveInventory();
        var gate = new SemaphoreSlim(1, 1);

        async Task InspectAsync(string drive, DeviceEventSource source)
        {
            if (!drives.Contains(drive))
            {
                log.Trace("Watch", "Ignored drive (not configured)", ("drive", drive), ("source", source));
                return;
            }

            await gate.WaitAsync();
            try
            {
                log.Info("Watch", "Media arrived", ("drive", drive), ("source", source));
                var result = await reader.ReadAsync(DriveName.ToRootPath(drive), CancellationToken.None);
                if (!result.IsLoaded)
                {
                    var (title, message) = CartridgeMessages.Describe(result.ErrorCode);
                    log.Warn("Watch", title, ("drive", drive), ("message", message), ("detail", string.Join(" | ", result.Errors)));
                    return;
                }

                var cartridge = result.Cartridge!;
                log.Info("Watch", "Cartridge loaded", ("drive", drive), ("cartridgeId", cartridge.CartridgeId),
                    ("game", cartridge.Game.Name), ("origins", string.Join(",", cartridge.Origins.Select(o => $"{o.Type}:{o.Id}"))));

                if (!launch)
                    return;

                foreach (var origin in cartridge.Origins)
                {
                    var launcher = registry.Resolve(origin);
                    if (launcher is null)
                        continue;

                    var availability = launcher.CheckAvailability(origin);
                    log.Info("Watch", "Origin availability", ("origin", origin.Type), ("availability", availability));
                    if (!launcher.CanLaunch(origin))
                        continue;

                    var launchResult = await launcher.LaunchAsync(origin, CancellationToken.None);
                    log.Info("Watch", "Launch result", ("success", launchResult.Success), ("code", launchResult.ErrorCode), ("message", launchResult.Message));
                    return;
                }

                log.Warn("Watch", "No launchable origin for this cartridge", ("cartridgeId", cartridge.CartridgeId));
            }
            finally
            {
                gate.Release();
            }
        }

        using var monitor = new WindowsDeviceMonitor(log);
        monitor.DeviceArrived += (_, e) => _ = InspectAsync(e.Drive, e.Source);
        monitor.DeviceRemoved += (_, e) =>
        {
            if (drives.Contains(e.Drive))
                log.Info("Watch", "Media removed", ("drive", e.Drive), ("source", e.Source));
        };
        monitor.Start();

        log.Info("Watch", "Watching for cartridges. Press Ctrl+C to stop.", ("drives", string.Join(",", drives)));

        // One-time startup scan: a cartridge may already be inserted.
        foreach (var drive in inventory.GetDrives().Where(drives.Contains).Where(inventory.IsReady))
            await InspectAsync(drive, DeviceEventSource.StartupScan);

        var exit = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            exit.TrySetResult();
        };

        await exit.Task;
        monitor.Stop();
        return 0;
    }
}
