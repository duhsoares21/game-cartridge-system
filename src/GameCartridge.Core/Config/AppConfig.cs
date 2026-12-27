using GameCartridge.Core.Devices;

namespace GameCartridge.Core.Config;

/// <summary>Contents of <c>config.json</c>. Every value has a safe default.</summary>
public sealed class AppConfig
{
    public List<string> Drives { get; set; } = ["A:", "B:"];

    /// <summary>Stop Windows AutoPlay (Explorer windows) for the cartridge drives while the launcher runs.</summary>
    public bool SuppressAutoPlay { get; set; } = true;

    /// <summary>Folder with the virtual carts (<c>.vcart</c>). Null means <c>Documents\Virtual Carts</c>.</summary>
    public string? VirtualCartsFolder { get; set; }

    public string GetVirtualCartsFolder() => VirtualCartsFolder
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Virtual Carts");

    public StartupConfig Startup { get; set; } = new();

    public UiConfig Ui { get; set; } = new();

    public AudioConfig Audio { get; set; } = new();

    public LaunchConfig Launch { get; set; } = new();

    /// <summary>Clamps and normalizes values that a user may have edited by hand.</summary>
    public AppConfig Normalize()
    {
        Drives = (Drives ?? [])
            .Select(DriveName.Normalize)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (Drives.Count == 0)
            Drives = ["A:", "B:"];

        VirtualCartsFolder = Path.IsPathFullyQualified(VirtualCartsFolder ?? "") ? VirtualCartsFolder : null;
        Startup ??= new StartupConfig();
        Ui ??= new UiConfig();
        Audio ??= new AudioConfig();
        Launch ??= new LaunchConfig();

        Audio.Volume = double.IsFinite(Audio.Volume) ? Math.Clamp(Audio.Volume, 0, 1) : 0.8;
        Ui.Width = Ui.Width is >= 640 and <= 10000 ? Ui.Width : null;
        Ui.Height = Ui.Height is >= 480 and <= 10000 ? Ui.Height : null;
        Ui.EscapeAction = Ui.EscapeAction is "close" or "minimize" or "tray" ? Ui.EscapeAction : "minimize";
        Launch.CountdownSeconds = Math.Clamp(Launch.CountdownSeconds, 0, 10);
        Launch.StartTimeoutSeconds = Math.Clamp(Launch.StartTimeoutSeconds, 10, 600);
        return this;
    }
}

public sealed class StartupConfig
{
    public bool LaunchAtLogin { get; set; }

    public bool MinimizeToTray { get; set; } = true;
}

public sealed class UiConfig
{
    public bool RememberWindowSize { get; set; } = true;

    public bool AlwaysOnTop { get; set; }

    public bool Fullscreen { get; set; }

    public double? Width { get; set; }

    public double? Height { get; set; }

    /// <summary><c>minimize</c>, <c>tray</c> or <c>close</c>.</summary>
    public string EscapeAction { get; set; } = "minimize";
}

public sealed class AudioConfig
{
    public bool Enabled { get; set; } = true;

    public double Volume { get; set; } = 0.8;
}

public sealed class LaunchConfig
{
    /// <summary>Seconds the launch screen waits (cancellable) before the game is requested.</summary>
    public int CountdownSeconds { get; set; } = 3;

    /// <summary>How long to wait for the platform to report the game as running.</summary>
    public int StartTimeoutSeconds { get; set; } = 90;
}
