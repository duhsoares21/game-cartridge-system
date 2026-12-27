using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GameCartridge.Core.Config;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Virtual;
using GameCartridge.Launcher.ViewModels;
using GameCartridge.Windows.Shell;

namespace GameCartridge.Launcher.Views;

public partial class MainWindow : Window, IWindowHost
{
    private readonly AppConfig? _config;
    private readonly ILog? _log;
    private bool _allowClose;

    // Required by the XAML loader / designer.
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel, AppConfig config, ILog log) : this()
    {
        DataContext = viewModel;
        _config = config;
        _log = log;

        if (config.Ui.RememberWindowSize && config.Ui.Width is { } width && config.Ui.Height is { } height)
        {
            Width = width;
            Height = height;
        }

        Topmost = config.Ui.AlwaysOnTop;
        if (config.Ui.Fullscreen)
            WindowState = WindowState.FullScreen;

        viewModel.MinimizeRequested += (_, _) => WindowState = WindowState.Minimized;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Tab))
                FadeIn(viewModel.Tab switch { LauncherTab.Game => GameTab, LauncherTab.VirtualCarts => VirtualCartsTab, _ => CartridgesTab }, 180);
        };
        LaunchScreen.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && LaunchScreen.IsVisible)
                FadeIn(LaunchScreen, 260);
        };
        TitleBar.PointerPressed += OnTitleBarPointerPressed;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Raised when the window wants the whole application to exit.</summary>
    public event EventHandler? ExitRequested;

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    public bool IsForeground => IsVisible && WindowState != WindowState.Minimized && IsActive;

    public void BringToFront()
    {
        if (!IsVisible)
            Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        if (TryGetPlatformHandle()?.Handle is { } handle)
            WindowActivation.BringToFront(handle);
    }

    public async Task<string?> PickExecutableAsync(string title)
    {
        BringToFront();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Programs") { Patterns = ["*.exe"] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickVirtualCartAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a virtual cart",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Virtual carts") { Patterns = ["*" + VirtualCartFile.Extension] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public void ShowInExplorer(string path)
    {
        try
        {
            // Explorer needs its own syntax here: /select,"path" (paths cannot contain quotes).
            Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\""));
        }
        catch (Win32Exception ex)
        {
            _log?.Warn("Window", "Could not open Explorer", ("error", ex.Message));
        }
    }

    public bool Recycle(string file) => VirtualCartShell.Recycle(file);

    public void VirtualCartChanged(string file) => VirtualCartShell.NotifyChanged(file);

    public bool OpenWriter()
    {
        var writer = Path.Combine(AppContext.BaseDirectory, "GameCartridge.Writer.exe");
        if (!File.Exists(writer))
            return false;

        Process.Start(new ProcessStartInfo(writer) { UseShellExecute = false });
        return true;
    }

    public void SaveWindowSize()
    {
        if (_config is null || !_config.Ui.RememberWindowSize || WindowState != WindowState.Normal)
            return;

        _config.Ui.Width = Math.Round(Bounds.Width);
        _config.Ui.Height = Math.Round(Bounds.Height);
    }

    public void CloseForExit()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_allowClose)
            return;

        e.Cancel = true;
        if (_config?.Startup.MinimizeToTray == true)
        {
            SaveWindowSize();
            Hide();
            _log?.Info("Window", "Window hidden to the notification area");
        }
        else
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Button)
            return;

        if (e.ClickCount == 2)
            ToggleMaximize();
        else
            BeginMoveDrag(e);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var viewModel = ViewModel;
        if (viewModel is null)
            return;

        switch (e.Key)
        {
            case Key.Enter when e.Source is not Button:
                e.Handled = viewModel.HandleEnter();
                break;
            case Key.Escape:
                e.Handled = viewModel.HandleEscape() || ApplyEscapeAction();
                break;
        }
    }

    private bool ApplyEscapeAction()
    {
        switch (_config?.Ui.EscapeAction)
        {
            case "close":
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "tray":
                Hide();
                break;
            default:
                WindowState = WindowState.Minimized;
                break;
        }

        return true;
    }

    private static void FadeIn(Control control, int milliseconds) =>
        _ = new Avalonia.Animation.Animation
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            FillMode = Avalonia.Animation.FillMode.Forward,
            Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
            Children =
            {
                new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 0d) } },
                new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1d) } }
            }
        }.RunAsync(control);

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
