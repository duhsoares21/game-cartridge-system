using GameCartridge.Core.Config;
using GameCartridge.Core.Devices;
using GameCartridge.Core.Format;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class SessionManagerTests
{
    private sealed class Harness : IDisposable
    {
        public readonly FakeDeviceMonitor Monitor = new();
        public readonly FakeDriveInventory Inventory = new();
        public readonly ControllableFileSystem FileSystem = new();
        public readonly List<DriveSlot> Inserted = [];
        public readonly List<DriveSlot> Removed = [];
        public readonly string AppRoot = TestPaths.NewTempFolder();
        public readonly CartridgeSessionManager Manager;
        public readonly CartridgeLibrary Library;
        public IReadOnlyCollection<string> Eligible = ["A:", "B:"];

        public readonly List<IReadOnlyList<DriveSlot>> Published = [];

        public Harness(TimeSpan? duplicateWindow = null)
        {
            var reader = new CartridgeReader(FileSystem, NullLog.Instance, delay: (_, _) => Task.CompletedTask);
            Library = new CartridgeLibrary(new AppPaths(AppRoot), FileSystem, NullLog.Instance);
            Manager = new CartridgeSessionManager(Monitor, Inventory, reader, Library, FileSystem,
                InlineDispatcher.Instance, () => Eligible, NullLog.Instance,
                delay: (_, _) => Task.CompletedTask, resolveRoot: Inventory.ResolveRoot,
                duplicateArrivalWindow: duplicateWindow ?? TimeSpan.Zero);
            Manager.SlotsChanged += (_, slots) => { lock (Published) Published.Add(slots); };

            Manager.CartridgeInserted += (_, slot) => { lock (Inserted) Inserted.Add(slot); };
            Manager.CartridgeRemoved += (_, slot) => { lock (Removed) Removed.Add(slot); };
        }

        public DriveSlot? Slot(string drive) => Manager.Slots.FirstOrDefault(s => s.Drive == drive);

        public void Dispose()
        {
            Manager.Dispose();
            try { Directory.Delete(AppRoot, true); } catch (IOException) { }
        }
    }

    [TestMethod]
    public async Task Arrival_LoadsCartridge_AndCachesIt()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();

        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        var slot = h.Slot("A:");
        Assert.IsNotNull(slot);
        Assert.AreEqual(CartridgeState.Loaded, slot.State);
        Assert.AreEqual("CP2077-001", slot.Cartridge!.CartridgeId);
        Assert.IsTrue(File.Exists(slot.Cartridge.BannerPath), "Banner should be copied to the cache.");
        Assert.HasCount(1, h.Inserted);
        Assert.HasCount(1, h.Library.GetAll());
    }

    [TestMethod]
    public async Task DuplicateArrival_CreatesOneSession()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);

        h.Monitor.RaiseArrival("A:", DeviceEventSource.DeviceBroadcast);
        h.Monitor.RaiseArrival("A:", DeviceEventSource.ShellNotification);
        await h.Manager.WhenIdleAsync();
        h.Monitor.RaiseArrival("A:", DeviceEventSource.DeviceBroadcast);
        await h.Manager.WhenIdleAsync();

        Assert.HasCount(1, h.Inserted);
        Assert.AreEqual(CartridgeState.Loaded, h.Slot("A:")!.State);
    }

    [TestMethod]
    public async Task Removal_ClosesSession()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        h.Inventory.Eject("A:");
        h.Monitor.RaiseRemoval("A:");
        await h.Manager.WhenIdleAsync();

        Assert.IsNull(h.Slot("A:"));
        Assert.HasCount(1, h.Removed);
        Assert.AreEqual("CP2077-001", h.Removed[0].Cartridge!.CartridgeId);
    }

    [TestMethod]
    public async Task StaleRemoval_WhileMediaPresent_IsIgnored()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        h.Monitor.RaiseRemoval("A:", DeviceEventSource.ShellNotification);
        await h.Manager.WhenIdleAsync();

        Assert.AreEqual(CartridgeState.Loaded, h.Slot("A:")!.State);
        Assert.IsEmpty(h.Removed);
    }

    [TestMethod]
    public async Task RemovalDuringRead_ReturnsToNoCartridge()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.FileSystem.Gate = new TaskCompletionSource();

        h.Monitor.RaiseArrival("A:");
        await WaitUntilAsync(() => h.Slot("A:")?.State is CartridgeState.Reading);

        h.Inventory.Eject("A:");
        h.FileSystem.FailReadsWhen = _ => true;
        h.Monitor.RaiseRemoval("A:");
        h.FileSystem.Gate.SetResult();
        await h.Manager.WhenIdleAsync();

        Assert.IsNull(h.Slot("A:"));
        Assert.IsEmpty(h.Inserted);
        Assert.IsEmpty(h.Removed, "A cartridge that never loaded is not reported as removed.");
    }

    [TestMethod]
    public async Task MediaVanishingMidRead_WithoutRemovalEvent_IsClean()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.FileSystem.FailReadsWhen = path => path.EndsWith("banner.jpg");

        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        Assert.IsNull(h.Slot("A:"));
        Assert.IsEmpty(h.Inserted);
    }

    [TestMethod]
    public async Task UnknownDisk_ShowsErrorAndNeverLoads()
    {
        using var h = new Harness();
        var plainFloppy = TestPaths.NewTempFolder();
        File.WriteAllText(Path.Combine(plainFloppy, "NOTES.TXT"), "hello");
        h.Manager.Start();

        h.Inventory.Insert("A:", plainFloppy);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        var slot = h.Slot("A:")!;
        Assert.AreEqual(CartridgeState.Error, slot.State);
        Assert.AreEqual(CartridgeErrorCode.NotACartridge, slot.Failure!.ErrorCode);
        Assert.IsEmpty(h.Inserted);
    }

    [TestMethod]
    public async Task UnsupportedOrigin_ShowsError()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid(j => j["origin"]!["platforms"] = new System.Text.Json.Nodes.JsonArray("gog"));
        h.Manager.Start();

        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        Assert.AreEqual(CartridgeErrorCode.UnsupportedOrigin, h.Slot("A:")!.Failure!.ErrorCode);
    }

    [TestMethod]
    public async Task AlreadyInsertedCartridge_IsLoadedAtStartup()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Inventory.Insert("A:", cartridge.RootPath);

        h.Manager.Start();
        await h.Manager.WhenIdleAsync();

        Assert.AreEqual(CartridgeState.Loaded, h.Slot("A:")!.State);
        Assert.IsTrue(h.Monitor.Started);
    }

    [TestMethod]
    public async Task EmptyDrivesAtStartup_StayEmpty()
    {
        using var h = new Harness();

        h.Manager.Start();
        await h.Manager.WhenIdleAsync();

        Assert.IsEmpty(h.Manager.Slots);
    }

    [TestMethod]
    public async Task UnconfiguredDrive_IsIgnored()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();

        h.Inventory.Insert("E:", cartridge.RootPath);
        h.Monitor.RaiseArrival("E:");
        await h.Manager.WhenIdleAsync();

        Assert.IsEmpty(h.Manager.Slots);
        Assert.IsEmpty(h.Inserted);
    }

    [TestMethod]
    public async Task TwoDrives_AreBothLoaded_AndOrderedByInsertion()
    {
        using var h = new Harness();
        using var first = VirtualCartridge.CreateValid();
        using var second = VirtualCartridge.CreateValid(j => j["cartridgeId"] = "DOOM-001");
        h.Manager.Start();

        h.Inventory.Insert("B:", first.RootPath);
        h.Monitor.RaiseArrival("B:");
        await h.Manager.WhenIdleAsync();
        h.Inventory.Insert("A:", second.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        Assert.HasCount(2, h.Manager.Slots);
        var mostRecent = h.Manager.Slots.MaxBy(s => s.Sequence)!;
        Assert.AreEqual("A:", mostRecent.Drive);
        Assert.AreEqual("DOOM-001", mostRecent.Cartridge!.CartridgeId);
    }

    [TestMethod]
    public async Task DiskSwappedWithoutRemovalEvent_IsDetectedOnNextArrival()
    {
        using var h = new Harness();
        using var first = VirtualCartridge.CreateValid();
        using var second = VirtualCartridge.CreateValid(j => j["cartridgeId"] = "DOOM-001");
        h.Manager.Start();
        h.Inventory.Insert("A:", first.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        h.Inventory.Insert("A:", second.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        Assert.AreEqual("DOOM-001", h.Slot("A:")!.Cartridge!.CartridgeId);
        Assert.HasCount(2, h.Inserted);
        Assert.HasCount(1, h.Removed);
    }

    [TestMethod]
    public async Task ManualScan_FindsCartridge_AndNoticesRemoval()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        await h.Manager.WhenIdleAsync();

        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Manager.RequestScan();
        await h.Manager.WhenIdleAsync();
        Assert.AreEqual(CartridgeState.Loaded, h.Slot("A:")!.State);

        h.Inventory.Eject("A:");
        h.Manager.RequestScan();
        await h.Manager.WhenIdleAsync();
        Assert.IsNull(h.Slot("A:"));
        Assert.HasCount(1, h.Removed);
    }

    [TestMethod]
    public async Task ReinsertingSameCartridge_ReusesCachedFiles()
    {
        using var h = new Harness();
        using var cartridge = VirtualCartridge.CreateValid();
        h.Manager.Start();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();
        var readsAfterFirstInsert = h.FileSystem.ReadCount;

        h.Inventory.Eject("A:");
        h.Monitor.RaiseRemoval("A:");
        await h.Manager.WhenIdleAsync();
        h.Inventory.Insert("A:", cartridge.RootPath);
        h.Monitor.RaiseArrival("A:");
        await h.Manager.WhenIdleAsync();

        // Only cartridge.json is read again; the artwork is unchanged and comes from the cache.
        Assert.AreEqual(1, h.FileSystem.ReadCount - readsAfterFirstInsert);
        Assert.HasCount(2, h.Inserted);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Condition not reached in time.");
            await Task.Delay(5);
        }
    }
}

[TestClass]
public sealed class SessionManagerBurstTests
{
    [TestMethod]
    public async Task BurstOfArrivalsAfterLoading_DoesNotReadTheDiskAgain()
    {
        // ImDisk/VFD mounts produce volume + shell notifications, often twice, within a few seconds.
        var monitor = new FakeDeviceMonitor();
        var inventory = new FakeDriveInventory();
        var fileSystem = new ControllableFileSystem();
        var root = TestPaths.NewTempFolder();
        var library = new GameCartridge.Core.Library.CartridgeLibrary(new GameCartridge.Core.Config.AppPaths(root), fileSystem, GameCartridge.Core.Logging.NullLog.Instance);
        using var manager = new CartridgeSessionManager(monitor, inventory,
            new GameCartridge.Core.Reading.CartridgeReader(fileSystem, GameCartridge.Core.Logging.NullLog.Instance), library, fileSystem,
            InlineDispatcher.Instance, () => ["A:"], GameCartridge.Core.Logging.NullLog.Instance,
            delay: (_, _) => Task.CompletedTask, resolveRoot: inventory.ResolveRoot, duplicateArrivalWindow: TimeSpan.FromSeconds(30));
        var published = 0;
        manager.SlotsChanged += (_, _) => Interlocked.Increment(ref published);
        using var cartridge = VirtualCartridge.CreateValid();
        manager.Start();
        inventory.Insert("A:", cartridge.RootPath);

        monitor.RaiseArrival("A:", GameCartridge.Core.Devices.DeviceEventSource.DeviceBroadcast);
        await manager.WhenIdleAsync();
        var reads = fileSystem.ReadCount;
        var publishedAfterLoad = published;

        monitor.RaiseArrival("A:", GameCartridge.Core.Devices.DeviceEventSource.ShellNotification);
        monitor.RaiseArrival("A:", GameCartridge.Core.Devices.DeviceEventSource.DeviceBroadcast);
        monitor.RaiseArrival("A:", GameCartridge.Core.Devices.DeviceEventSource.ShellNotification);
        await manager.WhenIdleAsync();

        Assert.AreEqual(reads, fileSystem.ReadCount, "Echo notifications must not touch the disk.");
        Assert.AreEqual(publishedAfterLoad, published, "Echo notifications must not refresh the UI.");
    }
}

[TestClass]
public sealed class SessionManagerRecheckTests
{
    [TestMethod]
    public async Task QuietRecheck_OfUnchangedCartridge_DoesNotRefreshTheUi()
    {
        var monitor = new FakeDeviceMonitor();
        var inventory = new FakeDriveInventory();
        var root = TestPaths.NewTempFolder();
        var fs = GameCartridge.Core.IO.PhysicalFileSystem.Instance;
        var library = new GameCartridge.Core.Library.CartridgeLibrary(new GameCartridge.Core.Config.AppPaths(root), fs, GameCartridge.Core.Logging.NullLog.Instance);
        using var manager = new CartridgeSessionManager(monitor, inventory,
            new GameCartridge.Core.Reading.CartridgeReader(fs, GameCartridge.Core.Logging.NullLog.Instance), library, fs,
            InlineDispatcher.Instance, () => ["A:"], GameCartridge.Core.Logging.NullLog.Instance,
            delay: (_, _) => Task.CompletedTask, resolveRoot: inventory.ResolveRoot, duplicateArrivalWindow: TimeSpan.Zero);
        var published = 0;
        manager.SlotsChanged += (_, _) => Interlocked.Increment(ref published);
        using var cartridge = VirtualCartridge.CreateValid();
        manager.Start();
        inventory.Insert("A:", cartridge.RootPath);
        monitor.RaiseArrival("A:");
        await manager.WhenIdleAsync();
        var before = published;
        var version = manager.Slots.Single().Cartridge!.ContentVersion;

        monitor.RaiseArrival("A:");
        await manager.WhenIdleAsync();
        Assert.AreEqual(before, published);

        // A real change on the disk is still picked up.
        File.WriteAllBytes(Path.Combine(cartridge.GcartPath, "banner.jpg"), [.. VirtualCartridge.Jpeg, 1, 2, 3]);
        monitor.RaiseArrival("A:");
        await manager.WhenIdleAsync();
        Assert.AreEqual(before + 1, published);
        Assert.AreNotEqual(version, manager.Slots.Single().Cartridge!.ContentVersion);
    }
}
