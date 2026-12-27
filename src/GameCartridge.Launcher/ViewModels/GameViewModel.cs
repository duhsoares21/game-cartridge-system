using System.Collections.ObjectModel;
using System.Windows.Input;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Session;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

public enum GameScreen
{
    Empty,
    Reading,
    Loaded,
    Error,
    Removed
}

/// <summary>State of the Game tab. Which cartridge is shown is decided by <see cref="MainWindowViewModel"/>.</summary>
public sealed class GameViewModel : ObservableObject
{
    private GameScreen _screen = GameScreen.Empty;
    private string _readingDrive = "";
    private string _readingStep = "";
    private double _readingProgress;
    private string _errorTitle = "";
    private string _errorMessage = "";
    private string? _errorDetail;
    private string _removedText = "";
    private CartridgeViewModel? _cartridge;
    private string? _presentedDrive;
    private OriginOptionViewModel? _selectedOrigin;
    private bool _isLaunching;

    private bool _isVirtual;

    public GameViewModel(ICommand play, ICommand readCartridge, ICommand? showVirtualCarts = null, ICommand? eject = null)
    {
        PlayCommand = play;
        ReadCartridgeCommand = readCartridge;
        ShowVirtualCartsCommand = showVirtualCarts;
        EjectCommand = eject;
    }

    public ICommand PlayCommand { get; }

    public ICommand ReadCartridgeCommand { get; }

    /// <summary>Null when virtual carts are not available (previews).</summary>
    public ICommand? ShowVirtualCartsCommand { get; }

    public bool HasVirtualCarts => ShowVirtualCartsCommand is not null;

    /// <summary>Closes the open virtual cart.</summary>
    public ICommand? EjectCommand { get; }

    public ObservableCollection<DriveChipViewModel> Drives { get; } = [];

    public ObservableCollection<OriginOptionViewModel> Origins { get; } = [];

    public GameScreen Screen
    {
        get => _screen;
        private set
        {
            if (SetProperty(ref _screen, value))
                OnPropertiesChanged(nameof(IsEmpty), nameof(IsReading), nameof(IsLoaded), nameof(IsError), nameof(IsRemoved));
        }
    }

    public bool IsEmpty => Screen == GameScreen.Empty;

    public bool IsReading => Screen == GameScreen.Reading;

    public bool IsLoaded => Screen == GameScreen.Loaded;

    public bool IsError => Screen == GameScreen.Error;

    public bool IsRemoved => Screen == GameScreen.Removed;

    // ---- reading ----

    public string ReadingDrive
    {
        get => _readingDrive;
        private set => SetProperty(ref _readingDrive, value);
    }

    public string ReadingStep
    {
        get => _readingStep;
        private set => SetProperty(ref _readingStep, value);
    }

    public double ReadingProgress
    {
        get => _readingProgress;
        private set => SetProperty(ref _readingProgress, value);
    }

    // ---- error / removed ----

    public string ErrorTitle
    {
        get => _errorTitle;
        private set => SetProperty(ref _errorTitle, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public string? ErrorDetail
    {
        get => _errorDetail;
        private set
        {
            if (SetProperty(ref _errorDetail, value))
                OnPropertyChanged(nameof(HasErrorDetail));
        }
    }

    public bool HasErrorDetail => !string.IsNullOrEmpty(ErrorDetail);

    public string RemovedText
    {
        get => _removedText;
        private set => SetProperty(ref _removedText, value);
    }

    // ---- loaded ----

    public CartridgeViewModel? Cartridge
    {
        get => _cartridge;
        private set => SetProperty(ref _cartridge, value);
    }

    /// <summary>Drive holding the presented cartridge, or null when it is shown from the collection only.</summary>
    public string? PresentedDrive
    {
        get => _presentedDrive;
        private set
        {
            if (SetProperty(ref _presentedDrive, value))
                OnPropertiesChanged(nameof(IsInserted), nameof(StatusText), nameof(CenterText), nameof(PlayHint));
        }
    }

    public bool IsInserted => PresentedDrive is not null;

    /// <summary>The presented cartridge is an open virtual cart, not a disk.</summary>
    public bool IsVirtual
    {
        get => _isVirtual;
        private set => SetProperty(ref _isVirtual, value);
    }

    public string StatusText => IsInserted ? $"LOADED  ·  {PresentedDrive}" : "NOT INSERTED";

    public string CenterText => IsInserted ? "CARTRIDGE READY" : "INSERT CARTRIDGE TO PLAY";

    public bool ShowDriveSelector => Drives.Count > 1;

    public bool ShowStoreSelector => Origins.Count(o => o.IsLaunchable) > 1;

    public OriginOptionViewModel? SelectedOrigin
    {
        get => _selectedOrigin;
        private set
        {
            if (!SetProperty(ref _selectedOrigin, value))
                return;

            foreach (var origin in Origins)
                origin.IsSelected = origin == value;
            OnPropertiesChanged(nameof(PlayHint), nameof(IsPlayReady));
        }
    }

    public bool IsLaunching
    {
        get => _isLaunching;
        set
        {
            if (SetProperty(ref _isLaunching, value))
                OnPropertyChanged(nameof(IsPlayReady));
        }
    }

    /// <summary>Visual state of Play. The button stays clickable to explain what is missing.</summary>
    public bool IsPlayReady => IsInserted && SelectedOrigin?.IsLaunchable == true && !IsLaunching;

    public string PlayHint
    {
        get
        {
            if (Cartridge is null)
                return "";
            if (!IsInserted)
                return "INSERT THE CARTRIDGE TO PLAY";
            if (SelectedOrigin is null)
                return "GAME NOT INSTALLED ON THIS PC";
            if (!SelectedOrigin.IsLaunchable)
                return SelectedOrigin.StatusText.ToUpperInvariant();
            return Cartridge.LaunchHint;
        }
    }

    // ---- transitions ----

    public void ShowEmpty()
    {
        Cartridge = null;
        PresentedDrive = null;
        Screen = GameScreen.Empty;
    }

    public void ShowReading(DriveSlot slot)
    {
        ReadingDrive = slot.DisplayName;
        ReadingStep = slot.Step switch
        {
            LoadingStep.Detecting => "Detecting media...",
            LoadingStep.ReadingMetadata => "Reading metadata...",
            LoadingStep.Validating => "Validating metadata...",
            LoadingStep.LoadingAssets => "Loading artwork...",
            _ => "Reading..."
        };
        ReadingProgress = Math.Round(slot.Progress * 100);
        Cartridge = null;
        PresentedDrive = null;
        Screen = GameScreen.Reading;
    }

    public void ShowError(DriveSlot slot)
    {
        var code = slot.Failure?.ErrorCode ?? Core.Format.CartridgeErrorCode.InvalidJson;
        var (title, message) = slot.IsVirtual ? CartridgeMessages.DescribeVirtual(code) : CartridgeMessages.Describe(code);
        ErrorTitle = title;
        ErrorMessage = message;
        ErrorDetail = slot.Failure is null
            ? null
            : (slot.VirtualPath ?? $"Drive {slot.Drive}") + "\n" + string.Join("\n", slot.Failure.Issues.Select(i =>
                $"{(i.Severity == Core.Format.IssueSeverity.Error ? "Error" : "Warning")} {i.Code}{(i.Field is null ? "" : $" [{i.Field}]")}: {i.Message}"));
        Cartridge = null;
        PresentedDrive = null;
        Screen = GameScreen.Error;
    }

    public void ShowRemoved(string title)
    {
        RemovedText = title;
        PresentedDrive = null;
        Screen = GameScreen.Removed;
    }

    public void ShowLoaded(CartridgeViewModel cartridge, string? drive, IReadOnlyList<OriginOptionViewModel> origins, bool isVirtual = false)
    {
        IsVirtual = isVirtual;
        var changed = Cartridge != cartridge;
        Cartridge = cartridge;
        PresentedDrive = drive;

        // Availability may change while shown (game installed, executable located): always refresh,
        // but keep the store the player picked when it is still launchable.
        var previous = changed ? null : SelectedOrigin?.Origin.Type;
        Origins.Clear();
        foreach (var origin in origins)
            Origins.Add(origin);
        SelectedOrigin = origins.FirstOrDefault(o => o.IsLaunchable && o.Origin.Type == previous)
                         ?? origins.FirstOrDefault(o => o.IsLaunchable);

        OnPropertiesChanged(nameof(ShowStoreSelector), nameof(PlayHint), nameof(IsPlayReady));
        Screen = GameScreen.Loaded;
        _ = cartridge.EnsureImagesAsync();
    }

    public void SelectOrigin(OriginOptionViewModel origin)
    {
        if (origin.IsLaunchable)
            SelectedOrigin = origin;
    }

    public void SetDrives(IEnumerable<DriveChipViewModel> drives)
    {
        Drives.Clear();
        foreach (var drive in drives)
            Drives.Add(drive);
        OnPropertyChanged(nameof(ShowDriveSelector));
    }
}

public sealed class DriveChipViewModel(string drive, string title, bool isSelected, ICommand select, bool compact = false) : ObservableObject
{
    public string Drive { get; } = drive;

    /// <summary>Empty when there is only room for the drive name.</summary>
    public string Title { get; } = compact ? "" : title;

    public string FullTitle { get; } = title;

    public bool IsSelected { get; } = isSelected;

    public ICommand SelectCommand { get; } = select;
}

public sealed class OriginOptionViewModel : ObservableObject
{
    private bool _isSelected;

    public OriginOptionViewModel(GameOrigin origin, GameAvailability availability, bool hasLauncher, Action<OriginOptionViewModel> select)
    {
        Origin = origin;
        Availability = availability;
        IsLaunchable = hasLauncher && availability is GameAvailability.Installed or GameAvailability.Unknown;
        DisplayName = Platforms.DisplayName(origin.Type);
        Icon = Infrastructure.PlatformIcons.Get(origin.Type);
        StatusText = !hasLauncher
            ? $"{DisplayName} support is coming soon"
            : availability switch
            {
                GameAvailability.ProviderMissing => $"{DisplayName} is not available on this PC",
                GameAvailability.NotInstalled => $"Not installed on {DisplayName}",
                _ => "Installed"
            };
        SelectCommand = new RelayCommand(() => select(this));
    }

    public GameOrigin Origin { get; }

    public GameAvailability Availability { get; }

    public bool IsLaunchable { get; }

    public string DisplayName { get; }

    public string DisplayNameUpper => DisplayName.ToUpperInvariant();

    public Avalonia.Media.Geometry Icon { get; }

    public string StatusText { get; }

    public ICommand SelectCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
