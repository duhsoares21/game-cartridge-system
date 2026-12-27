using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using GameCartridge.Core.Audio;
using GameCartridge.Core.Config;
using GameCartridge.Core.Devices;
using GameCartridge.Core.IO;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Launcher;
using GameCartridge.Launcher.Infrastructure;
using GameCartridge.Launcher.ViewModels;
using GameCartridge.Launcher.Views;

// Renders the launcher screens to PNG files without a display, a floppy drive or a store.
//   GameCartridge.UiSnapshots <samples-folder> <output-folder>
// <samples-folder> contains virtual cartridges: <name>\GCART\cartridge.json ...

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: GameCartridge.UiSnapshots <samples-folder> <output-folder>");
    return 64;
}

var samples = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var log = new TextLog(LogLevel.Warning, null, Console.WriteLine);
var paths = new AppPaths(Path.Combine(Path.GetTempPath(), "gcs-snapshots", Guid.NewGuid().ToString("N")));
var config = new AppConfig().Normalize();
config.Launch.CountdownSeconds = 30;
var library = new CartridgeLibrary(paths, PhysicalFileSystem.Instance, log);
var monitor = new SnapshotMonitor();
var inventory = new SnapshotInventory();
var dispatcher = new AvaloniaUiDispatcher();
var virtualCarts = new GameCartridge.Core.Virtual.VirtualCartCatalog(Path.Combine(paths.Root, "carts"), paths.VirtualCartCacheFolder, log);
foreach (var sample in Directory.GetDirectories(samples))
    Task.Run(() => GameCartridge.Production.VirtualCartBuilder.BuildAsync(sample, Path.Combine(virtualCarts.Folder, Path.GetFileName(sample) + ".vcart"), log)).Wait();
var sessions = new CartridgeSessionManager(monitor, inventory, new CartridgeReader(PhysicalFileSystem.Instance, log), library,
    PhysicalFileSystem.Instance, dispatcher, () => config.Drives, log, resolveRoot: inventory.Resolve, unpackVirtualCart: virtualCarts.Unpack);
var launchers = new GameLauncherRegistry([new SnapshotLauncher(), new SnapshotLauncher(Platforms.Xbox)]);
var launch = new LaunchSession(launchers, library, dispatcher, log, () => TimeSpan.FromSeconds(30), () => TimeSpan.FromSeconds(30));
var services = new AppServices(config, log, library, sessions, launchers, launch,
    new CartridgeAudioController(new NullSoundPlayer(), () => config.Audio, log), new SnapshotNotifier(), "1.0.0", VirtualCarts: virtualCarts);

var viewModel = new MainWindowViewModel(services);
var window = new MainWindow(viewModel, config, log) { Width = 1168, Height = 820 };
viewModel.Attach(new SnapshotHost());
window.Show();
viewModel.Start();

void Pump(int milliseconds = 300)
{
    var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
    while (DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(15);
    }
}

void Capture(string name)
{
    Pump(700);
    var frame = window.CaptureRenderedFrame();
    var file = Path.Combine(output, name + ".png");
    frame?.Save(file);
    Console.WriteLine(file);
}

async Task InsertAsync(string drive, string sample)
{
    inventory.Insert(drive, Path.Combine(samples, sample));
    monitor.Arrive(drive);
    var wait = sessions.WhenIdleAsync();
    while (!wait.IsCompleted)
        Pump(50);
    await wait;
}

Capture("01-empty");

viewModel.Game.ShowReading(new DriveSlot("A:", CartridgeState.Validating, Guid.NewGuid(), 99, null, null, LoadingStep.Validating, 0.62));
Capture("02-reading");

await InsertAsync("A:", "starfield");
Capture("03-loaded-starfield");

await InsertAsync("B:", "cyberpunk");
Capture("04-loaded-two-drives");

viewModel.ShowCartridgesCommand.Execute(null);
Capture("05-cartridges");
viewModel.Cartridges.ShowShelfCommand.Execute(null);
Capture("05b-shelf");
viewModel.Cartridges.ShowGridCommand.Execute(null);
viewModel.ShowVirtualCartsCommand.Execute(null);
Capture("05c-virtual-carts");
viewModel.VirtualCarts.Items[0].OpenCommand.Execute(null);
Pump(1500);
Capture("05d-virtual-cart-loaded");
viewModel.ShowCartridgesCommand.Execute(null);
Capture("05e-cartridges-with-virtual");
viewModel.Game.EjectCommand!.Execute(null);
Pump(2500);
viewModel.ShowGameCommand.Execute(null);

viewModel.Game.PlayCommand.Execute(null);
Capture("06-launching");
viewModel.CancelLaunchCommand.Execute(null);
Pump();

inventory.Insert("B:", Path.Combine(samples, "..", "not-a-cartridge"));
Directory.CreateDirectory(Path.Combine(samples, "..", "not-a-cartridge"));
monitor.Remove("B:");
Pump(2500);
monitor.Arrive("B:");
var idle = sessions.WhenIdleAsync();
while (!idle.IsCompleted)
    Pump(50);
Capture("07-error");

viewModel.Dialog.Show("DIFFERENT CARTRIDGE INSERTED",
    "The cartridge in A: is Starfield, not Cyberpunk 2077.\nInsert the Cyberpunk 2077 cartridge, or play the game on the inserted disk.",
    new DialogButton("PLAY STARFIELD", true, () => { }), new DialogButton("INSERT CORRECT DISK", false, () => { }));
Capture("08-dialog");
viewModel.Dialog.Dismiss();

// ---- Writer ----
var writerServices = new GameCartridge.Writer.ViewModels.WriterServices(
    log,
    new GameCartridge.Core.Writing.TemplateStore(paths, log),
    new GameCartridge.Core.Writing.CartridgeStager(log),
    new GameCartridge.Core.Writing.CartridgeWriter(GameCartridge.Core.Writing.FolderDriveSpace.Instance, log),
    library,
    launchers,
    () => [new GameCartridge.Writer.ViewModels.DriveOption("A:", "A:  Removable · 1.38 MB · 1,423 KB free")],
    Path.Combine(paths.Root, "staging"),
    "1.0.1",
    virtualCarts);
var writerWindow = new GameCartridge.Writer.Views.MainWindow { Width = 1380, Height = 880 };
var writer = new GameCartridge.Writer.ViewModels.WriterViewModel(writerServices, writerWindow);
writerWindow.DataContext = writer;
writerWindow.Show();
var starfield = Path.Combine(samples, "starfield", "GCART");
writer.Load(new GameCartridge.Core.Writing.CartridgeDefinition
{
    Name = "Starfield",
    Description = "Beyond the reaches of known space, humanity ventures into the unknown.",
    Publisher = "Bethesda Softworks",
    ReleaseDate = "2023-09-06",
    Genre = "Action / RPG",
    Origins = [new() { Platform = "steam", Id = "1716740" }, new() { Platform = "xbox", Id = "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game" }],
    BannerPath = Path.Combine(starfield, "banner.jpg"),
    LabelPath = Path.Combine(starfield, "label.jpg"),
    LogoPath = Path.Combine(starfield, "logo.png"),
    BackgroundPath = Path.Combine(starfield, "bg.jpg"),
    AccentColor = "#4EA1FF"
});
var validate = writer.ValidateNowAsync();
while (!validate.IsCompleted)
    Pump(50);

void CaptureWriter(string name)
{
    Pump(900);
    writerWindow.CaptureRenderedFrame()?.Save(Path.Combine(output, name + ".png"));
    Console.WriteLine(Path.Combine(output, name + ".png"));
}

CaptureWriter("09-writer-launcher-preview");
writer.ShowFloppyPreviewCommand.Execute(null);
CaptureWriter("10-writer-floppy-preview");
writer.ShowLabelPreviewCommand.Execute(null);
CaptureWriter("11-writer-label-preview");

var settingsWindow = new GameCartridge.Launcher.Views.SettingsWindow();
settingsWindow.DataContext = new SettingsViewModel(config, () => { }, () => { });
settingsWindow.Show();
Pump(900);
settingsWindow.CaptureRenderedFrame()?.Save(Path.Combine(output, "12-settings.png"));
Console.WriteLine(Path.Combine(output, "12-settings.png"));

return 0;

internal sealed class SnapshotMonitor : IDeviceMonitor
{
    public event EventHandler<DeviceArrivalEventArgs>? DeviceArrived;
    public event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved;
    public void Arrive(string drive) => DeviceArrived?.Invoke(this, new DeviceArrivalEventArgs(drive, DeviceEventSource.Test));
    public void Remove(string drive) => DeviceRemoved?.Invoke(this, new DeviceRemovalEventArgs(drive, DeviceEventSource.Test));
    public void Start() { }
    public void Stop() { }
    public void Dispose() { }
}

internal sealed class SnapshotInventory : IDriveInventory
{
    private readonly Dictionary<string, string> _media = new(StringComparer.OrdinalIgnoreCase);
    public void Insert(string drive, string root) => _media[drive] = root;
    public string Resolve(string drive) => _media.TryGetValue(drive, out var root) ? root : @"Q:\none";
    public IReadOnlyList<string> GetDrives() => ["A:", "B:"];
    public bool IsReady(string drive) => _media.ContainsKey(drive);
    public bool IsRemovable(string drive) => true;
}

internal sealed class SnapshotLauncher(string originType = Platforms.Steam) : IGameLauncher
{
    public string OriginType => originType;
    public GameAvailability CheckAvailability(GameOrigin origin) => GameAvailability.Installed;
    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken) => Task.FromResult(LaunchResult.Ok());
}

internal sealed class SnapshotNotifier : INotifier
{
    public bool Show(string title, string message) => true;
}

internal sealed class SnapshotHost : IWindowHost
{
    public bool IsForeground => true;
    public void BringToFront() { }
}
