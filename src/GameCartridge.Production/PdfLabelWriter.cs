using System.Globalization;
using System.Text;

namespace GameCartridge.Production;

/// <summary>
/// Writes a single-page PDF that prints a label at 100% scale: the page is the label (with bleed) plus a
/// margin carrying crop marks at the trim lines. The artwork is embedded as JPEG (DCTDecode) — no PDF
/// library needed.
/// </summary>
public static class PdfLabelWriter
{
    private const float MarkMarginMm = 8f;
    private const float MarkLengthMm = 5f;

    /// <param name="jpeg">Label image including bleed.</param>
    /// <param name="pixelWidth">Image width in pixels.</param>
    /// <param name="pixelHeight">Image height in pixels.</param>
    /// <param name="trimWidthMm">Finished label width.</param>
    /// <param name="trimHeightMm">Finished label height.</param>
    /// <param name="bleedMm">Bleed included in the image on every side.</param>
    public static byte[] Create(byte[] jpeg, int pixelWidth, int pixelHeight, float trimWidthMm, float trimHeightMm, float bleedMm, string title)
    {
        static float Pt(float mm) => mm / 25.4f * 72f;
        static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        var imageWidth = Pt(trimWidthMm + 2 * bleedMm);
        var imageHeight = Pt(trimHeightMm + 2 * bleedMm);
        var margin = Pt(MarkMarginMm);
        var pageWidth = imageWidth + 2 * margin;
        var pageHeight = imageHeight + 2 * margin;

        // Trim box in page coordinates (PDF origin is bottom-left).
        var left = margin + Pt(bleedMm);
        var bottom = margin + Pt(bleedMm);
        var right = left + Pt(trimWidthMm);
        var top = bottom + Pt(trimHeightMm);
        var gap = Pt(bleedMm + 1);
        var length = Pt(MarkLengthMm);

        var content = new StringBuilder();
        content.Append($"q {F(imageWidth)} 0 0 {F(imageHeight)} {F(margin)} {F(margin)} cm /Im0 Do Q\n");
        content.Append("0 0 0 RG 0.25 w\n");
        foreach (var x in new[] { left, right })
        {
            content.Append($"{F(x)} {F(bottom - gap)} m {F(x)} {F(bottom - gap - length)} l S\n");
            content.Append($"{F(x)} {F(top + gap)} m {F(x)} {F(top + gap + length)} l S\n");
        }

        foreach (var y in new[] { bottom, top })
        {
            content.Append($"{F(left - gap)} {F(y)} m {F(left - gap - length)} {F(y)} l S\n");
            content.Append($"{F(right + gap)} {F(y)} m {F(right + gap + length)} {F(y)} l S\n");
        }

        var contentBytes = Encoding.ASCII.GetBytes(content.ToString());
        var safeTitle = new string(title.Where(c => c is >= ' ' and <= '~' and not '(' and not ')' and not '\\').ToArray());

        using var output = new MemoryStream();
        var offsets = new List<long>();

        void Write(string text) => output.Write(Encoding.Latin1.GetBytes(text));

        void BeginObject()
        {
            offsets.Add(output.Position);
            Write($"{offsets.Count} 0 obj\n");
        }

        Write("%PDF-1.4\n%âãÏÓ\n");

        BeginObject();
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        BeginObject();
        Write("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        BeginObject();
        Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {F(pageWidth)} {F(pageHeight)}] " +
              $"/TrimBox [{F(left)} {F(bottom)} {F(right)} {F(top)}] " +
              $"/BleedBox [{F(margin)} {F(margin)} {F(margin + imageWidth)} {F(margin + imageHeight)}] " +
              "/Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");

        BeginObject();
        Write($"<< /Type /XObject /Subtype /Image /Width {pixelWidth} /Height {pixelHeight} /ColorSpace /DeviceRGB " +
              $"/BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
        output.Write(jpeg);
        Write("\nendstream\nendobj\n");

        BeginObject();
        Write($"<< /Length {contentBytes.Length} >>\nstream\n");
        output.Write(contentBytes);
        Write("\nendstream\nendobj\n");

        BeginObject();
        Write($"<< /Title ({safeTitle}) /Producer (Game Cartridge System) >>\nendobj\n");

        var xref = output.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info {offsets.Count} 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        return output.ToArray();
    }
}

/// <summary>Renders and saves the full label set for one cartridge.</summary>
public static class LabelExporter
{
    public static IReadOnlyList<string> Export(LabelContent content, string folder, int dpi = 600)
    {
        Directory.CreateDirectory(folder);
        var written = new List<string>();

        foreach (var kind in new[] { LabelKind.Front, LabelKind.Spine })
        {
            var name = kind == LabelKind.Front ? "label-front" : "label-spine";
            using var bitmap = LabelRenderer.Render(content, kind, dpi);

            var png = Path.Combine(folder, name + ".png");
            File.WriteAllBytes(png, LabelRenderer.EncodePng(bitmap));
            written.Add(png);

            var (width, height) = kind == LabelKind.Front
                ? (LabelGeometry.FrontWidthMm, LabelGeometry.FrontHeightMm)
                : (LabelGeometry.SpineWidthMm, LabelGeometry.SpineHeightMm);
            var pdf = Path.Combine(folder, name + ".pdf");
            File.WriteAllBytes(pdf, PdfLabelWriter.Create(LabelRenderer.EncodeJpeg(bitmap), bitmap.Width, bitmap.Height,
                width, height, LabelGeometry.BleedMm, $"{content.Title} {content.CartridgeId}"));
            written.Add(pdf);
        }

        return written;
    }
}
