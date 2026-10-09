using GameCartridge.Core.Config;
using GameCartridge.Core.IO;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class ConfigurationTests
{
    [TestMethod]
    public void MissingConfig_CreatesDefaults()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());

        var config = new ConfigurationService(paths, NullLog.Instance).Current;

        CollectionAssert.AreEqual(new[] { "A:", "B:" }, config.Drives);
        Assert.IsTrue(File.Exists(paths.ConfigFile));
    }

    [TestMethod]
    public void MalformedConfig_IsBackedUpAndReplaced()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        File.WriteAllText(paths.ConfigFile, "{ this is not json");

        var config = new ConfigurationService(paths, NullLog.Instance).Current;

        Assert.AreEqual(0.8, config.Audio.Volume);
        Assert.HasCount(1, Directory.GetFiles(paths.Root, "config.json.corrupt-*"));
        StringAssert.Contains(File.ReadAllText(paths.ConfigFile), "\"drives\"");
    }

    [TestMethod]
    public void HandEditedValues_AreNormalized()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        File.WriteAllText(paths.ConfigFile, """
            { "drives": ["a", "x:\\", "nonsense", "A:"], "audio": { "volume": 7 }, "launch": { "countdownSeconds": 99 } }
            """);

        var config = new ConfigurationService(paths, NullLog.Instance).Current;

        CollectionAssert.AreEqual(new[] { "A:", "X:" }, config.Drives);
        Assert.AreEqual(1.0, config.Audio.Volume);
        Assert.AreEqual(10, config.Launch.CountdownSeconds);
    }

    [TestMethod]
    public async Task Library_KeepsWorking_WhenDatabaseIsDeleted()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        using var cartridge = VirtualCartridge.CreateValid();
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(cartridge.RootPath, CancellationToken.None);
        await new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance).ImportAsync(read, null, CancellationToken.None);

        File.Delete(paths.CartridgeDatabaseFile);
        var library = new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance);

        var item = library.GetAll().Single();
        Assert.AreEqual("CP2077-001", item.CartridgeId);
        Assert.AreEqual(0, item.PlayCount);
    }

    [TestMethod]
    public async Task Library_RecordsPlays()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        using var cartridge = VirtualCartridge.CreateValid();
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(cartridge.RootPath, CancellationToken.None);
        var library = new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance);
        await library.ImportAsync(read, null, CancellationToken.None);

        library.RecordPlay("CP2077-001");
        library.RecordPlay("CP2077-001");

        Assert.AreEqual(2, new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance).Find("CP2077-001")!.PlayCount);
    }

    [TestMethod]
    public async Task Library_ReimportRemovesFilesNoLongerReferenced()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        using var cartridge = VirtualCartridge.CreateValid(j => j["artwork"]!["background"] = "bg.jpg");
        cartridge.WriteFile("bg.jpg", VirtualCartridge.Jpeg);
        var reader = new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance);
        var library = new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance);
        var first = await library.ImportAsync(await reader.ReadAsync(cartridge.RootPath, CancellationToken.None), null, CancellationToken.None);
        Assert.IsNotNull(first.BackgroundPath);

        var json = VirtualCartridge.ValidJson();
        cartridge.WriteJson(json);
        var second = await library.ImportAsync(await reader.ReadAsync(cartridge.RootPath, CancellationToken.None), null, CancellationToken.None);

        Assert.IsNull(second.BackgroundPath);
        Assert.IsFalse(File.Exists(first.BackgroundPath));
    }
}

[TestClass]
public sealed class LibraryRemoveTests
{
    [TestMethod]
    public async Task Remove_DeletesCacheAndStats_AndReinsertingAddsItBack()
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        using var cartridge = VirtualCartridge.CreateValid();
        var reader = new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance);
        var library = new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance);
        var cached = await library.ImportAsync(await reader.ReadAsync(cartridge.RootPath, CancellationToken.None), null, CancellationToken.None);
        library.RecordPlay(cached.CartridgeId);
        var changed = 0;
        library.Changed += (_, _) => changed++;

        Assert.IsTrue(library.Remove("cp2077-001"));

        Assert.IsEmpty(library.GetAll());
        Assert.IsFalse(Directory.Exists(cached.Folder));
        Assert.AreEqual(1, changed);
        Assert.IsEmpty(new CartridgeLibrary(paths, PhysicalFileSystem.Instance, NullLog.Instance).GetAll());
        Assert.IsFalse(library.Remove("CP2077-001"), "Removing twice reports nothing removed.");

        await library.ImportAsync(await reader.ReadAsync(cartridge.RootPath, CancellationToken.None), null, CancellationToken.None);
        var again = library.Find("CP2077-001")!;
        Assert.AreEqual(0, again.PlayCount, "Statistics start over.");
    }
}
