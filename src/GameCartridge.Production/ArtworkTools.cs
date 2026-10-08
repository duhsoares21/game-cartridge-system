using SkiaSharp;

namespace GameCartridge.Production;

/// <summary>Derives cartridge artwork from other artwork (artwork templates, SPEC-014 phase 5).</summary>
public static class ArtworkTools
{
    /// <summary>Center-crops <paramref name="source"/> to fill <paramref name="width"/> × <paramref name="height"/> and saves a JPEG.</summary>
    public static bool CropToJpeg(string source, string target, int width, int height, int quality = 88)
    {
        using var image = SKBitmap.Decode(source);
        if (image is null)
            return false;

        using var output = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(output))
        {
            var scale = Math.Max((float)width / image.Width, (float)height / image.Height);
            var drawWidth = image.Width * scale;
            var drawHeight = image.Height * scale;
            var destination = new SKRect((width - drawWidth) / 2, (height - drawHeight) / 2, (width + drawWidth) / 2, (height + drawHeight) / 2);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.Clear(SKColors.Black);
            canvas.DrawBitmap(image, destination, paint);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, LabelRenderer.EncodeJpeg(output, quality));
        return true;
    }
}
