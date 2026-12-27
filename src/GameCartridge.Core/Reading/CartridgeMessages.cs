using GameCartridge.Core.Format;

namespace GameCartridge.Core.Reading;

/// <summary>User-facing title and explanation for each cartridge error code.</summary>
public static class CartridgeMessages
{
    /// <summary>Messages for a virtual cart file, where nothing is inserted or removed.</summary>
    public static (string Title, string Message) DescribeVirtual(CartridgeErrorCode code) => code switch
    {
        CartridgeErrorCode.NotACartridge or CartridgeErrorCode.MissingMetadata =>
            ("UNKNOWN FILE", "This file is not a valid virtual cart."),
        CartridgeErrorCode.UnsupportedVersion =>
            ("UNSUPPORTED VIRTUAL CART", "This virtual cart was made for a newer version of Game Cartridge System."),
        CartridgeErrorCode.UnsupportedOrigin =>
            ("UNSUPPORTED PLATFORM", "This virtual cart's game platform is not supported by this launcher."),
        CartridgeErrorCode.ReadError or CartridgeErrorCode.DeviceUnavailable or CartridgeErrorCode.Cancelled =>
            ("UNABLE TO OPEN VIRTUAL CART", "The file was moved, deleted, or is in use by another program."),
        _ =>
            ("INVALID VIRTUAL CART", "This virtual cart is damaged or was created incorrectly.")
    };

    public static (string Title, string Message) Describe(CartridgeErrorCode code) => code switch
    {
        CartridgeErrorCode.NotACartridge or CartridgeErrorCode.MissingMetadata =>
            ("UNKNOWN CARTRIDGE", "This disk is not a valid Game Cartridge."),
        CartridgeErrorCode.UnsupportedVersion =>
            ("UNSUPPORTED CARTRIDGE", "This cartridge was made for a newer version of Game Cartridge System."),
        CartridgeErrorCode.UnsupportedOrigin =>
            ("UNSUPPORTED PLATFORM", "This cartridge's game platform is not supported by this launcher."),
        CartridgeErrorCode.ReadError =>
            ("UNABLE TO READ CARTRIDGE", "The disk may be damaged or the drive may have lost contact."),
        CartridgeErrorCode.DeviceUnavailable or CartridgeErrorCode.Cancelled =>
            ("CARTRIDGE UNAVAILABLE", "The disk was removed or the drive is not ready."),
        _ =>
            ("INVALID CARTRIDGE", "This cartridge is damaged or was written incorrectly.")
    };
}
