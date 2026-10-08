using GameCartridge.Core.Theming;
using SkiaSharp;

namespace GameCartridge.Production;

/// <summary>Physical label geometry from SPEC-003, in millimetres.</summary>
public static class LabelGeometry
{
    public const float FrontWidthMm = 69.85f;
    public const float FrontHeightMm = 53.975f;
    public const float SpineWidthMm = 15f;
    public const float SpineHeightMm = 54f;
    public const float BleedMm = 1.5f;
    public const float SafeMarginMm = 2f;

    public static int ToPixels(float mm, int dpi) => (int)Math.Round(mm / 25.4f * dpi);
}

public sealed record LabelContent(
    string Title,
    string Platforms,
    string CartridgeId,
    string? Number,
    string? ArtworkPath,
    string? AccentHex);

public enum LabelKind
{
    Front,
    Spine
}

/// <summary>
/// Draws print-ready labels: artwork extended through the bleed, title/platform/number kept inside the
/// safe area. Optional guides show trim (solid) and safe area (dashed) for on-screen previews only.
/// </summary>
public static class LabelRenderer
{
    public static SKBitmap Render(LabelContent content, LabelKind kind, int dpi, bool includeBleed = true, bool showGuides = false)
    {
        var (widthMm, heightMm) = kind == LabelKind.Front
            ? (LabelGeometry.FrontWidthMm, LabelGeometry.FrontHeightMm)
            : (LabelGeometry.SpineWidthMm, LabelGeometry.SpineHeightMm);
        var bleed = includeBleed ? LabelGeometry.BleedMm : 0;

        float Px(float mm) => mm / 25.4f * dpi;

        var bitmap = new SKBitmap(LabelGeometry.ToPixels(widthMm + 2 * bleed, dpi), LabelGeometry.ToPixels(heightMm + 2 * bleed, dpi));
        using var canvas = new SKCanvas(bitmap);
        var full = new SKRect(0, 0, bitmap.Width, bitmap.Height);
        var trim = new SKRect(Px(bleed), Px(bleed), Px(bleed + widthMm), Px(bleed + heightMm));
        var safe = SKRect.Inflate(trim, -Px(LabelGeometry.SafeMarginMm), -Px(LabelGeometry.SafeMarginMm));
        var accent = ToSk(AccentPalette.ResolveAccent(content.AccentHex));

        canvas.Clear(new SKColor(0x10, 0x13, 0x1A));
        DrawArtwork(canvas, content.ArtworkPath, full);

        if (kind == LabelKind.Front)
            DrawFront(canvas, content, trim, safe, accent, Px);
        else
            DrawSpine(canvas, content, safe, accent, Px);

        if (showGuides)
            DrawGuides(canvas, trim, safe, Px);

        canvas.Flush();
        return bitmap;
    }

    public static byte[] EncodePng(SKBitmap bitmap) => Encode(bitmap, SKEncodedImageFormat.Png, 100);

    public static byte[] EncodeJpeg(SKBitmap bitmap, int quality = 92) => Encode(bitmap, SKEncodedImageFormat.Jpeg, quality);

    private static void DrawFront(SKCanvas canvas, LabelContent content, SKRect trim, SKRect safe, SKColor accent, Func<float, float> px)
    {
        // Readability scrims at top and bottom of the label.
        using (var top = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, trim.Top + trim.Height * 0.42f),
                   [new SKColor(0, 0, 0, 0xD0), new SKColor(0, 0, 0, 0)], SKShaderTileMode.Clamp) })
            canvas.DrawRect(0, 0, canvas.LocalClipBounds.Width, trim.Top + trim.Height * 0.42f, top);

        var bottomStart = trim.Bottom - trim.Height * 0.36f;
        using (var bottom = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, bottomStart), new SKPoint(0, canvas.LocalClipBounds.Height),
                   [new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 0xE0)], SKShaderTileMode.Clamp) })
            canvas.DrawRect(0, bottomStart, canvas.LocalClipBounds.Width, canvas.LocalClipBounds.Height - bottomStart, bottom);

        var titleSize = px(5.2f);
        var titleBaseline = safe.Top + titleSize;
        DrawFittedText(canvas, content.Title.ToUpperInvariant(), safe.MidX, titleBaseline, safe.Width, titleSize, SKColors.White, bold: true, shadow: true);
        DrawFittedText(canvas, content.Platforms.ToUpperInvariant(), safe.MidX, titleBaseline + px(3.6f), safe.Width, px(2.4f), accent, bold: true, shadow: true);

        var numberText = content.Number is null ? content.CartridgeId : $"CARTRIDGE {content.Number}";
        var numberBaseline = safe.Bottom - px(2.2f);
        DrawFittedText(canvas, numberText, safe.MidX, numberBaseline, safe.Width, px(2.6f), SKColors.White, bold: true, shadow: true);
        if (content.Number is not null)
            DrawFittedText(canvas, content.CartridgeId, safe.MidX, safe.Bottom - px(0.1f), safe.Width, px(1.8f), new SKColor(0xD8, 0xDE, 0xE8), bold: false, shadow: true);

        using var line = new SKPaint { Color = accent, StrokeWidth = px(0.35f), IsAntialias = true };
        canvas.DrawLine(safe.MidX - px(9), numberBaseline - px(3.4f), safe.MidX + px(9), numberBaseline - px(3.4f), line);
    }

    private static void DrawSpine(SKCanvas canvas, LabelContent content, SKRect safe, SKColor accent, Func<float, float> px)
    {
        using (var tint = new SKPaint { Color = new SKColor(0, 0, 0, 0xA8) })
            canvas.DrawRect(canvas.LocalClipBounds, tint);

        using (var band = new SKPaint { Color = accent })
            canvas.DrawRect(0, 0, px(1.2f), canvas.LocalClipBounds.Height, band);

        // Text runs bottom-to-top along the spine.
        canvas.Save();
        canvas.Translate(safe.MidX, safe.MidY);
        canvas.RotateDegrees(-90);
        var length = safe.Height;
        DrawFittedText(canvas, content.Title.ToUpperInvariant(), 0, -px(0.6f), length, px(4.2f), SKColors.White, bold: true, shadow: false);
        DrawFittedText(canvas, $"{content.Platforms.ToUpperInvariant()}  ·  {content.CartridgeId}", 0, px(3.6f), length, px(2.2f), accent, bold: true, shadow: false);
        canvas.Restore();
    }

    private static void DrawGuides(SKCanvas canvas, SKRect trim, SKRect safe, Func<float, float> px)
    {
        using var trimPaint = new SKPaint { Color = new SKColor(0xFF, 0x4D, 0x4D, 0xC0), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, px(0.15f)), IsAntialias = true };
        canvas.DrawRect(trim, trimPaint);
        using var safePaint = new SKPaint
        {
            Color = new SKColor(0x4D, 0xC3, 0xFF, 0xC0), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, px(0.12f)), IsAntialias = true,
            PathEffect = SKPathEffect.CreateDash([px(0.8f), px(0.6f)], 0)
        };
        canvas.DrawRect(safe, safePaint);
    }

    private static void DrawArtwork(SKCanvas canvas, string? path, SKRect area)
    {
        if (path is null || !File.Exists(path))
            return;

        using var image = SKBitmap.Decode(path);
        if (image is null)
            return;

        // Cover: fill the whole area (bleed included), cropping the overflow evenly.
        var scale = Math.Max(area.Width / image.Width, area.Height / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var destination = new SKRect(area.MidX - width / 2, area.MidY - height / 2, area.MidX + width / 2, area.MidY + height / 2);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        canvas.DrawBitmap(image, destination, paint);
    }

    private static void DrawFittedText(SKCanvas canvas, string text, float centerX, float baseline, float maxWidth, float size,
        SKColor color, bool bold, bool shadow)
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", bold ? SKFontStyle.Bold : SKFontStyle.Normal) ?? SKTypeface.Default;
        using var paint = new SKPaint { Typeface = typeface, TextSize = size, Color = color, IsAntialias = true, TextAlign = SKTextAlign.Center };

        var width = paint.MeasureText(text);
        if (width > maxWidth)
            paint.TextSize = size * maxWidth / width;

        if (shadow)
        {
            using var shadowPaint = paint.Clone();
            shadowPaint.Color = new SKColor(0, 0, 0, 0xB0);
            shadowPaint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, paint.TextSize * 0.08f);
            canvas.DrawText(text, centerX, baseline + paint.TextSize * 0.04f, shadowPaint);
        }

        canvas.DrawText(text, centerX, baseline, paint);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    private static SKColor ToSk(Rgb rgb) => new(rgb.R, rgb.G, rgb.B);
}
