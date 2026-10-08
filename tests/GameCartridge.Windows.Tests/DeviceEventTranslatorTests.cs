using GameCartridge.Core.Devices;
using GameCartridge.Windows.Devices;
using GameCartridge.Windows.Launchers;

namespace GameCartridge.Windows.Tests;

[TestClass]
public sealed class DeviceEventTranslatorTests
{
    private const int Arrival = 0x8000;
    private const int RemoveComplete = 0x8004;
    private const int QueryRemove = 0x8001;
    private const int Volume = 2;
    private const int DeviceInterface = 5;

    [TestMethod]
    public void UnitMask_MapsBitsToDriveLetters()
    {
        CollectionAssert.AreEqual(new[] { "A:" }, DeviceEventTranslator.DrivesFromUnitMask(0b1).ToArray());
        CollectionAssert.AreEqual(new[] { "A:", "B:" }, DeviceEventTranslator.DrivesFromUnitMask(0b11).ToArray());
        CollectionAssert.AreEqual(new[] { "Z:" }, DeviceEventTranslator.DrivesFromUnitMask(1u << 25).ToArray());
        Assert.IsEmpty(DeviceEventTranslator.DrivesFromUnitMask(0));
    }

    [TestMethod]
    public void VolumeArrival_IsTranslated()
    {
        var result = DeviceEventTranslator.TranslateVolumeBroadcast(Arrival, Volume, 0b1, flags: 1);

        Assert.HasCount(1, result);
        Assert.AreEqual(new DeviceNotification(DeviceChangeKind.Arrival, "A:", DeviceEventSource.DeviceBroadcast), result[0]);
    }

    [TestMethod]
    public void VolumeRemoval_IsTranslated()
    {
        var result = DeviceEventTranslator.TranslateVolumeBroadcast(RemoveComplete, Volume, 0b10, flags: 1);

        Assert.AreEqual(DeviceChangeKind.Removal, result.Single().Kind);
        Assert.AreEqual("B:", result.Single().Drive);
    }

    [TestMethod]
    public void NonVolumeDevices_AreIgnored()
    {
        // A random USB device (e.g. a mouse) arrives as a device interface, not a volume.
        Assert.IsEmpty(DeviceEventTranslator.TranslateVolumeBroadcast(Arrival, DeviceInterface, 0b1, 0));
    }

    [TestMethod]
    public void NetworkVolumes_AreIgnored()
    {
        Assert.IsEmpty(DeviceEventTranslator.TranslateVolumeBroadcast(Arrival, Volume, 0b1, flags: 2));
    }

    [TestMethod]
    public void OtherDeviceChangeEvents_AreIgnored()
    {
        Assert.IsEmpty(DeviceEventTranslator.TranslateVolumeBroadcast(QueryRemove, Volume, 0b1, 1));
    }

    [TestMethod]
    [DataRow(0x20, @"A:\", DeviceChangeKind.Arrival)]
    [DataRow(0x100, @"B:\", DeviceChangeKind.Arrival)]
    [DataRow(0x40, @"A:\", DeviceChangeKind.Removal)]
    [DataRow(0x80, @"A:\", DeviceChangeKind.Removal)]
    public void ShellMediaEvents_AreTranslated(int shellEvent, string path, DeviceChangeKind expected)
    {
        var result = DeviceEventTranslator.TranslateShellEvent(shellEvent, path);

        Assert.IsNotNull(result);
        Assert.AreEqual(expected, result.Value.Kind);
        Assert.AreEqual(path[..2], result.Value.Drive);
    }

    [TestMethod]
    public void ShellEvents_WithoutDrivePath_AreIgnored()
    {
        Assert.IsNull(DeviceEventTranslator.TranslateShellEvent(0x20, null));
        Assert.IsNull(DeviceEventTranslator.TranslateShellEvent(0x20, @"\\server\share"));
        Assert.IsNull(DeviceEventTranslator.TranslateShellEvent(0x2, @"A:\")); // SHCNE_DELETE
    }

    [TestMethod]
    public void SteamLibraryFolders_AreParsed()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"		"C:\\Program Files (x86)\\Steam"
                }
                "1"
                {
                    "path"		"D:\\SteamLibrary"
                }
            }
            """;

        CollectionAssert.AreEqual(
            new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" },
            SteamLauncher.ParseLibraryFolders(vdf).ToArray());
    }
}
