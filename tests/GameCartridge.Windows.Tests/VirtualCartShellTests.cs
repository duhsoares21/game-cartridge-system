using GameCartridge.Core.Logging;
using GameCartridge.Windows.Shell;
using Microsoft.Win32;

namespace GameCartridge.Windows.Tests;

[TestClass]
public sealed class VirtualCartShellTests
{
    [TestMethod]
    public void Register_AssociatesTheExtension_WithTheIconOfEachFile()
    {
        var key = @"Software\GameCartridgeTests\" + Guid.NewGuid().ToString("N");
        try
        {
            VirtualCartShell.Register(@"C:\Apps\Game Cartridge\GameCartridge.exe", NullLog.Instance, key);

            string? Read(string path) => Registry.CurrentUser.OpenSubKey($@"{key}\{path}")?.GetValue(null) as string;
            var progId = Read(".vcart");
            Assert.IsNotNull(progId);
            Assert.AreEqual("%1", Read($@"{progId}\DefaultIcon"));
            Assert.AreEqual(@"""C:\Apps\Game Cartridge\GameCartridge.exe"" ""%1""", Read($@"{progId}\shell\open\command"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\GameCartridgeTests", throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public async Task SecondInstance_HandsItsFileToTheFirst()
    {
        var name = "GameCartridgeTests." + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.Acquire(name: name);
        Assert.IsTrue(first.IsFirstInstance);
        var received = System.Threading.Channels.Channel.CreateUnbounded<string?>();
        first.ListenForActivation(file => received.Writer.TryWrite(file));

        foreach (var file in new[] { @"C:\Carts\Pokémon – 1.vcart", @"C:\Carts\two.vcart", null })
        {
            using var second = SingleInstance.Acquire(file, name);
            Assert.IsFalse(second.IsFirstInstance);
            Assert.AreEqual(file, await received.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        }
    }
}
