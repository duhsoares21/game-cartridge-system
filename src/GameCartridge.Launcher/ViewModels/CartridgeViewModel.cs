using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Theming;
using GameCartridge.Launcher.Infrastructure;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

/// <summary>Presentation data of one cached cartridge: texts, colours and decoded images.</summary>
public sealed class CartridgeViewModel : ObservableObject
{
    private readonly ILog _log;
    private Bitmap? _banner;
    private Bitmap? _label;
    private Bitmap? _logo;
    private Bitmap? _background;
    private Task? _loading;
    private Task? _loadingLaunchImages;

    public CartridgeViewModel(CachedCartridge source, ILog log)
    {
        _log = log;
        Source = source;
        var cartridge = source.Cartridge;
        var game = cartridge.Game;

        Title = game.Name;
        TitleUpper = game.Name.ToUpperInvariant();
        Description = game.Description;
        Genre = game.Genre?.ToUpperInvariant();
        Release = game.ReleaseDate?.ToDisplayString();
        Publisher = game.Publisher?.ToUpperInvariant();
        Developer = game.Developer?.ToUpperInvariant();
        PlatformsText = string.Join("  ·  ", cartridge.Origins.Select(o => Platforms.DisplayName(o.Type).ToUpperInvariant()));
        PlatformBadges = cartridge.Origins.Select(o => PlatformBadge.For(o.Type)).ToList();

        var accent = AccentPalette.ResolveAccent(cartridge.Appearance?.AccentColor);
        AccentColor = accent.ToColor();
        AccentBrush = accent.Brush();
        AccentSoftBrush = accent.Brush(0x33);
        AccentGlowColor = accent.ToColor(0xAA);

        var body = AccentPalette.ResolveFloppyBody(cartridge.Appearance?.AccentColor, cartridge.Appearance?.PrimaryColor);
        FloppyBodyBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(body.Mix(new Rgb(255, 255, 255), 0.18).ToColor(), 0),
                new GradientStop(body.ToColor(), 0.55),
                new GradientStop(body.Mix(new Rgb(0, 0, 0), 0.35).ToColor(), 1)
            }
        };
        FloppyEdgeBrush = body.Mix(new Rgb(0, 0, 0), 0.5).Brush();

        // Ambient light behind the Game screen: accent from the top, secondary colour from the bottom.
        var secondary = Rgb.TryParse(cartridge.Appearance?.SecondaryColor, out var s) ? s : accent;
        AmbientBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.9, RelativeUnit.Relative),
            GradientStops = { new GradientStop(accent.ToColor(0x22), 0), new GradientStop(accent.ToColor(0x00), 1) }
        };
        AmbientLowBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.6, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops = { new GradientStop(secondary.ToColor(0x1C), 0), new GradientStop(secondary.ToColor(0x00), 1) }
        };
    }

    public CachedCartridge Source { get; }

    public string CartridgeId => Source.CartridgeId;

    public string Title { get; }

    public string TitleUpper { get; }

    public string? Description { get; }

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public string? Genre { get; }

    public bool HasGenre => Genre is not null;

    public string? Release { get; }

    public bool HasRelease => Release is not null;

    public string? Publisher { get; }

    public bool HasPublisher => Publisher is not null;

    public string? Developer { get; }

    public bool HasDeveloper => Developer is not null;

    public string PlatformsText { get; }

    public IReadOnlyList<PlatformBadge> PlatformBadges { get; }

    public string LaunchHint => $"PRESS TO LAUNCH {TitleUpper}";

    public IBrush AmbientBrush { get; }

    public IBrush AmbientLowBrush { get; }

    public Color AccentColor { get; }

    public IBrush AccentBrush { get; }

    public IBrush AccentSoftBrush { get; }

    public Color AccentGlowColor { get; }

    public IBrush FloppyBodyBrush { get; }

    public IBrush FloppyEdgeBrush { get; }

    public Bitmap? Banner
    {
        get => _banner;
        private set => SetProperty(ref _banner, value);
    }

    public Bitmap? Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public Bitmap? Logo
    {
        get => _logo;
        private set => SetProperty(ref _logo, value);
    }

    /// <summary>The cartridge background, or null to use the default background.</summary>
    public Bitmap? Background
    {
        get => _background;
        private set => SetProperty(ref _background, value);
    }

    /// <summary>Loads banner and label (Game screen and Cartridges tab).</summary>
    public Task EnsureImagesAsync() => _loading ??= LoadAsync();

    /// <summary>Loads logo and background (launch screen).</summary>
    public Task EnsureLaunchImagesAsync() => _loadingLaunchImages ??= LoadLaunchAsync();

    private async Task LoadAsync()
    {
        var banner = ImageLoader.LoadAsync(Source.BannerPath, _log);
        var label = ImageLoader.LoadAsync(Source.LabelPath, _log, decodeWidth: 440);
        Banner = await banner;
        Label = await label;
    }

    private async Task LoadLaunchAsync()
    {
        var logo = ImageLoader.LoadAsync(Source.LogoPath, _log);
        var background = ImageLoader.LoadAsync(Source.BackgroundPath, _log);
        Logo = await logo;
        Background = await background;
    }
}
