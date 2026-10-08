using GameCartridge.Core.Config;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Tests.Support;
using GameCartridge.Core.Writing;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class WriterTests
{
    private static (CartridgeDefinition Definition, string Folder) CreateDefinition()
    {
        var folder = TestPaths.NewTempFolder();
        File.WriteAllBytes(Path.Combine(folder, "my banner.JPEG"), VirtualCartridge.Jpeg);
        File.WriteAllBytes(Path.Combine(folder, "sticker.png"), VirtualCartridge.Png);
        File.WriteAllBytes(Path.Combine(folder, "logo.png"), VirtualCartridge.Png);
        File.WriteAllBytes(Path.Combine(folder, "music.mp3"), [0x49, 0x44, 0x33, 4, 0, 0]);

        var definition = new CartridgeDefinition
        {
            CartridgeId = "CP2077-001",
            Name = "Cyberpunk 2077",
            Description = "Welcome to Night City.",
            ReleaseDate = "2020-12-10",
            Origins = [new OriginEntry { Platform = "steam", Id = "1091500" }, new OriginEntry { Platform = "epic", Id = "Ginger" }],
            BannerPath = Path.Combine(folder, "my banner.JPEG"),
            LabelPath = Path.Combine(folder, "sticker.png"),
            LogoPath = Path.Combine(folder, "logo.png"),
            AudioPath = Path.Combine(folder, "music.mp3"),
            AudioMode = AudioMode.Bgm,
            AudioVolume = 0.5,
            AccentColor = "#FCEE0A"
        };
        return (definition, folder);
    }

    private static Task<StagedCartridge> StageAsync(CartridgeDefinition definition) =>
        new CartridgeStager(NullLog.Instance).StageAsync(definition, TestPaths.NewTempFolder(), CancellationToken.None);

    [TestMethod]
    public async Task Stage_ProducesValidCartridge_WithCanonicalNames()
    {
        var (definition, _) = CreateDefinition();

        var staged = await StageAsync(definition);

        Assert.IsTrue(staged.IsValid, string.Join(" | ", staged.Validation.Issues));
        var names = staged.Files.Select(Path.GetFileName).Order().ToArray();
        CollectionAssert.AreEqual(new[] { "banner.jpg", "cartridge.json", "label.png", "logo.png", "theme.mp3" }, names);
        var cartridge = staged.Validation.Cartridge!;
        Assert.HasCount(2, cartridge.Origins);
        Assert.AreEqual(AudioMode.Bgm, cartridge.Audio!.Mode);
        Assert.AreEqual(0.5, cartridge.Audio.Volume);
        Assert.AreEqual("#FCEE0A", cartridge.Appearance!.AccentColor);
    }

    [TestMethod]
    public async Task Stage_MissingRequiredArtwork_IsReported()
    {
        var (definition, _) = CreateDefinition();
        definition.LogoPath = null;

        var staged = await StageAsync(definition);

        Assert.IsFalse(staged.IsValid);
        Assert.IsTrue(staged.Validation.Errors.Any(e => e.Field == "artwork.logo"));
    }

    [TestMethod]
    public async Task Stage_InvalidMetadata_IsReported()
    {
        var (definition, _) = CreateDefinition();
        definition.CartridgeId = "bad id!";
        definition.Origins = [new OriginEntry { Platform = "steam", Id = "not-a-number" }];

        var staged = await StageAsync(definition);

        Assert.IsFalse(staged.IsValid);
    }

    [TestMethod]
    public async Task Write_CopiesAndVerifies_AndTheLauncherCanReadIt()
    {
        var (definition, _) = CreateDefinition();
        var staged = await StageAsync(definition);
        var target = TestPaths.NewTempFolder();
        var writer = new CartridgeWriter(FolderDriveSpace.Instance, NullLog.Instance);
        var steps = new List<WriteStep>();

        var result = await writer.WriteAsync(staged, target, overwrite: false, new SyncProgress(p => steps.Add(p.Step)), CancellationToken.None);

        Assert.IsTrue(result.Success, result.Message);
        Assert.HasCount(5, result.VerifiedFiles);
        CollectionAssert.Contains(steps, WriteStep.Verifying);
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(target, CancellationToken.None);
        Assert.AreEqual("CP2077-001", read.Cartridge!.CartridgeId);
    }

    [TestMethod]
    public async Task Write_OverExistingCartridge_RequiresConfirmation_AndKeepsOtherFiles()
    {
        var (definition, _) = CreateDefinition();
        var staged = await StageAsync(definition);
        var target = TestPaths.NewTempFolder();
        File.WriteAllText(Path.Combine(target, "NOTES.TXT"), "keep me");
        var writer = new CartridgeWriter(FolderDriveSpace.Instance, NullLog.Instance);
        await writer.WriteAsync(staged, target, false, null, CancellationToken.None);

        definition.CartridgeId = "CP2077-002";
        var second = await StageAsync(definition);
        var preflight = writer.Preflight(second, target);
        var refused = await writer.WriteAsync(second, target, overwrite: false, null, CancellationToken.None);
        var accepted = await writer.WriteAsync(second, target, overwrite: true, null, CancellationToken.None);

        Assert.IsTrue(preflight.NeedsOverwriteConfirmation);
        Assert.AreEqual("CP2077-001", preflight.ExistingCartridgeId);
        Assert.IsFalse(refused.Success);
        StringAssert.Contains(refused.Message, "CP2077-001");
        Assert.IsTrue(accepted.Success, accepted.Message);
        Assert.AreEqual("keep me", File.ReadAllText(Path.Combine(target, "NOTES.TXT")));
    }

    [TestMethod]
    public async Task Preflight_RejectsOverBudget_AndUnreadyTarget()
    {
        var (definition, _) = CreateDefinition();
        var staged = await StageAsync(definition);
        var writer = new CartridgeWriter(FolderDriveSpace.Instance, NullLog.Instance);

        var overBudget = writer.Preflight(staged, TestPaths.NewTempFolder(), budgetBytes: 10);
        var notReady = writer.Preflight(staged, Path.Combine(Path.GetTempPath(), "gcs-missing-" + Guid.NewGuid()));

        Assert.IsFalse(overBudget.CanWrite);
        Assert.IsFalse(notReady.CanWrite);
    }

    [TestMethod]
    public void Numbering_SkipsUsedNumbers()
    {
        Assert.AreEqual("CP2077-001", CartridgeNumbering.Next("cp2077", []));
        Assert.AreEqual("CP2077-003", CartridgeNumbering.Next("CP2077", ["CP2077-001", "CP2077-002", "DOOM-003"]));
        Assert.AreEqual("CP2077-002", CartridgeNumbering.Next("CP2077", ["CP2077-001", "CP2077-003"]));
        Assert.AreEqual("CYBERPUNK207", CartridgeNumbering.SuggestPrefix("Cyberpunk 2077: Phantom"));
        Assert.AreEqual("003", CartridgeNumbering.NumberOf("CP2077-003"));
        Assert.IsNull(CartridgeNumbering.NumberOf("STARFIELD"));
    }

    [TestMethod]
    public void Templates_KeepTheirOwnCopyOfArtwork()
    {
        var (definition, sourceFolder) = CreateDefinition();
        var store = new TemplateStore(new AppPaths(TestPaths.NewTempFolder()), NullLog.Instance);

        store.Save("Cyberpunk 2077", "cp2077", definition);
        Directory.Delete(sourceFolder, true);
        var template = store.List().Single();

        Assert.AreEqual("CP2077", template.IdPrefix);
        Assert.AreEqual("", template.Definition.CartridgeId);
        Assert.IsTrue(File.Exists(template.Definition.BannerPath));
        Assert.AreEqual("1091500", template.Definition.Origins[0].Id);
    }

    [TestMethod]
    public async Task FromCartridge_RoundTripsADisk()
    {
        var (definition, _) = CreateDefinition();
        var staged = await StageAsync(definition);

        var loaded = CartridgeStager.FromCartridge(staged.Validation.Cartridge!, staged.GcartFolder);
        var restaged = await StageAsync(loaded);

        Assert.IsTrue(restaged.IsValid, string.Join(" | ", restaged.Validation.Issues));
        Assert.AreEqual(definition.Name, loaded.Name);
        Assert.AreEqual("2020-12-10", loaded.ReleaseDate);
    }

    private sealed class SyncProgress(Action<WriteProgress> report) : IProgress<WriteProgress>
    {
        public void Report(WriteProgress value) => report(value);
    }
}
