using System.Text.Json.Nodes;
using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class ValidationTests
{
    private static Task<CartridgeReadResult> ReadAsync(VirtualCartridge cartridge) =>
        new CartridgeReader(PhysicalFileSystem.Instance, NullLog.Instance, delay: (_, _) => Task.CompletedTask)
            .ReadAsync(cartridge.RootPath, CancellationToken.None);

    [TestMethod]
    [DataRow("banner.jpg")]
    [DataRow("label.jpg")]
    [DataRow("logo.png")]
    public async Task MissingRequiredArtwork_IsInvalid(string file)
    {
        using var cartridge = VirtualCartridge.CreateValid();
        cartridge.Delete(file);

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeStatus.Invalid, result.Status);
        Assert.AreEqual(CartridgeErrorCode.MissingAsset, result.ErrorCode);
    }

    [TestMethod]
    public async Task MissingOptionalBackground_ThatIsReferenced_IsInvalid()
    {
        using var cartridge = VirtualCartridge.CreateValid(j => j["artwork"]!["background"] = "bg.jpg");

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeErrorCode.MissingAsset, result.ErrorCode);
    }

    [TestMethod]
    public async Task ReferencedAudio_MustExist()
    {
        using var cartridge = VirtualCartridge.CreateValid(j => j["audio"] = new JsonObject { ["file"] = "insert.wav" });

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeErrorCode.MissingAsset, result.ErrorCode);
    }

    [TestMethod]
    public async Task OptionalAssets_AreReturned_WhenPresent()
    {
        using var cartridge = VirtualCartridge.CreateValid(j =>
        {
            j["artwork"]!["background"] = "bg.jpg";
            j["audio"] = new JsonObject { ["file"] = "theme.mp3", ["mode"] = "bgm" };
        });
        cartridge.WriteFile("bg.jpg", VirtualCartridge.Jpeg).WriteFile("theme.mp3", [0x49, 0x44, 0x33, 0x04]);

        var result = await ReadAsync(cartridge);

        Assert.IsTrue(result.IsLoaded, string.Join(" | ", result.Issues));
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Background));
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Audio));
    }

    [TestMethod]
    public async Task FakeImage_IsInvalidAsset()
    {
        using var cartridge = VirtualCartridge.CreateValid();
        cartridge.WriteText("banner.jpg", "MZ this is really an executable");

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeErrorCode.InvalidAsset, result.ErrorCode);
    }

    [TestMethod]
    public async Task OversizedAsset_IsRejected()
    {
        using var cartridge = VirtualCartridge.CreateValid();
        var big = new byte[CartridgeLayout.MaxAssetBytes + 1];
        VirtualCartridge.Jpeg.CopyTo(big, 0);
        cartridge.WriteFile("banner.jpg", big);

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeErrorCode.AssetTooLarge, result.ErrorCode);
    }

    [TestMethod]
    public async Task UnsupportedVersion_OnDisk_IsUnsupported()
    {
        using var cartridge = VirtualCartridge.CreateValid(j => j["formatVersion"] = 7);

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeStatus.Unsupported, result.Status);
    }

    [TestMethod]
    public async Task InvalidJson_OnDisk_IsInvalid()
    {
        using var cartridge = VirtualCartridge.CreateValid();
        cartridge.WriteText("cartridge.json", "{ not json");

        var result = await ReadAsync(cartridge);

        Assert.AreEqual(CartridgeErrorCode.InvalidJson, result.ErrorCode);
    }

    [TestMethod]
    public async Task AssetsInSubfolders_AreAllowed()
    {
        using var cartridge = VirtualCartridge.CreateValid(j => j["artwork"]!["banner"] = "art/banner.jpg");
        cartridge.WriteFile("art/banner.jpg", VirtualCartridge.Jpeg);

        var result = await ReadAsync(cartridge);

        Assert.IsTrue(result.IsLoaded, string.Join(" | ", result.Issues));
    }

    [TestMethod]
    [DataRow("banner.jpg", true)]
    [DataRow("art/banner.jpg", true)]
    [DataRow(@"art\banner.jpg", true)]
    [DataRow("../banner.jpg", false)]
    [DataRow("..", false)]
    [DataRow("A:banner.jpg", false)]
    [DataRow(@"\\?\C:\x.jpg", false)]
    [DataRow("banner.jpg.", false)]
    [DataRow("", false)]
    [DataRow("a//b.jpg", false)]
    public void PathSafety_Classifies(string path, bool safe)
    {
        Assert.AreEqual(safe, PathSafety.IsSafeRelativePath(path));
    }

    [TestMethod]
    public void PathSafety_ResolveStaysInsideBase()
    {
        var root = Path.Combine(Path.GetTempPath(), "GCART");

        Assert.AreEqual(Path.Combine(root, "art", "b.jpg"), PathSafety.Resolve(root, "art/b.jpg"));
        Assert.IsNull(PathSafety.Resolve(root, "../b.jpg"));
    }

    [TestMethod]
    public void StateMachine_AllowsNormalFlow()
    {
        CartridgeState[] flow =
        [
            CartridgeState.NoCartridge, CartridgeState.Detecting, CartridgeState.Reading,
            CartridgeState.Validating, CartridgeState.Loaded, CartridgeState.Removing, CartridgeState.NoCartridge
        ];

        for (var i = 0; i < flow.Length - 1; i++)
            Assert.IsTrue(CartridgeStateMachine.CanTransition(flow[i], flow[i + 1]), $"{flow[i]} -> {flow[i + 1]}");
    }

    [TestMethod]
    [DataRow(CartridgeState.NoCartridge, CartridgeState.Loaded)]
    [DataRow(CartridgeState.NoCartridge, CartridgeState.Removing)]
    [DataRow(CartridgeState.Loaded, CartridgeState.Reading)]
    [DataRow(CartridgeState.Removing, CartridgeState.Loaded)]
    [DataRow(CartridgeState.Detecting, CartridgeState.Loaded)]
    public void StateMachine_RejectsIllegalTransitions(CartridgeState from, CartridgeState to)
    {
        Assert.IsFalse(CartridgeStateMachine.CanTransition(from, to));
    }
}
