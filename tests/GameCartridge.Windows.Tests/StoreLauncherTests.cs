using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Windows.Launchers;

namespace GameCartridge.Windows.Tests;

[TestClass]
public sealed class StoreLauncherTests
{
    [TestMethod]
    public void Xbox_PackageFamilyName_IsTheAumidPrefix()
    {
        Assert.AreEqual("Microsoft.Fairlightbasegame_8wekyb3d8bbwe",
            XboxLauncher.PackageFamilyName("Microsoft.Fairlightbasegame_8wekyb3d8bbwe!AppGearsofWarEDayShipping"));
    }

    [TestMethod]
    public void Xbox_UninstalledPackage_IsNotInstalled()
    {
        var launcher = new XboxLauncher(NullLog.Instance);

        var availability = launcher.CheckAvailability(new GameOrigin("xbox", "Gcs.DoesNotExist_0000000000000!Game"));

        Assert.AreEqual(GameAvailability.NotInstalled, availability);
    }

    [TestMethod]
    public void Epic_ManifestIsFound_ByAppNameOrFullId()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gcs-epic", Guid.NewGuid().ToString("N"));
        var install = Path.Combine(folder, "Games", "Fortnite");
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(folder, "ABC.item"), $$"""
            {
              "DisplayName": "Fortnite",
              "AppName": "Fortnite",
              "InstallLocation": "{{install.Replace("\\", "\\\\")}}",
              "LaunchExecutable": "FortniteGame/Binaries/Win64/FortniteLauncher.exe",
              "CatalogNamespace": "fn",
              "CatalogItemId": "4fe75bbc5a674f4f9b356b5c90567da5"
            }
            """);
        File.WriteAllText(Path.Combine(folder, "broken.item"), "{ not json");

        try
        {
            var launcher = new EpicLauncher(NullLog.Instance, folder);

            Assert.AreEqual(GameAvailability.Installed, launcher.CheckAvailability(new GameOrigin("epic", "Fortnite")));
            Assert.AreEqual(GameAvailability.Installed, launcher.CheckAvailability(new GameOrigin("epic", "fn:4fe75bbc5a674f4f9b356b5c90567da5:Fortnite")));
            Assert.AreEqual(GameAvailability.NotInstalled, launcher.CheckAvailability(new GameOrigin("epic", "Other")));

            var uri = EpicLauncher.BuildLaunchUri(launcher.FindManifest("Fortnite")!);
            Assert.AreEqual("com.epicgames.launcher://apps/fn%3A4fe75bbc5a674f4f9b356b5c90567da5%3AFortnite?action=launch&silent=true", uri);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void Epic_WithoutCatalogIds_UsesAppName()
    {
        var uri = EpicLauncher.BuildLaunchUri(new EpicManifest("Sugar", @"C:\Games\Sugar", null, null, null, null));

        Assert.AreEqual("com.epicgames.launcher://apps/Sugar?action=launch&silent=true", uri);
    }
}

[TestClass]
public sealed class DirectLauncherTests
{
    [TestMethod]
    public void Direct_IsInstalledOnlyWhenMappedToAnExistingExecutable()
    {
        var paths = new GameCartridge.Core.Config.AppPaths(Path.Combine(Path.GetTempPath(), "gcs-direct", Guid.NewGuid().ToString("N")));
        var launcher = new DirectLauncher(paths, NullLog.Instance);
        var quake = new GameOrigin("direct", "quake");

        Assert.AreEqual(GameAvailability.NotInstalled, launcher.CheckAvailability(quake));

        launcher.Store.Set("quake", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        Assert.AreEqual(GameAvailability.Installed, launcher.CheckAvailability(new GameOrigin("direct", "QUAKE")));

        launcher.Store.Set("quake", @"C:\does\not\exist.exe");
        Assert.AreEqual(GameAvailability.NotInstalled, launcher.CheckAvailability(quake));
    }
}
