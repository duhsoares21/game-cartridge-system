using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using Microsoft.Win32;

namespace GameCartridge.Windows.Launchers;

/// <summary>
/// Launches Steam games through <c>steam://rungameid/&lt;AppID&gt;</c> and tracks them through
/// <c>HKCU\Software\Valve\Steam\RunningAppID</c>.
/// </summary>
public sealed partial class SteamLauncher(ILog log) : IGameLauncher, IGameRunTracker
{
    private const string Category = "Steam";
    private const string SteamKey = @"Software\Valve\Steam";

    public string OriginType => Platforms.Steam;

    public GameAvailability CheckAvailability(GameOrigin origin)
    {
        var steamPath = GetSteamPath();
        if (steamPath is null && !IsProtocolRegistered())
            return GameAvailability.ProviderMissing;

        if (IsInstalledPerRegistry(origin.Id))
            return GameAvailability.Installed;

        if (steamPath is not null && FindAppManifest(steamPath, origin.Id) is not null)
            return GameAvailability.Installed;

        return GameAvailability.NotInstalled;
    }

    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        if (!SteamAppId().IsMatch(origin.Id))
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.InvalidIdentifier, $"\"{origin.Id}\" is not a Steam AppID."));

        var availability = CheckAvailability(origin);
        if (availability == GameAvailability.ProviderMissing)
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.ProviderNotInstalled, "Steam is not available on this PC."));

        if (availability == GameAvailability.NotInstalled)
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.GameNotFound, "This game is not installed in Steam."));

        cancellationToken.ThrowIfCancellationRequested();

        var uri = $"steam://rungameid/{origin.Id}";
        log.Info(Category, "Launching", ("uri", uri));
        return Task.FromResult(ShellOpen.Uri(uri, log, Category));
    }

    public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken) =>
        RegistryWatcher.WaitUntilAsync(Registry.CurrentUser, SteamKey,
            key => ReadRunningAppId(key) == origin.Id, timeout, cancellationToken);

    public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken) =>
        RegistryWatcher.WaitUntilAsync(Registry.CurrentUser, SteamKey,
            key => ReadRunningAppId(key) != origin.Id, null, cancellationToken);

    private static string? ReadRunningAppId(RegistryKey key) =>
        key.GetValue("RunningAppID") is int id && id != 0 ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    private static string? GetSteamPath()
    {
        using var user = Registry.CurrentUser.OpenSubKey(SteamKey);
        if (user?.GetValue("SteamPath") is string path && Directory.Exists(path))
            return path.Replace('/', '\\');

        using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
        return machine?.GetValue("InstallPath") is string installPath && Directory.Exists(installPath) ? installPath : null;
    }

    private static bool IsProtocolRegistered()
    {
        using var key = Registry.ClassesRoot.OpenSubKey(@"steam\shell\open\command");
        return key is not null;
    }

    private static bool IsInstalledPerRegistry(string appId)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{SteamKey}\Apps\{appId}");
        return key?.GetValue("Installed") is int installed && installed == 1;
    }

    /// <summary>Looks for <c>steamapps\appmanifest_&lt;id&gt;.acf</c> in every Steam library.</summary>
    internal static string? FindAppManifest(string steamPath, string appId)
    {
        var libraries = new List<string> { steamPath };

        var libraryFile = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(libraryFile))
                libraries.AddRange(ParseLibraryFolders(File.ReadAllText(libraryFile)));
        }
        catch (IOException)
        {
            // Fall back to the main library only.
        }

        return libraries
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(library => Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"))
            .FirstOrDefault(File.Exists);
    }

    internal static IEnumerable<string> ParseLibraryFolders(string vdf) =>
        LibraryPath().Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"));

    [GeneratedRegex(@"^[0-9]{1,10}$")]
    private static partial Regex SteamAppId();

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPath();
}

internal static class ShellOpen
{
    /// <summary>Opens a URI through its registered Windows handler.</summary>
    public static LaunchResult Uri(string uri, ILog log, string category)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return LaunchResult.Ok();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            log.Warn(category, "Launch denied by user", ("uri", uri));
            return LaunchResult.Fail(LaunchErrorCode.LaunchDenied, "The launch was cancelled.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 1155) // FILE_NOT_FOUND, NO_ASSOCIATION
        {
            log.Warn(category, "No handler for URI", ("uri", uri), ("error", ex.Message));
            return LaunchResult.Fail(LaunchErrorCode.ProviderNotInstalled, "The game platform is not available on this PC.");
        }
        catch (Exception ex)
        {
            log.Error(category, "Launch failed", ex, ("uri", uri));
            return LaunchResult.Fail(LaunchErrorCode.LaunchFailed, "The game could not be started.");
        }
    }
}
