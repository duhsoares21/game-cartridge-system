using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using GameCartridge.Core.Audio;
using GameCartridge.Core.Config;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Core.Virtual;
using GameCartridge.Launcher.Infrastructure;
using GameCartridge.Launcher.ViewModels;
using GameCartridge.Launcher.Views;
using GameCartridge.Windows.Audio;
using GameCartridge.Windows.Devices;
using GameCartridge.Windows.Launchers;
using GameCartridge.Windows.Shell;

namespace GameCartridge.Launcher;

public partial class App : Application
{
    private const string Category = "App";

    private TextLog? _log;
    private ConfigurationService? _config;
    private CartridgeSessionManager? _sessions;
    private ISoundPlayer? _sound;
    private AutoPlayBlocker? _autoPlay;
    private VirtualCartCatalog? _virtualCarts;
    private MainWindowViewModel? _viewModel;
    private MainWindow? _window;
    private bool _shuttingDown;
    private bool _isPreview;

    public static string[] StartupArgs { get; set; } = [];

    public static SingleInstance? Instance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = Compose();
            _viewModel = new MainWindowViewModel(services);
            _window = new MainWindow(_viewModel, _config!.Current, services.Log);
            _viewModel.Attach(_window);
            _window.ExitRequested += (_, _) => Shutdown(desktop);

            var startInTray = StartupArgs.Contains(AutoStart.TrayArgument) && _config.Current.Startup.MinimizeToTray;
            if (!startInTray)
                _window.Show();

            _viewModel.Start();
            if (_isPreview)
            {
                _window.Title += " — Preview";
                _viewModel.Toast.Show("PREVIEW MODE", "This is a preview of a cartridge folder. Play shows the launch screen but does not start the game.");
            }

            if (!_isPreview && VirtualCartFile.FindArgument(StartupArgs) is { } cart)
                _viewModel.OpenVirtualCart(cart);

            Instance?.ListenForActivation(file => Dispatcher.UIThread.Post(() =>
            {
                _window.BringToFront();
                if (VirtualCartFile.HasExtension(file))
                    _viewModel.OpenVirtualCart(file!);
            }));
            desktop.ShutdownRequested += (_, _) => Cleanup();

            services.Log.Info(Category, "Launcher started", ("version", services.Version), ("drives", string.Join(",", _config.Current.Drives)), ("tray", startInTray));
        }

        base.OnFrameworkInitializationCompleted();
    }

    private AppServices Compose()
    {
        WindowsPlatform.SuppressCriticalErrorDialogs();

        var paths = AppPaths.Default;
        var verbose = StartupArgs.Contains("--verbose");
        _log = new TextLog(verbose ? LogLevel.Trace : LogLevel.Debug, paths.LogsFolder);
        var log = _log;

        _config = new ConfigurationService(paths, log);
        var config = _config.Current;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        var preview = PreviewMode.GetFolder(StartupArgs);
        _isPreview = preview is not null;
        if (preview is not null)
        {
            // Preview never touches the real collection, settings or login startup.
            config.Startup.MinimizeToTray = false;
            config.Drives = [PreviewMode.Drive];
        }

        var fileSystem = PhysicalFileSystem.Instance;
        var libraryPaths = preview is null ? paths : new AppPaths(Path.Combine(Path.GetTempPath(), "gcs-preview", Guid.NewGuid().ToString("N")));
        var library = new CartridgeLibrary(libraryPaths, fileSystem, log);
        var reader = new CartridgeReader(fileSystem, log);
        var dispatcher = new AvaloniaUiDispatcher();

        if (preview is not null)
        {
            var devices = new PreviewMode.Devices(preview);
            _sessions = new CartridgeSessionManager(devices, devices, reader, library, fileSystem, dispatcher, () => config.Drives, log,
                resolveRoot: devices.ResolveRoot);
        }
        else
        {
            _virtualCarts = new VirtualCartCatalog(config.GetVirtualCartsFolder(), paths.VirtualCartCacheFolder, log);
            _virtualCarts.Watch();
            _sessions = new CartridgeSessionManager(
                new WindowsDeviceMonitor(log), new WindowsDriveInventory(), reader, library, fileSystem,
                dispatcher, () => config.Drives, log, unpackVirtualCart: _virtualCarts.Unpack);
        }

        IGameLauncher[] stores = [new SteamLauncher(log), new XboxLauncher(log), new EpicLauncher(log), new DirectLauncher(paths, log)];
        var launchers = new GameLauncherRegistry(preview is null ? stores : stores.Select(s => (IGameLauncher)new PreviewMode.DryRunLauncher(s)));
        var launch = new LaunchSession(launchers, library, dispatcher, log,
            () => TimeSpan.FromSeconds(config.Launch.CountdownSeconds),
            () => TimeSpan.FromSeconds(config.Launch.StartTimeoutSeconds));

        if (preview is null)
        {
            // Checked on every insertion, so the Settings switch applies immediately.
            _autoPlay = new AutoPlayBlocker(drive => config.SuppressAutoPlay && config.Drives.Contains(drive, StringComparer.OrdinalIgnoreCase), log);
            _autoPlay.Register();
            WatchForExplorerWindows(_sessions, config, log);
        }

        _sound = new WindowsSoundPlayer(log);
        var audio = new CartridgeAudioController(_sound, () => config.Audio, log);
        var notifier = new WindowsNotifier(new ToastNotifier(log, "Game Cartridge System", ExtractIcon(paths, log)));

        if (preview is null && Environment.ProcessPath is { } exe)
        {
            AutoStart.Apply(config.Startup.LaunchAtLogin, exe, log);
            VirtualCartShell.Register(exe, log);
        }

        return new AppServices(config, log, library, _sessions, launchers, launch, audio, notifier, version, new DirectGamesStore(paths, log), _virtualCarts);
    }

    /// <summary>
    /// Disk-image tools may open Explorer on the drive themselves (not through AutoPlay). After each new
    /// insertion in a cartridge drive, Explorer windows on that drive are closed during a short, bounded period.
    /// </summary>
    private static void WatchForExplorerWindows(CartridgeSessionManager sessions, AppConfig config, ILog log)
    {
        TimeSpan[] checks = [TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(900), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(7)];
        var closer = new ExplorerWindowCloser(log);
        var seen = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        sessions.SlotsChanged += (_, slots) =>
        {
            foreach (var slot in slots.Where(s => !s.IsVirtual))
            {
                if (seen.TryGetValue(slot.Drive, out var insertion) && insertion == slot.InsertionId)
                    continue;

                seen[slot.Drive] = slot.InsertionId;
                if (!config.SuppressAutoPlay)
                    continue;

                var drive = slot.Drive;
                foreach (var delay in checks)
                    DispatcherTimer.RunOnce(() => closer.CloseWindowsOn(drive), delay);
            }

            foreach (var gone in seen.Keys.Where(d => slots.All(s => s.Drive != d)).ToList())
                seen.Remove(gone);
        };
    }

    private static string? ExtractIcon(AppPaths paths, ILog log)
    {
        try
        {
            var target = Path.Combine(paths.Root, "app-icon.png");
            Directory.CreateDirectory(paths.Root);
            using var source = AssetLoader.Open(new Uri("avares://GameCartridge/Assets/app-icon.png"));
            using var file = File.Create(target);
            source.CopyTo(file);
            return target;
        }
        catch (Exception ex)
        {
            log.Warn(Category, "Could not extract the notification icon", ("error", ex.Message));
            return null;
        }
    }

    private void Shutdown(IClassicDesktopStyleApplicationLifetime desktop)
    {
        Cleanup();
        desktop.Shutdown();
    }

    /// <summary>SPEC-004 §10: unregister notifications, cancel work, stop audio, close UI, flush logs.</summary>
    private void Cleanup()
    {
        if (_shuttingDown)
            return;

        _shuttingDown = true;
        _log?.Info(Category, "Launcher shutting down");
        _autoPlay?.Dispose();
        _sessions?.Dispose();
        _virtualCarts?.Dispose();
        _sound?.Dispose();
        _viewModel?.Dispose();
        _window?.SaveWindowSize();
        if (!_isPreview)
            _config?.Save();
        _window?.CloseForExit();
        _log?.Dispose();
    }

    // ---- tray ----

    private void OnTrayClicked(object? sender, EventArgs e) => _window?.BringToFront();

    private void OnTrayOpen(object? sender, EventArgs e) => _window?.BringToFront();

    private void OnTraySettings(object? sender, EventArgs e)
    {
        if (_window is null || _config is null)
            return;

        _window.BringToFront();
        var settings = new SettingsWindow();
        settings.DataContext = new SettingsViewModel(_config.Current, ApplySettings, settings.Close);
        settings.ShowDialog(_window);
    }

    private void ApplySettings()
    {
        var config = _config!.Current;
        if (!_isPreview)
            _config.Save();
        if (!_isPreview && Environment.ProcessPath is { } exe)
            AutoStart.Apply(config.Startup.LaunchAtLogin, exe, _log!);
        if (_window is not null)
            _window.Topmost = config.Ui.AlwaysOnTop;
        _log?.Info(Category, "Settings saved", ("drives", string.Join(",", config.Drives)));
        _sessions?.RequestScan();
    }

    private void OnTrayWriter(object? sender, EventArgs e)
    {
        if (_window is null || _window.OpenWriter())
            return;

        _viewModel?.ShowWriterNotFound();
        _window.BringToFront();
    }

    private void OnTrayReadCartridge(object? sender, EventArgs e)
    {
        _window?.BringToFront();
        _viewModel?.ReadCartridgeCommand.Execute(null);
    }

    private void OnTrayExit(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Shutdown(desktop);
    }

    private sealed class WindowsNotifier(ToastNotifier toast) : INotifier
    {
        public bool Show(string title, string message) => toast.Show(title, message);
    }
}
