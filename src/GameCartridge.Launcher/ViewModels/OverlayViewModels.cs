using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Threading;
using GameCartridge.Core.Launching;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

/// <summary>Full-window launch screen: background, logo, progress and Cancel.</summary>
public sealed class LaunchViewModel : ObservableObject
{
    private LaunchState _state = LaunchState.Idle;
    private CartridgeViewModel? _cartridge;
    private TimeSpan _countdown;

    public LaunchViewModel(ICommand cancel, ICommand minimize)
    {
        CancelCommand = cancel;
        MinimizeCommand = minimize;
    }

    /// <summary>Raised when a new countdown starts; the view animates the progress bar.</summary>
    public event EventHandler<TimeSpan>? CountdownStarted;

    public ICommand CancelCommand { get; }

    public ICommand MinimizeCommand { get; }

    public CartridgeViewModel? Cartridge
    {
        get => _cartridge;
        private set => SetProperty(ref _cartridge, value);
    }

    public LaunchState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
                OnPropertiesChanged(nameof(IsVisible), nameof(IsRunning), nameof(IsStarting), nameof(CanCancel), nameof(StatusText), nameof(SubText));
        }
    }

    public bool IsVisible => State != LaunchState.Idle;

    public bool IsStarting => State is LaunchState.Countdown or LaunchState.Dispatching;

    public bool IsRunning => State == LaunchState.Running;

    public bool CanCancel => State == LaunchState.Countdown;

    public string StatusText => State switch
    {
        LaunchState.Running => "Running",
        _ => "Launching..."
    };

    public string SubText => State switch
    {
        LaunchState.Countdown => $"Starting {Cartridge?.Title}",
        LaunchState.Dispatching => $"Opening {Cartridge?.Title}",
        LaunchState.Running => "Close the game to return to the launcher.",
        _ => ""
    };

    public TimeSpan Countdown => _countdown;

    private Infrastructure.PlatformBadge? _platform;

    /// <summary>Store the game is being launched from.</summary>
    public Infrastructure.PlatformBadge? Platform
    {
        get => _platform;
        private set => SetProperty(ref _platform, value);
    }

    public void Apply(LaunchSnapshot snapshot, CartridgeViewModel? cartridge)
    {
        var startingCountdown = snapshot.State == LaunchState.Countdown && State != LaunchState.Countdown;
        if (cartridge is not null)
        {
            Cartridge = cartridge;
            _ = cartridge.EnsureLaunchImagesAsync();
        }

        _countdown = snapshot.Countdown;
        if (snapshot.Origin is { } origin)
            Platform = Infrastructure.PlatformBadge.For(origin.Type);
        State = snapshot.State;
        OnPropertyChanged(nameof(SubText));

        if (startingCountdown)
            CountdownStarted?.Invoke(this, snapshot.Countdown);
    }
}

public sealed class DialogButton(string text, bool isPrimary, Action action)
{
    public string Text { get; } = text;

    public bool IsPrimary { get; } = isPrimary;

    public Action Action { get; } = action;
}

/// <summary>In-window modal message with up to three buttons.</summary>
public sealed class DialogViewModel : ObservableObject
{
    private bool _isOpen;
    private string _title = "";
    private string _message = "";

    public DialogViewModel()
    {
        ChooseCommand = new RelayCommandOf<DialogButton>(button =>
        {
            Close();
            button.Action();
        });
    }

    public ObservableCollection<DialogButton> Buttons { get; } = [];

    public ICommand ChooseCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public void Show(string title, string message, params DialogButton[] buttons)
    {
        Title = title;
        Message = message;
        Buttons.Clear();
        foreach (var button in buttons.Length == 0 ? [new DialogButton("OK", true, () => { })] : buttons)
            Buttons.Add(button);
        IsOpen = true;
    }

    /// <summary>Escape / Enter on an open dialog.</summary>
    public void Dismiss() => Close();

    public void Confirm()
    {
        var primary = Buttons.FirstOrDefault(b => b.IsPrimary) ?? Buttons.FirstOrDefault();
        if (primary is not null)
            ChooseCommand.Execute(primary);
    }

    private void Close() => IsOpen = false;
}

/// <summary>Small in-window notification that hides itself.</summary>
public sealed class ToastViewModel : ObservableObject
{
    private bool _isVisible;
    private string _title = "";
    private string _message = "";
    private int _generation;

    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public void Show(string title, string message)
    {
        Title = title;
        Message = message;
        IsVisible = true;
        var generation = ++_generation;
        DispatcherTimer.RunOnce(() =>
        {
            if (generation == _generation)
                IsVisible = false;
        }, TimeSpan.FromSeconds(4.5));
    }
}

public sealed class RelayCommandOf<T>(Action<T> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => parameter is T;

    public void Execute(object? parameter)
    {
        if (parameter is T value)
            execute(value);
    }
}
