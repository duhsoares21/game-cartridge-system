using SkiaSharp;

namespace GameCartridge.Production;

public sealed record ImageFacts(int Width, int Height, long Bytes, bool HasAlpha, string Format);

/// <summary>Reads image dimensions without decoding pixels, and checks them against the cartridge recommendations.</summary>
public static class ImageProbe
{
    public static ImageFacts? Inspect(string? path)
    {
        if (path is null || !File.Exists(path))
            return null;

        try
        {
            using var codec = SKCodec.Create(path);
            if (codec is null)
                return null;

            return new ImageFacts(codec.Info.Width, codec.Info.Height, new FileInfo(path).Length,
                codec.Info.AlphaType != SKAlphaType.Opaque, codec.EncodedFormat.ToString().ToUpperInvariant());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Returns advice when an image differs from the recommended size, or null when it fits.</summary>
    public static string? Advise(ImageFacts facts, int width, int height, bool maximumOnly = false, long maxBytes = 0)
    {
        var notes = new List<string>();
        if (maximumOnly)
        {
            if (facts.Width > width || facts.Height > height)
                notes.Add($"larger than {width} × {height}");
        }
        else
        {
            var expected = (double)width / height;
            var actual = (double)facts.Width / facts.Height;
            if (Math.Abs(actual - expected) / expected > 0.03)
                notes.Add($"proportion {actual:0.00}:1 instead of {expected:0.00}:1 — it will be cropped");
            else if (facts.Width != width || facts.Height != height)
                notes.Add($"recommended {width} × {height}");
        }

        if (maxBytes > 0 && facts.Bytes > maxBytes)
            notes.Add($"{facts.Bytes / 1024} KB, recommended up to {maxBytes / 1024} KB");

        return notes.Count == 0 ? null : string.Join("; ", notes);
    }
}
