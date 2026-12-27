using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GameCartridge.Core.Config;
using GameCartridge.Core.Devices;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Virtual;
using GameCartridge.Core.Writing;
using GameCartridge.Windows.Devices;
using GameCartridge.Windows.Launchers;
using GameCartridge.Writer.ViewModels;
using GameCartridge.Writer.Views;

namespace GameCartridge.Writer;

public partial class App : Application
{
    private TextLog? _log;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            WindowsPlatform.SuppressCriticalErrorDialogs();
            var paths = AppPaths.Default;
            _log = new TextLog(LogLevel.Debug, paths.LogsFolder, fileName: "writer");
            var config = new ConfigurationService(paths, _log).Current;
            var drives = new WindowsDriveSpace();

            var virtualCarts = new VirtualCartCatalog(config.GetVirtualCartsFolder(), Path.Combine(Path.GetTempPath(), "gcs-writer-virtual", Guid.NewGuid().ToString("N")), _log);
            _ = Task.Run(() => virtualCarts.RefreshAsync([])); // Known IDs, for numbering.

            var services = new WriterServices(
                _log,
                new TemplateStore(paths, _log),
                new CartridgeStager(_log),
                new CartridgeWriter(drives, _log),
                new CartridgeLibrary(paths, PhysicalFileSystem.Instance, _log),
                new GameLauncherRegistry([new SteamLauncher(_log), new XboxLauncher(_log), new EpicLauncher(_log), new DirectLauncher(paths, _log)]),
                () => ListDrives(config.Drives),
                Path.Combine(Path.GetTempPath(), "gcs-writer", Guid.NewGuid().ToString("N")),
                Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0",
                virtualCarts);

            var window = new MainWindow();
            var viewModel = new WriterViewModel(services, window);
            window.DataContext = viewModel;
            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) => Cleanup(services.StagingRoot, virtualCarts.CacheFolder);
            _log.Info("Writer", "Writer started", ("version", services.Version));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Removable drives plus the drives configured for the launcher.</summary>
    internal static IReadOnlyList<DriveOption> ListDrives(IEnumerable<string> configured)
    {
        var result = new List<DriveOption>();
        var names = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Removable)
            .Select(d => DriveName.Normalize(d.Name)!)
            .Concat(configured.Where(c => Directory.Exists(DriveName.ToRootPath(c)) || DriveInfo.GetDrives().Any(d => DriveName.Normalize(d.Name) == c)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order();

        foreach (var name in names)
        {
            string text;
            try
            {
                var info = new DriveInfo(name);
                text = info.IsReady
                    ? $"{name}  {(string.IsNullOrWhiteSpace(info.VolumeLabel) ? info.DriveType.ToString() : info.VolumeLabel)} · {info.TotalSize / 1024.0 / 1024.0:0.00} MB · {info.AvailableFreeSpace / 1024} KB free"
                    : $"{name}  no disk";
            }
            catch (Exception)
            {
                text = $"{name}  not ready";
            }

            result.Add(new DriveOption(name, text));
        }

        return result;
    }

    private void Cleanup(params string[] temporaryFolders)
    {
        foreach (var folder in temporaryFolders)
        {
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        _log?.Dispose();
    }
}
