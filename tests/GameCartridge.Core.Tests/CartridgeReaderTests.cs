using GameCartridge.Core.Format;
using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class CartridgeReaderTests
{
    private static CartridgeReader CreateReader(IFileSystem? fileSystem = null) =>
        new(fileSystem ?? PhysicalFileSystem.Instance, NullLog.Instance, delay: (_, _) => Task.CompletedTask);

    [TestMethod]
    public async Task ValidCartridge_IsLoaded()
    {
        using var cartridge = VirtualCartridge.CreateValid();

        var result = await CreateReader().ReadAsync(cartridge.RootPath, CancellationToken.None);

        Assert.AreEqual(CartridgeStatus.Loaded, result.Status, string.Join(" | ", result.Issues));
        Assert.AreEqual("CP2077-001", result.Cartridge!.CartridgeId);
        Assert.AreEqual("steam", result.Cartridge.Origins.Single().Type);
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Banner));
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Label));
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Logo));
        Assert.IsNotNull(result.GetAsset(CartridgeAssetKind.Metadata));
    }

    [TestMethod]
    public async Task NormalFloppy_WithoutGcart_IsNotACartridge()
    {
        var root = Path.Combine(Path.GetTempPath(), "gcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "README.TXT"), "just a floppy");

        try
        {
            var result = await CreateReader().ReadAsync(root, CancellationToken.None);

            Assert.AreEqual(CartridgeStatus.Invalid, result.Status);
            Assert.AreEqual(CartridgeErrorCode.NotACartridge, result.ErrorCode);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [TestMethod]
    public async Task MissingJson_IsMissingMetadata()
    {
        using var cartridge = VirtualCartridge.CreateValid();
        cartridge.Delete("cartridge.json");

        var result = await CreateReader().ReadAsync(cartridge.RootPath, CancellationToken.None);

        Assert.AreEqual(CartridgeErrorCode.MissingMetadata, result.ErrorCode);
    }

    [TestMethod]
    public async Task MissingDrive_IsUnavailable()
    {
        var result = await CreateReader().ReadAsync(@"Q:\does-not-exist-" + Guid.NewGuid(), CancellationToken.None);

        Assert.AreEqual(CartridgeStatus.Unavailable, result.Status);
        Assert.AreEqual(CartridgeErrorCode.DeviceUnavailable, result.ErrorCode);
    }
}
