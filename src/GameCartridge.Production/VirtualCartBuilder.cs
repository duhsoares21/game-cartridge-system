using GameCartridge.Core.IO;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Virtual;

namespace GameCartridge.Production;

/// <summary>Turns a cartridge (floppy, folder or cached copy) into a <c>.vcart</c> file with its own floppy icon.</summary>
public static class VirtualCartBuilder
{
    /// <returns>The validation result; the file was written only if it is loaded.</returns>
    public static async Task<CartridgeReadResult> BuildAsync(string cartridgeRoot, string target, ILog log)
    {
        var cartridge = await new CartridgeReader(PhysicalFileSystem.Instance, log).ReadAsync(cartridgeRoot, CancellationToken.None);
        if (!cartridge.IsLoaded)
            return cartridge;

        var appearance = cartridge.Cartridge!.Appearance;
        var icon = FloppyIcon.CreateIco(cartridge.GetAsset(CartridgeAssetKind.Label)!.FullPath, appearance?.AccentColor, appearance?.PrimaryColor);
        VirtualCartFile.Write(target, cartridge, icon);
        log.Info("VirtualCarts", "Virtual cart saved", ("file", target), ("cartridgeId", cartridge.Cartridge.CartridgeId));
        return cartridge;
    }
}
