using GameCartridge.Core.Theming;
using SkiaSharp;

namespace GameCartridge.Production;

/// <summary>
/// Draws the icon of a virtual cart: a floppy in the cartridge colour with the label image as sticker, the same
/// drawing the launcher uses (geometry of <c>Theme.axaml</c> / <c>FloppyView.axaml</c>, 100 × 100 units).
/// </summary>
public static class FloppyIcon
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];

    private const string Body = "M 9,4 L 77,4 L 96,23 L 96,91 Q 96,96 91,96 L 9,96 Q 4,96 4,91 L 4,9 Q 4,4 9,4 Z";
    private const string Shutter = "M 28,4 L 72,4 L 72,31 Q 72,34 69,34 L 31,34 Q 28,34 28,31 Z";

    /// <summary>Multi-size ICO image with PNG pictures (Windows Vista and later).</summary>
    public static byte[] CreateIco(string labelPath, string? accentHex, string? primaryHex)
    {
        using var label = SKBitmap.Decode(labelPath);
        var body = AccentPalette.ResolveFloppyBody(accentHex, primaryHex);
        var pictures = Sizes.Select(size =>
        {
            using var bitmap = Render(size, label, body);
            return LabelRenderer.EncodePng(bitmap);
        }).ToList();

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)Sizes.Length);
        var offset = 6 + 16 * Sizes.Length;
        for (var i = 0; i < Sizes.Length; i++)
        {
            writer.Write((byte)(Sizes[i] % 256)); // 0 means 256
            writer.Write((byte)(Sizes[i] % 256));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(pictures[i].Length);
            writer.Write(offset);
            offset += pictures[i].Length;
        }

        foreach (var picture in pictures)
            writer.Write(picture);
        writer.Flush();
        return stream.ToArray();
    }

    private static SKBitmap Render(int size, SKBitmap? label, Rgb body)
    {
        var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        // The floppy spans 4..96 units; use the whole picture.
        canvas.Scale(size / 93f);
        canvas.Translate(-3.5f, -3.5f);

        var white = new Rgb(255, 255, 255);
        var black = new Rgb(0, 0, 0);
        using var bodyPath = SKPath.ParseSvgPathData(Body);
        using (var fill = new SKPaint { IsAntialias = true, Shader = Gradient(4, 96, [Sk(body.Mix(white, 0.18)), Sk(body), Sk(body.Mix(black, 0.35))]) })
            canvas.DrawPath(bodyPath, fill);
        using (var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = Sk(body.Mix(black, 0.5)) })
            canvas.DrawPath(bodyPath, edge);

        using (var shutterPath = SKPath.ParseSvgPathData(Shutter))
        using (var metal = new SKPaint { IsAntialias = true, Shader = Gradient(4, 72, [new SKColor(0xF1, 0xF3, 0xF7), new SKColor(0xB9, 0xBF, 0xCA), new SKColor(0x90, 0x97, 0xA4)]) })
            canvas.DrawPath(shutterPath, metal);
        using (var slot = new SKPaint { IsAntialias = true, Color = new SKColor(0x2A, 0x2F, 0x38) })
            canvas.DrawRect(56, 10, 8, 18, slot);

        if (size >= 32)
        {
            using var hole = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 0x55) };
            canvas.DrawRect(8, 86, 6, 5, hole);
            canvas.DrawCircle(85, 24, 2.4f, hole);
        }

        var sticker = new SKRect(18, 47, 82, 96);
        using var clip = new SKPath();
        clip.AddRoundRect(sticker, 2.5f, 2.5f);
        canvas.ClipPath(clip, antialias: true);
        using (var paper = new SKPaint { Color = new SKColor(0xED, 0xEF, 0xF3) })
            canvas.DrawRect(sticker, paper);
        if (label is not null)
        {
            var scale = Math.Max(sticker.Width / label.Width, sticker.Height / label.Height);
            var target = SKRect.Create(sticker.MidX - label.Width * scale / 2, sticker.MidY - label.Height * scale / 2, label.Width * scale, label.Height * scale);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(label, target, paint);
        }

        canvas.Flush();
        return bitmap;
    }

    private static SKShader Gradient(float from, float to, SKColor[] colors) =>
        SKShader.CreateLinearGradient(new SKPoint(from, 4), new SKPoint(to, 96), colors, [0, 0.55f, 1], SKShaderTileMode.Clamp);

    private static SKColor Sk(Rgb rgb) => new(rgb.R, rgb.G, rgb.B);
}
