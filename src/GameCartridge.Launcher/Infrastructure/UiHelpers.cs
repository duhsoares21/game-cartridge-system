using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Session;
using GameCartridge.Core.Theming;

namespace GameCartridge.Launcher.Infrastructure;

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}

/// <summary>Loads images from the local cartridge cache without locking the files.</summary>
public static class ImageLoader
{
    public static async Task<Bitmap?> LoadAsync(string? path, ILog log, int? decodeWidth = null)
    {
        if (path is null)
            return null;

        try
        {
            return await Task.Run(() =>
            {
                using var stream = new MemoryStream(File.ReadAllBytes(path));
                return decodeWidth is { } width
                    ? Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality)
                    : new Bitmap(stream);
            });
        }
        catch (Exception ex)
        {
            log.Warn("Images", "Image could not be loaded", ("path", path), ("error", ex.Message));
            return null;
        }
    }

    public static Bitmap LoadAsset(string name)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://GameCartridge/Assets/{name}"));
        return new Bitmap(stream);
    }
}

public static class ColorExtensions
{
    public static Color ToColor(this Rgb rgb, byte alpha = 255) => Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B);

    public static IBrush Brush(this Rgb rgb, byte alpha = 255) => new SolidColorBrush(rgb.ToColor(alpha));
}
