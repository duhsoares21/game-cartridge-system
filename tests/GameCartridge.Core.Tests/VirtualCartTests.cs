using System.IO.Compression;
using GameCartridge.Core.Config;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Core.Tests.Support;
using GameCartridge.Core.Virtual;
using GameCartridge.Production;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class VirtualCartTests
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gcs-tests", Guid.NewGuid().ToString("N"));

    private string Carts => Path.Combine(_root, "carts");

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private VirtualCartCatalog Catalog() => new(Carts, Path.Combine(_root, "cache"), NullLog.Instance);

    private async Task<string> PackAsync(string name, VirtualCartridge? source = null)
    {
        using var cartridge = source ?? VirtualCartridge.CreateValid();
        var file = Path.Combine(Carts, name + ".vcart");
        var result = await VirtualCartBuilder.BuildAsync(cartridge.RootPath, file, NullLog.Instance);
        Assert.IsTrue(result.IsLoaded);
        return file;
    }

    /// <summary>A cart with a valid icon and header around an arbitrary ZIP.</summary>
    private string PackRaw(Action<ZipArchive> fill, uint version = 1, int cut = 0)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            fill(archive);

        Directory.CreateDirectory(Carts);
        var file = Path.Combine(Carts, Guid.NewGuid().ToString("N") + ".vcart");
        using var stream = File.Create(file);
        using var writer = new BinaryWriter(stream);
        writer.Write(FloppyIcon.CreateIco("missing.jpg", "#FCEE0A", null));
        writer.Write("GCSVCART"u8);
        writer.Write(version);
        writer.Write((uint)zip.Length);
        writer.Write(zip.ToArray().AsSpan(0, (int)zip.Length - cut));
        return file;
    }

    private static void AddEntry(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    [TestMethod]
    public async Task PackedCart_StartsAsAnIcon_AndUnpacksTheSameCartridge()
    {
        using var source = VirtualCartridge.CreateValid();
        var file = Path.Combine(Carts, "game.vcart");
        await VirtualCartBuilder.BuildAsync(source.RootPath, file, NullLog.Instance);

        CollectionAssert.AreEqual(new byte[] { 0, 0, 1, 0 }, File.ReadAllBytes(file)[..4], "Explorer reads the icon from the file itself.");

        var target = Path.Combine(_root, "out");
        VirtualCartFile.Extract(file, target);
        foreach (var name in new[] { "cartridge.json", "banner.jpg", "label.jpg", "logo.png" })
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(source.GcartPath, name)), File.ReadAllBytes(Path.Combine(target, "GCART", name)), name);
        Assert.HasCount(1, Directory.GetFiles(Carts), "No temporary file is left behind.");
    }

    [TestMethod]
    public async Task InvalidCartridge_IsNotPacked()
    {
        using var source = VirtualCartridge.CreateValid();
        source.Delete("logo.png");
        var file = Path.Combine(Carts, "game.vcart");

        var result = await VirtualCartBuilder.BuildAsync(source.RootPath, file, NullLog.Instance);

        Assert.IsFalse(result.IsLoaded);
        Assert.IsFalse(File.Exists(file));
    }

    [TestMethod]
    [DataRow("GCART/../../evil.txt")]
    [DataRow("../evil.txt")]
    [DataRow("evil.txt")]
    [DataRow("GCART/C:/evil.txt")]
    public void UnsafeEntry_IsRejected(string name)
    {
        var file = PackRaw(zip => AddEntry(zip, name, [1]));
        Assert.ThrowsExactly<InvalidDataException>(() => VirtualCartFile.Extract(file, Path.Combine(_root, "out")));
        Assert.IsEmpty(Directory.GetFiles(_root, "evil.txt", SearchOption.AllDirectories));
    }

    [TestMethod]
    public void OversizedEntry_IsRejected()
    {
        var file = PackRaw(zip => AddEntry(zip, "GCART/banner.jpg", new byte[CartridgeLayout.MaxAssetBytes + 1]));
        Assert.IsLessThan(CartridgeLayout.MaxAssetBytes, new FileInfo(file).Length, "It compresses well: only the unpacked size shows the problem.");
        Assert.ThrowsExactly<InvalidDataException>(() => VirtualCartFile.Extract(file, Path.Combine(_root, "out")));
    }

    [TestMethod]
    public void OtherFiles_NewerVersions_AndTruncatedCarts_AreRejected()
    {
        Directory.CreateDirectory(Carts);
        var target = Path.Combine(_root, "out");

        foreach (var content in new byte[][] { [], [0, 0, 1, 0], "not a cart at all"u8.ToArray(), FloppyIcon.CreateIco("missing.jpg", null, null) })
        {
            var file = Path.Combine(Carts, "other.vcart");
            File.WriteAllBytes(file, content);
            Assert.ThrowsExactly<InvalidDataException>(() => VirtualCartFile.Extract(file, target));
        }

        Assert.ThrowsExactly<NotSupportedException>(() => VirtualCartFile.Extract(PackRaw(_ => { }, version: 2), target));
        Assert.ThrowsExactly<InvalidDataException>(() => VirtualCartFile.Extract(PackRaw(zip => AddEntry(zip, "GCART/a.jpg", [1, 2, 3]), cut: 5), target));
    }

    [TestMethod]
    public void FindArgument_AcceptsOnlyCartFiles()
    {
        Assert.AreEqual(@"C:\Carts\My game.VCART", VirtualCartFile.FindArgument(["--verbose", @"C:\Carts\My game.VCART"]));
        Assert.IsNull(VirtualCartFile.FindArgument(["--tray", @"C:\Carts\other.zip"]));
    }

    [TestMethod]
    public async Task Catalog_ListsFolderAndOpenedCarts_AndIgnoresBrokenOnes()
    {
        var inside = await PackAsync(Path.Combine("rpg", "one"));
        var elsewhere = Path.Combine(_root, "elsewhere", "two.vcart");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        File.Copy(inside, elsewhere);
        File.WriteAllText(Path.Combine(Carts, "broken.vcart"), "broken");

        using var catalog = Catalog();
        var items = await catalog.RefreshAsync([elsewhere, inside, Path.Combine(_root, "gone.vcart")]);

        CollectionAssert.AreEquivalent(new[] { inside, elsewhere }, items.Select(i => i.Path).ToArray());
        Assert.IsTrue(items.All(i => i.Cartridge.IsVirtual && File.Exists(i.Cartridge.LabelPath)));
    }

    [TestMethod]
    public async Task Catalog_NamesFilesAfterTheGame_WithoutTakingAnotherCartridgesFile()
    {
        using var catalog = Catalog();
        Assert.AreEqual(Path.Combine(Carts, "Doom Eternal.vcart"), catalog.GetPathFor("Doom: Eternal", "DOOM-001"));

        await PackAsync("Cyberpunk 2077"); // CP2077-001
        Assert.AreEqual(Path.Combine(Carts, "Cyberpunk 2077.vcart"), catalog.GetPathFor("Cyberpunk 2077", "CP2077-001"));
        Assert.AreEqual(Path.Combine(Carts, "Cyberpunk 2077 (CP2077-002).vcart"), catalog.GetPathFor("Cyberpunk 2077", "CP2077-002"));
    }

    // ---- session ----

    private (CartridgeSessionManager Manager, CartridgeLibrary Library, List<string> Events) CreateSession()
    {
        var library = new CartridgeLibrary(new AppPaths(Path.Combine(_root, "app")), PhysicalFileSystem.Instance, NullLog.Instance);
        var inventory = new FakeDriveInventory();
        var manager = new CartridgeSessionManager(new FakeDeviceMonitor(), inventory, new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance),
            library, PhysicalFileSystem.Instance, InlineDispatcher.Instance, () => ["A:"], NullLog.Instance,
            resolveRoot: inventory.ResolveRoot, unpackVirtualCart: Catalog().Unpack);
        var events = new List<string>();
        manager.CartridgeInserted += (_, s) => events.Add("in " + s.Cartridge!.CartridgeId);
        manager.CartridgeRemoved += (_, s) => events.Add("out " + s.Cartridge!.CartridgeId);
        manager.Start();
        return (manager, library, events);
    }

    [TestMethod]
    public async Task OpeningACart_LoadsIt_AndMarksItAsVirtualInTheLibrary()
    {
        var file = await PackAsync("game");
        var (manager, library, events) = CreateSession();
        using var _ = manager;

        manager.OpenVirtualCart(file);
        await manager.WhenIdleAsync();

        var slot = manager.Slots.Single();
        Assert.IsTrue(slot.IsLoaded && slot.IsVirtual);
        Assert.AreEqual(file, slot.VirtualPath);
        Assert.AreEqual(file, library.Find("CP2077-001")!.VirtualPath);

        manager.RequestScan(); // Only drives are scanned: the cart stays.
        await manager.WhenIdleAsync();
        Assert.HasCount(1, manager.Slots);

        manager.EjectVirtualCart();
        await manager.WhenIdleAsync();
        Assert.IsEmpty(manager.Slots);
        CollectionAssert.AreEqual(new[] { "in CP2077-001", "out CP2077-001" }, events);

        var reloaded = new CartridgeLibrary(new AppPaths(Path.Combine(_root, "app")), PhysicalFileSystem.Instance, NullLog.Instance);
        Assert.IsTrue(reloaded.GetAll().Single().IsVirtual, "The mark survives a restart.");
    }

    [TestMethod]
    public async Task OpeningAnotherCart_ReplacesTheFirst_WithoutAnnouncingARemoval()
    {
        var first = await PackAsync("first");
        var second = await PackAsync("second", VirtualCartridge.CreateValid(j => j["cartridgeId"] = "DOOM-001"));
        var (manager, _, events) = CreateSession();
        using var __ = manager;

        manager.OpenVirtualCart(first);
        await manager.WhenIdleAsync();
        manager.OpenVirtualCart(second);
        await manager.WhenIdleAsync();

        Assert.AreEqual("DOOM-001", manager.Slots.Single().Cartridge!.CartridgeId);
        CollectionAssert.AreEqual(new[] { "in CP2077-001", "in DOOM-001" }, events);
    }

    [TestMethod]
    public async Task BrokenOrMissingCart_ShowsAnError()
    {
        Directory.CreateDirectory(Carts);
        var broken = Path.Combine(Carts, "broken.vcart");
        File.WriteAllText(broken, "broken");
        var (manager, _, events) = CreateSession();
        using var __ = manager;

        manager.OpenVirtualCart(broken);
        await manager.WhenIdleAsync();
        Assert.AreEqual(CartridgeState.Error, manager.Slots.Single().State);
        Assert.AreEqual(CartridgeErrorCode.NotACartridge, manager.Slots.Single().Failure!.ErrorCode);
        Assert.IsTrue(manager.Slots.Single().IsVirtual);

        manager.OpenVirtualCart(Path.Combine(Carts, "missing.vcart"));
        await manager.WhenIdleAsync();
        Assert.AreEqual(CartridgeErrorCode.ReadError, manager.Slots.Single().Failure!.ErrorCode);
        Assert.IsEmpty(events);
    }
}
