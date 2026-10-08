using System.ComponentModel;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using GameCartridge.Core.Launching;
using GameCartridge.Launcher.ViewModels;

namespace GameCartridge.Launcher.Views;

public partial class LaunchOverlay : UserControl
{
    private LaunchViewModel? _viewModel;
    private CancellationTokenSource? _animation;

    public LaunchOverlay()
    {
        InitializeComponent();
        Root.PointerPressed += OnPointerPressed;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.CountdownStarted -= OnCountdownStarted;
            _viewModel.PropertyChanged -= OnPropertyChanged;
        }

        _viewModel = DataContext as LaunchViewModel;
        if (_viewModel is not null)
        {
            _viewModel.CountdownStarted += OnCountdownStarted;
            _viewModel.PropertyChanged += OnPropertyChanged;
        }
    }

    private void OnCountdownStarted(object? sender, TimeSpan countdown)
    {
        _animation?.Cancel();
        _animation = new CancellationTokenSource();
        Progress.Value = 0;

        var animation = new Animation
        {
            Duration = countdown <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : countdown,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RangeBase.ValueProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RangeBase.ValueProperty, 100d) } }
            }
        };
        _ = animation.RunAsync(Progress, _animation.Token);
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LaunchViewModel.State) || _viewModel is null)
            return;

        if (_viewModel.State is LaunchState.Idle)
        {
            _animation?.Cancel();
            Progress.Value = 0;
        }
    }

    // The launch screen covers the title bar, so the whole surface moves the window.
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Button && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && TopLevel.GetTopLevel(this) is Window window)
            window.BeginMoveDrag(e);
    }
}
