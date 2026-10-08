using System.Text.Json;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using Microsoft.Win32;

namespace GameCartridge.Windows.Launchers;

/// <summary>An installed Epic game, from the launcher's <c>*.item</c> manifest.</summary>
public sealed record EpicManifest(
    string AppName,
    string InstallLocation,
    string? LaunchExecutable,
    string? CatalogNamespace,
    string? CatalogItemId,
    string? DisplayName);

/// <summary>
/// Epic Games Store. The cartridge id is the AppName. Installed games are read from the Epic
/// launcher manifests; the game is started through <c>com.epicgames.launcher://apps/…?action=launch</c>.
/// </summary>
public sealed class EpicLauncher(ILog log, string? manifestsFolder = null) : IGameLauncher, IGameRunTracker
{
    private const string Category = "Epic";

    private readonly string _manifestsFolder = manifestsFolder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

    public string OriginType => Platforms.Epic;

    public GameAvailability CheckAvailability(GameOrigin origin)
    {
        if (!IsLauncherInstalled())
            return GameAvailability.ProviderMissing;

        var manifest = FindManifest(origin.Id);
        return manifest is not null && Directory.Exists(manifest.InstallLocation)
            ? GameAvailability.Installed
            : GameAvailability.NotInstalled;
    }

    public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        if (!IsLauncherInstalled())
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.ProviderNotInstalled, "The Epic Games Launcher is not available on this PC."));

        var manifest = FindManifest(origin.Id);
        if (manifest is null)
            return Task.FromResult(LaunchResult.Fail(LaunchErrorCode.GameNotFound, "This game is not installed in the Epic Games Launcher."));

        cancellationToken.ThrowIfCancellationRequested();
        var uri = BuildLaunchUri(manifest);
        log.Info(Category, "Launching", ("uri", uri));
        return Task.FromResult(ShellOpen.Uri(uri, log, Category));
    }

    public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var manifest = FindManifest(origin.Id);
        if (manifest is null)
            return Task.FromResult(false);

        return ProcessTools.WaitForAnyAsync(() => FindGameProcesses(manifest), timeout, cancellationToken);
    }

    public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken)
    {
        var manifest = FindManifest(origin.Id);
        return manifest is null
            ? Task.CompletedTask
            : ProcessTools.WaitForAllExitAsync(() => FindGameProcesses(manifest), cancellationToken);
    }

    /// <summary>Uses <c>namespace:catalogItemId:appName</c> when known (current launcher), otherwise the AppName.</summary>
    internal static string BuildLaunchUri(EpicManifest manifest)
    {
        var target = manifest is { CatalogNamespace: { Length: > 0 } ns, CatalogItemId: { Length: > 0 } item }
            ? $"{ns}:{item}:{manifest.AppName}"
            : manifest.AppName;
        return $"com.epicgames.launcher://apps/{Uri.EscapeDataString(target)}?action=launch&silent=true";
    }

    /// <summary>Accepts the plain AppName or the full <c>namespace:catalogItemId:appName</c> form.</summary>
    internal EpicManifest? FindManifest(string id)
    {
        var appName = id.Split(':').Last();
        foreach (var manifest in ReadManifests())
        {
            if (string.Equals(manifest.AppName, appName, StringComparison.OrdinalIgnoreCase))
                return manifest;
        }

        return null;
    }

    internal IEnumerable<EpicManifest> ReadManifests()
    {
        if (!Directory.Exists(_manifestsFolder))
            yield break;

        foreach (var file in Directory.EnumerateFiles(_manifestsFolder, "*.item"))
        {
            EpicManifest? manifest = null;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var root = document.RootElement;
                string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

                if (Text("AppName") is { Length: > 0 } appName && Text("InstallLocation") is { Length: > 0 } location)
                    manifest = new EpicManifest(appName, location, Text("LaunchExecutable"), Text("CatalogNamespace"), Text("CatalogItemId"), Text("DisplayName"));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                log.Debug(Category, "Skipping unreadable manifest", ("file", file), ("error", ex.Message));
            }

            if (manifest is not null)
                yield return manifest;
        }
    }

    private bool IsLauncherInstalled()
    {
        using var protocol = Registry.ClassesRoot.OpenSubKey("com.epicgames.launcher");
        return protocol is not null || Directory.Exists(_manifestsFolder);
    }

    private static IReadOnlyList<System.Diagnostics.Process> FindGameProcesses(EpicManifest manifest)
    {
        var folder = Path.GetFullPath(manifest.InstallLocation).TrimEnd('\\') + "\\";
        return ProcessTools.Find(pid =>
            ProcessTools.GetImagePath(pid) is { } image && image.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
    }
}
