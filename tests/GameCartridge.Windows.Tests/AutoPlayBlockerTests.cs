using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using GameCartridge.Core.Logging;
using GameCartridge.Windows.Shell;

namespace GameCartridge.Windows.Tests;

[TestClass]
public sealed class AutoPlayBlockerTests
{
    [TestMethod]
    public void OnlyCartridgeDrives_AreCancelled()
    {
        var handler = new AutoPlayBlocker.Handler(drive => drive is "A:" or "B:", NullLog.Instance);

        Assert.AreEqual(1, handler.AllowAutoPlay(@"A:\", 0, "GEARS", 0), "S_FALSE cancels AutoPlay");
        Assert.AreEqual(1, handler.AllowAutoPlay(@"b:\", 0, "", 0));
        Assert.AreEqual(0, handler.AllowAutoPlay(@"E:\", 0, "USB STICK", 0), "S_OK lets other drives behave normally");
        Assert.AreEqual(0, handler.AllowAutoPlay("", 0, "", 0));
    }

    [TestMethod]
    public void Registration_AppearsInTheRunningObjectTable_AndIsRemoved()
    {
        // A running launcher may already be registered: compare with the baseline instead of expecting zero.
        var baseline = CountInRunningObjectTable();
        using var blocker = new AutoPlayBlocker(_ => true, NullLog.Instance);

        blocker.Register();
        Assert.IsTrue(blocker.IsRegistered);
        Assert.AreEqual(baseline + 1, CountInRunningObjectTable(), "The QueryCancelAutoPlay class moniker should be registered.");

        blocker.Unregister();
        Assert.IsFalse(blocker.IsRegistered);
        Assert.AreEqual(baseline, CountInRunningObjectTable());
    }

    private static int CountInRunningObjectTable()
    {
        GetRunningObjectTable(0, out var rot);
        rot.EnumRunning(out var monikers);
        CreateBindCtx(0, out var context);
        var batch = new IMoniker[1];
        var count = 0;
        while (monikers.Next(1, batch, IntPtr.Zero) == 0)
        {
            batch[0].GetDisplayName(context, null, out var name);
            if (name.Contains("331F1768-05A9-4DDD-B86E-DAE34DDC998A", StringComparison.OrdinalIgnoreCase))
                count++;
        }

        return count;
    }

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);

    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(int reserved, out IBindCtx context);
}

[TestClass]
public sealed class ExplorerWindowCloserTests
{
    [TestMethod]
    [DataRow("file:///A:/", "A:", true)]
    [DataRow("file:///a:/GCART", "A:", true)]
    [DataRow("file:///B:/", "A:", false)]
    [DataRow("file:///C:/Users", "A:", false)]
    [DataRow("file://server/share", "A:", false)]
    [DataRow("", "A:", false)]
    [DataRow(null, "A:", false)]
    public void RecognisesWindowsOnTheDrive(string? url, string drive, bool expected)
    {
        Assert.AreEqual(expected, ExplorerWindowCloser.IsOnDrive(url, drive));
    }
}
