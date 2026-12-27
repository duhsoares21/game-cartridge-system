using System.Text.Json.Nodes;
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
using GameCartridge.Launcher.Infrastructure;
using GameCartridge.Launcher.ViewModels;

namespace GameCartridge.Launcher.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

[TestClass]
public sealed class MainWindowViewModelTests
{
    private static HeadlessUnitTestSession? _session;

    [ClassInitialize]
    public static void Initialize(TestContext _) => _session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));

    [ClassCleanup]
    public static void Cleanup() => _session?.Dispose();

    /// <summary>Runs the test on the UI thread and pumps the dispatcher until it completes.</summary>
    private static void Run(Func<Task> test) => _session!.Dispatch(() =>
    {
        var task = test();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The test did not complete.");

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        task.GetAwaiter().GetResult();
        return true;
    }, CancellationToken.None).GetAwaiter().GetResult();

    [TestMethod]
    public void Insertion_PresentsCartridge_AndBringsWindowForward() => Run(async () =>
    {
        using var h = new Harness();
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));

        Assert.IsTrue(h.ViewModel.Game.IsLoaded);
        Assert.AreEqual("A:", h.ViewModel.Game.PresentedDrive);
        Assert.AreEqual("Cyberpunk 2077", h.ViewModel.Game.Cartridge!.Title);
        Assert.IsTrue(h.ViewModel.Game.IsPlayReady);
        Assert.AreEqual(1, h.Host.BroughtToFront);
        Assert.IsTrue(h.ViewModel.IsFooterOk);
    });

    [TestMethod]
    public void Play_FromCollectionWithoutDisk_AsksForTheCartridge() => Run(async () =>
    {
        using var h = new Harness();
        var folder = h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500");
        await h.InsertAsync("A:", folder);
        await h.RemoveAsync("A:");
        await h.SettleAsync(1900);

        h.ViewModel.Cartridges.Items.Single().OpenCommand.Execute(null);
        Assert.IsTrue(h.ViewModel.Game.IsLoaded);
        Assert.IsFalse(h.ViewModel.Game.IsInserted);

        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();

        Assert.IsTrue(h.ViewModel.Dialog.IsOpen);
        Assert.AreEqual("INSERT CARTRIDGE", h.ViewModel.Dialog.Title);
        Assert.AreEqual(0, h.Launcher.Launches);
    });

    [TestMethod]
    public void Play_FromCollectionWithOtherGameInserted_OffersTheInsertedGame() => Run(async () =>
    {
        using var h = new Harness();
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));
        await h.RemoveAsync("A:");
        await h.SettleAsync(1900);
        await h.InsertAsync("A:", h.CreateCartridge("DOOM-001", "DOOM", "379720"));

        var cyberpunk = h.ViewModel.Cartridges.Items.Single(i => i.Cartridge.CartridgeId == "CP2077-001");
        cyberpunk.OpenCommand.Execute(null);
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();

        Assert.AreEqual("DIFFERENT CARTRIDGE INSERTED", h.ViewModel.Dialog.Title);
        var playInserted = h.ViewModel.Dialog.Buttons.Single(b => b.IsPrimary);
        h.ViewModel.Dialog.ChooseCommand.Execute(playInserted);
        await h.SettleAsync();

        Assert.AreEqual("DOOM", h.ViewModel.Game.Cartridge!.Title);
        Assert.AreEqual(LaunchState.Countdown, h.Launch.Current.State);
        Assert.AreEqual("379720", h.Launch.Current.Origin!.Id);
    });

    [TestMethod]
    public void Removal_ShowsRemovedScreen_ThenWaitsForCartridge() => Run(async () =>
    {
        using var h = new Harness();
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));

        await h.RemoveAsync("A:");
        Assert.IsTrue(h.ViewModel.Game.IsRemoved);

        await h.SettleAsync(1900);
        Assert.IsTrue(h.ViewModel.Game.IsEmpty);
        Assert.IsTrue(h.ViewModel.IsFooterIdle);
    });

    [TestMethod]
    public void Removal_WhileGameRuns_NotifiesAndKeepsTheGameRunning() => Run(async () =>
    {
        using var h = new Harness(countdownSeconds: 0);
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();
        Assert.AreEqual(LaunchState.Running, h.Launch.Current.State);

        await h.RemoveAsync("A:");

        Assert.AreEqual(LaunchState.Running, h.Launch.Current.State);
        Assert.HasCount(1, h.Notifier.Messages);
        Assert.IsTrue(h.ViewModel.Launch.IsRunning);
        Assert.IsFalse(h.ViewModel.Game.IsInserted, "After the game exits, Play needs the cartridge again.");
        Assert.IsFalse(h.ViewModel.Launch.CanCancel);
    });

    [TestMethod]
    public void Escape_DuringCountdown_CancelsLaunch() => Run(async () =>
    {
        using var h = new Harness(countdownSeconds: 30);
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();
        Assert.IsTrue(h.ViewModel.Launch.CanCancel);

        Assert.IsTrue(h.ViewModel.HandleEscape());
        await h.SettleAsync();

        Assert.AreEqual(LaunchState.Idle, h.Launch.Current.State);
        Assert.IsFalse(h.ViewModel.Launch.IsVisible);
        Assert.AreEqual(0, h.Launcher.Launches);
    });

    [TestMethod]
    public void GameNotInstalled_ExplainsInsteadOfLaunching() => Run(async () =>
    {
        using var h = new Harness();
        h.Launcher.Availability = GameAvailability.NotInstalled;
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));

        Assert.IsFalse(h.ViewModel.Game.IsPlayReady);
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();

        Assert.AreEqual("CANNOT PLAY", h.ViewModel.Dialog.Title);
        Assert.AreEqual(0, h.Launcher.Launches);
    });

    [TestMethod]
    public void UnknownDisk_ShowsErrorWithoutBringingWindowForward() => Run(async () =>
    {
        using var h = new Harness();
        var plain = Path.Combine(h.Root, "plain");
        Directory.CreateDirectory(plain);

        await h.InsertAsync("A:", plain);

        Assert.IsTrue(h.ViewModel.Game.IsError);
        Assert.AreEqual("UNKNOWN CARTRIDGE", h.ViewModel.Game.ErrorTitle);
        Assert.AreEqual(0, h.Host.BroughtToFront);
    });

    [TestMethod]
    public void GameOnTwoStores_OffersAStoreSelector_AndLaunchesTheChosenOne() => Run(async () =>
    {
        using var h = new Harness(countdownSeconds: 0);
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500", epicId: "Ginger"));

        Assert.IsTrue(h.ViewModel.Game.ShowStoreSelector);
        Assert.AreEqual(Platforms.Steam, h.ViewModel.Game.SelectedOrigin!.Origin.Type);

        h.ViewModel.Game.Origins.Single(o => o.Origin.Type == Platforms.Epic).SelectCommand.Execute(null);
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();

        Assert.AreEqual(1, h.Epic.Launches);
        Assert.AreEqual(0, h.Launcher.Launches);
    });

    [TestMethod]
    public void GameInstalledOnOneOfTwoStores_HidesSelector_AndUsesTheInstalledStore() => Run(async () =>
    {
        using var h = new Harness(countdownSeconds: 0);
        h.Launcher.Availability = GameAvailability.NotInstalled;
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500", epicId: "Ginger"));

        Assert.IsFalse(h.ViewModel.Game.ShowStoreSelector);
        Assert.AreEqual(Platforms.Epic, h.ViewModel.Game.SelectedOrigin!.Origin.Type);
    });

    [TestMethod]
    public void RemovingFromCollection_NeedsTheDiskOut_ThenForgetsTheCartridge() => Run(async () =>
    {
        using var h = new Harness();
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));
        var card = h.ViewModel.Cartridges.Items.Single();

        card.RemoveCommand.Execute(null);
        Assert.AreEqual("CARTRIDGE IN DRIVE", h.ViewModel.Dialog.Title);
        h.ViewModel.Dialog.Dismiss();

        await h.RemoveAsync("A:");
        await h.SettleAsync(1900);
        h.ViewModel.Cartridges.Items.Single().OpenCommand.Execute(null);
        h.ViewModel.Cartridges.Items.Single().RemoveCommand.Execute(null);
        Assert.AreEqual("REMOVE FROM COLLECTION?", h.ViewModel.Dialog.Title);
        h.ViewModel.Dialog.Confirm();
        await h.SettleAsync();

        Assert.IsTrue(h.ViewModel.Cartridges.IsEmpty);
        Assert.IsTrue(h.ViewModel.Game.IsEmpty, "The removed cartridge is no longer shown.");
    });

    [TestMethod]
    public void VirtualCart_CreatedFromTheCollection_PlaysWithoutTheDisk() => Run(async () =>
    {
        using var h = new Harness();
        await h.InsertAsync("A:", h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"));
        await h.RemoveAsync("A:");
        await h.SettleAsync(1900);

        var card = h.ViewModel.Cartridges.Items.Single();
        Assert.IsFalse(card.IsVirtual);
        card.CreateVirtualCommand!.Execute(null);
        await h.WaitAsync(() => h.ViewModel.VirtualCarts.Items.Count == 1);
        Assert.IsTrue(h.ViewModel.IsVirtualCartsTab);
        Assert.IsTrue(File.Exists(Path.Combine(h.VirtualCarts.Folder, "Cyberpunk 2077.vcart")));

        h.ViewModel.VirtualCarts.Items.Single().OpenCommand.Execute(null);
        await h.WaitAsync(() => h.ViewModel.Game.IsVirtual);
        Assert.IsTrue(h.ViewModel.IsGameTab);
        Assert.IsTrue(h.ViewModel.Game.IsPlayReady);
        Assert.IsTrue(h.ViewModel.VirtualCarts.Items.Single().IsActive);
        Assert.IsTrue(h.ViewModel.Cartridges.Items.Single().IsVirtual, "It is marked in the recent cartridges.");

        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();
        Assert.AreEqual(LaunchState.Countdown, h.Launch.Current.State);
    });

    [TestMethod]
    public void VirtualCart_IsReopenedFromTheCollection_UntilItsFileIsGone() => Run(async () =>
    {
        using var h = new Harness();
        var file = Path.Combine(h.Root, "elsewhere", "game.vcart");
        await Production.VirtualCartBuilder.BuildAsync(h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"), file, NullLog.Instance);

        h.ViewModel.OpenVirtualCart(file);
        await h.WaitAsync(() => h.ViewModel.Game.IsVirtual);
        Assert.AreEqual(1, h.Host.BroughtToFront);

        h.ViewModel.Game.EjectCommand!.Execute(null);
        await h.SettleAsync(1900);
        Assert.IsTrue(h.ViewModel.Game.IsEmpty);

        h.ViewModel.Cartridges.Items.Single().OpenCommand.Execute(null);
        await h.WaitAsync(() => h.ViewModel.Game.IsVirtual);
        h.ViewModel.Game.EjectCommand.Execute(null);
        await h.SettleAsync(1900);

        File.Delete(file);
        h.ViewModel.Cartridges.Items.Single().OpenCommand.Execute(null);
        h.ViewModel.Game.PlayCommand.Execute(null);
        await h.SettleAsync();
        Assert.AreEqual("VIRTUAL CART NOT FOUND", h.ViewModel.Dialog.Title);
    });

    [TestMethod]
    public void VirtualCart_Deleted_LeavesTheTabButStaysInTheCollection() => Run(async () =>
    {
        using var h = new Harness();
        var file = Path.Combine(h.VirtualCarts.Folder, "game.vcart");
        await Production.VirtualCartBuilder.BuildAsync(h.CreateCartridge("CP2077-001", "Cyberpunk 2077", "1091500"), file, NullLog.Instance);
        await h.WaitAsync(() => h.ViewModel.VirtualCarts.Items.Count == 1); // Found by the folder watcher.
        h.ViewModel.OpenVirtualCart(file);
        await h.WaitAsync(() => h.ViewModel.Game.IsVirtual);

        h.ViewModel.VirtualCarts.Items.Single().RemoveCommand.Execute(null);
        h.ViewModel.Dialog.Confirm();
        await h.WaitAsync(() => h.ViewModel.VirtualCarts.IsEmpty);

        Assert.IsFalse(File.Exists(file));
        Assert.IsFalse(h.ViewModel.Game.IsVirtual && h.ViewModel.Game.IsLoaded);
        Assert.HasCount(1, h.ViewModel.Cartridges.Items);
    });

    // ---- harness -------------------------------------------------------------------------------

    private sealed class Harness : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "gcs-launcher-tests", Guid.NewGuid().ToString("N"));
        public readonly TestMonitor Monitor = new();
        public readonly TestInventory Inventory = new();
        public readonly TestLauncher Launcher = new();
        public readonly TestLauncher Epic = new(Platforms.Epic);
        public readonly TestNotifier Notifier = new();
        public readonly TestHost Host = new();
        public readonly GameCartridge.Core.Virtual.VirtualCartCatalog VirtualCarts;
        public readonly CartridgeSessionManager Sessions;
        public readonly LaunchSession Launch;
        public readonly MainWindowViewModel ViewModel;

        public Harness(int countdownSeconds = 30)
        {
            var log = NullLog.Instance;
            var config = new AppConfig().Normalize();
            var library = new CartridgeLibrary(new AppPaths(Path.Combine(Root, "app")), PhysicalFileSystem.Instance, log);
            var dispatcher = new AvaloniaUiDispatcher();
            VirtualCarts = new GameCartridge.Core.Virtual.VirtualCartCatalog(Path.Combine(Root, "carts"), Path.Combine(Root, "cache"), log);
            VirtualCarts.Watch();
            Sessions = new CartridgeSessionManager(Monitor, Inventory, new CartridgeReader(PhysicalFileSystem.Instance, log, delay: (_, _) => Task.CompletedTask),
                library, PhysicalFileSystem.Instance, dispatcher, () => config.Drives, log, delay: (_, _) => Task.CompletedTask, resolveRoot: Inventory.Resolve,
                unpackVirtualCart: VirtualCarts.Unpack);
            var launchers = new GameLauncherRegistry([Launcher, Epic]);
            Launch = new LaunchSession(launchers, library, dispatcher, log, () => TimeSpan.FromSeconds(countdownSeconds), () => TimeSpan.FromSeconds(30));
            var services = new AppServices(config, log, library, Sessions, launchers, Launch,
                new CartridgeAudioController(new NullSoundPlayer(), () => config.Audio, log), Notifier, "1.0.0", VirtualCarts: VirtualCarts);

            ViewModel = new MainWindowViewModel(services);
            ViewModel.Attach(Host);
            ViewModel.Start();
        }

        public string CreateCartridge(string id, string name, string steamId, string? epicId = null)
        {
            var folder = Path.Combine(Root, id);
            var gcart = Path.Combine(folder, "GCART");
            Directory.CreateDirectory(gcart);
            var json = new JsonObject
            {
                ["formatVersion"] = 1,
                ["cartridgeId"] = id,
                ["game"] = new JsonObject { ["name"] = name },
                ["origin"] = epicId is null
                    ? new JsonObject { ["platforms"] = new JsonArray("steam"), ["ids"] = new JsonArray(steamId) }
                    : new JsonObject { ["platforms"] = new JsonArray("steam", "epic"), ["ids"] = new JsonArray(steamId, epicId) },
                ["artwork"] = new JsonObject { ["banner"] = "banner.jpg", ["label"] = "label.jpg", ["logo"] = "logo.png" }
            };
            File.WriteAllText(Path.Combine(gcart, "cartridge.json"), json.ToJsonString());
            byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10];
            File.WriteAllBytes(Path.Combine(gcart, "banner.jpg"), jpeg);
            File.WriteAllBytes(Path.Combine(gcart, "label.jpg"), jpeg);
            File.WriteAllBytes(Path.Combine(gcart, "logo.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            return folder;
        }

        public async Task InsertAsync(string drive, string folder)
        {
            Inventory.Insert(drive, folder);
            Monitor.Arrive(drive);
            await Sessions.WhenIdleAsync();
            await SettleAsync();
        }

        public async Task RemoveAsync(string drive)
        {
            Inventory.Eject(drive);
            Monitor.Remove(drive);
            await Sessions.WhenIdleAsync();
            await SettleAsync();
        }

        /// <summary>Lets dispatcher posts and short timers run.</summary>
        public async Task SettleAsync(int milliseconds = 150)
        {
            var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < until)
                await Task.Delay(10);
        }

        public async Task WaitAsync(Func<bool> condition)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (!condition())
            {
                Assert.IsLessThan(until, DateTime.UtcNow, "Timed out.");
                await Task.Delay(10);
            }
        }

        public void Dispose()
        {
            VirtualCarts.Dispose();
            ViewModel.Dispose();
            Sessions.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private sealed class TestMonitor : IDeviceMonitor
    {
        public event EventHandler<DeviceArrivalEventArgs>? DeviceArrived;
        public event EventHandler<DeviceRemovalEventArgs>? DeviceRemoved;
        public void Arrive(string drive) => DeviceArrived?.Invoke(this, new DeviceArrivalEventArgs(drive, DeviceEventSource.Test));
        public void Remove(string drive) => DeviceRemoved?.Invoke(this, new DeviceRemovalEventArgs(drive, DeviceEventSource.Test));
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class TestInventory : IDriveInventory
    {
        private readonly Dictionary<string, string> _media = new(StringComparer.OrdinalIgnoreCase);
        public void Insert(string drive, string root) => _media[drive] = root;
        public void Eject(string drive) => _media.Remove(drive);
        public string Resolve(string drive) => _media.TryGetValue(drive, out var root) ? root : Path.Combine(Path.GetTempPath(), "gcs-no-media");
        public IReadOnlyList<string> GetDrives() => ["A:", "B:"];
        public bool IsReady(string drive) => _media.ContainsKey(drive);
        public bool IsRemovable(string drive) => true;
    }

    private sealed class TestLauncher(string originType = Platforms.Steam) : IGameLauncher, IGameRunTracker
    {
        public int Launches;
        public GameAvailability Availability { get; set; } = GameAvailability.Installed;
        public string OriginType => originType;
        public GameAvailability CheckAvailability(GameOrigin origin) => Availability;

        public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
        {
            Launches++;
            return Task.FromResult(LaunchResult.Ok());
        }

        public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);
    }

    private sealed class TestNotifier : INotifier
    {
        public List<string> Messages { get; } = [];

        public bool Show(string title, string message)
        {
            Messages.Add($"{title}: {message}");
            return true;
        }
    }

    private sealed class TestHost : IWindowHost
    {
        public int BroughtToFront;
        public bool IsForeground => true;
        public void BringToFront() => BroughtToFront++;

        public bool Recycle(string file)
        {
            File.Delete(file);
            return true;
        }
    }
}
