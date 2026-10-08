using System.Windows.Input;
using GameCartridge.Core.Config;
using GameCartridge.Core.Devices;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

public sealed record EscapeOption(string Value, string Text)
{
    public static IReadOnlyList<EscapeOption> All { get; } =
    [
        new("minimize", "Minimize the window"),
        new("tray", "Hide to the notification area"),
        new("close", "Exit the launcher")
    ];

    public override string ToString() => Text;
}

/// <summary>Edits a copy of <c>config.json</c>; nothing changes until Save.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action _saved;
    private string _drives;
    private string? _drivesError;

    public SettingsViewModel(AppConfig config, Action saved, Action close)
    {
        _config = config;
        _saved = saved;
        _drives = string.Join(", ", config.Drives);
        SuppressAutoPlay = config.SuppressAutoPlay;
        AudioEnabled = config.Audio.Enabled;
        Volume = config.Audio.Volume;
        LaunchAtLogin = config.Startup.LaunchAtLogin;
        MinimizeToTray = config.Startup.MinimizeToTray;
        AlwaysOnTop = config.Ui.AlwaysOnTop;
        CountdownSeconds = config.Launch.CountdownSeconds;
        Escape = EscapeOption.All.FirstOrDefault(e => e.Value == config.Ui.EscapeAction) ?? EscapeOption.All[0];
        SaveCommand = new RelayCommand(() =>
        {
            if (Save())
                close();
        });
        CancelCommand = new RelayCommand(close);
    }

    public string Drives
    {
        get => _drives;
        set => SetProperty(ref _drives, value);
    }

    public string? DrivesError
    {
        get => _drivesError;
        private set
        {
            if (SetProperty(ref _drivesError, value))
                OnPropertyChanged(nameof(HasDrivesError));
        }
    }

    public bool HasDrivesError => DrivesError is not null;

    public bool SuppressAutoPlay { get; set; }

    public bool AudioEnabled { get; set; }

    public double Volume { get; set; }

    public bool LaunchAtLogin { get; set; }

    public bool MinimizeToTray { get; set; }

    public bool AlwaysOnTop { get; set; }

    public decimal CountdownSeconds { get; set; }

    public IReadOnlyList<EscapeOption> EscapeOptions => EscapeOption.All;

    public EscapeOption Escape { get; set; }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public bool Save()
    {
        var parts = Drives.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        var drives = parts.Select(DriveName.Normalize).ToList();
        if (drives.Count == 0 || drives.Any(d => d is null))
        {
            DrivesError = "Enter drive letters separated by commas, e.g. A:, B:";
            return false;
        }

        DrivesError = null;
        _config.Drives = drives.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _config.SuppressAutoPlay = SuppressAutoPlay;
        _config.Audio.Enabled = AudioEnabled;
        _config.Audio.Volume = Volume;
        _config.Startup.LaunchAtLogin = LaunchAtLogin;
        _config.Startup.MinimizeToTray = MinimizeToTray;
        _config.Ui.AlwaysOnTop = AlwaysOnTop;
        _config.Ui.EscapeAction = Escape.Value;
        _config.Launch.CountdownSeconds = (int)CountdownSeconds;
        _config.Normalize();
        _saved();
        return true;
    }
}
