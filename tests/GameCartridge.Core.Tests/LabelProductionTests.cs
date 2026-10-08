using System.Text;
using GameCartridge.Production;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class LabelProductionTests
{
    private static LabelContent Content(string? artwork = null) =>
        new("Cyberpunk 2077", "Steam · Epic Games", "CP2077-003", "003", artwork, "#FCEE0A");

    [TestMethod]
    public void FrontLabel_HasPrintSizeWithBleed()
    {
        using var bitmap = LabelRenderer.Render(Content(), LabelKind.Front, dpi: 300);

        // (69.85 + 2 × 1.5) mm and (53.975 + 2 × 1.5) mm at 300 DPI.
        Assert.AreEqual(860, bitmap.Width);
        Assert.AreEqual(673, bitmap.Height);
    }

    [TestMethod]
    public void SpineLabel_WithoutBleed_HasTrimSize()
    {
        using var bitmap = LabelRenderer.Render(Content(), LabelKind.Spine, dpi: 600, includeBleed: false);

        Assert.AreEqual(LabelGeometry.ToPixels(15, 600), bitmap.Width);
        Assert.AreEqual(LabelGeometry.ToPixels(54, 600), bitmap.Height);
    }

    [TestMethod]
    public void Export_WritesPngAndPdf_ForFrontAndSpine()
    {
        var folder = TestPaths.NewTempFolder();
        var artwork = Path.Combine(folder, "art.png");
        using (var art = LabelRenderer.Render(Content(), LabelKind.Spine, 72))
            File.WriteAllBytes(artwork, LabelRenderer.EncodePng(art));

        var files = LabelExporter.Export(Content(artwork), Path.Combine(folder, "out"), dpi: 150);

        CollectionAssert.AreEquivalent(new[] { "label-front.png", "label-front.pdf", "label-spine.png", "label-spine.pdf" },
            files.Select(Path.GetFileName).ToArray());

        var pdf = File.ReadAllBytes(files.Single(f => f.EndsWith("label-front.pdf")));
        var text = Encoding.Latin1.GetString(pdf);
        StringAssert.StartsWith(text, "%PDF-1.4");
        StringAssert.Contains(text, "/Filter /DCTDecode");
        StringAssert.Contains(text, "/TrimBox");
        StringAssert.EndsWith(text.TrimEnd(), "%%EOF");

        // The xref offset must point at the "xref" keyword.
        var startxref = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 9)..].Trim().Split('\n')[0]);
        Assert.AreEqual("xref", text.Substring(startxref, 4));
    }

    [TestMethod]
    public void ImageProbe_ReadsSize_AndAdvises()
    {
        var folder = TestPaths.NewTempFolder();
        var path = Path.Combine(folder, "label.png");
        using (var bitmap = LabelRenderer.Render(Content(), LabelKind.Front, 72, includeBleed: false))
            File.WriteAllBytes(path, LabelRenderer.EncodePng(bitmap));

        var facts = ImageProbe.Inspect(path)!;

        Assert.AreEqual(198, facts.Width);
        Assert.IsNotNull(ImageProbe.Advise(facts, 1850, 500));
        Assert.IsNull(ImageProbe.Advise(facts, 1200, 400, maximumOnly: true));
    }
}
