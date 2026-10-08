using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using GameCartridge.Launcher.ViewModels;

namespace GameCartridge.Launcher.Views;

public partial class GameView : UserControl
{
    private GameViewModel? _viewModel;
    private CartridgeViewModel? _revealed;

    public GameView()
    {
        InitializeComponent();
        foreach (var control in RevealTargets)
            control.RenderTransform = new ScaleTransform();

        LoadedScroll.LayoutUpdated += (_, _) => FitBanner();
    }

    /// <summary>
    /// The banner is shown at its natural 3.7:1 size when there is room; on shorter windows it
    /// gives up height (cropping top and bottom) so details and Play stay visible without scrolling.
    /// </summary>
    private void FitBanner()
    {
        const double minimumBanner = 140;
        var viewport = LoadedScroll.Bounds.Height;
        if (viewport <= 0)
            return;

        var others = StatusStrip.DesiredSize.Height + InfoPanel.DesiredSize.Height + PlayPanel.DesiredSize.Height + 28;
        var target = Math.Max(minimumBanner, Math.Floor(viewport - others));
        if (Math.Abs(BannerHost.MaxHeight - target) >= 1)
            BannerHost.MaxHeight = target;
    }

    private Control[] RevealTargets => [BannerHost, InfoPanel, PlayPanel];

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = DataContext as GameViewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(GameViewModel.Screen) or nameof(GameViewModel.Cartridge)))
            return;

        var viewModel = _viewModel!;
        if (!viewModel.IsLoaded)
        {
            _revealed = null;
            return;
        }

        if (viewModel.Cartridge == _revealed)
            return;

        _revealed = viewModel.Cartridge;
        Reveal();
    }

    /// <summary>SPEC-007 §7: artwork, then details, then Play — about 450 ms in total.</summary>
    private void Reveal()
    {
        var delay = 0;
        foreach (var control in RevealTargets)
        {
            _ = CreateReveal(TimeSpan.FromMilliseconds(delay)).RunAsync(control);
            delay += 90;
        }
    }

    private static Animation CreateReveal(TimeSpan delay) => new()
    {
        Duration = TimeSpan.FromMilliseconds(300),
        Delay = delay,
        FillMode = FillMode.Both,
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame
            {
                Cue = new Cue(0),
                Setters =
                {
                    new Setter(OpacityProperty, 0d),
                    new Setter(ScaleTransform.ScaleXProperty, 0.97d),
                    new Setter(ScaleTransform.ScaleYProperty, 0.97d)
                }
            },
            new KeyFrame
            {
                Cue = new Cue(1),
                Setters =
                {
                    new Setter(OpacityProperty, 1d),
                    new Setter(ScaleTransform.ScaleXProperty, 1d),
                    new Setter(ScaleTransform.ScaleYProperty, 1d)
                }
            }
        }
    };
}
