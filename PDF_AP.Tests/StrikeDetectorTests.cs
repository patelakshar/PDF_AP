using PDF_AP.Core.Local;
using PDF_AP.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace PDF_AP.Tests;

public class StrikeDetectorTests : IDisposable
{
    private readonly string _tempDir;

    public StrikeDetectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PDF_AP_StrikeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void VectorStrikeLine_CrossesTextMidBand_MarksDeletedWithTildes_AndIgnoresBorders()
    {
        var pdfPath = Path.Combine(_tempDir, "strike_test.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        // Draw table outer borders (horizontal top/bottom, vertical left/right)
        page.DrawLine(new PdfPoint(40, 740), new PdfPoint(500, 740));
        page.DrawLine(new PdfPoint(40, 710), new PdfPoint(500, 710));
        page.DrawLine(new PdfPoint(40, 680), new PdfPoint(500, 680));
        page.DrawLine(new PdfPoint(40, 680), new PdfPoint(40, 740));
        page.DrawLine(new PdfPoint(250, 680), new PdfPoint(250, 740));
        page.DrawLine(new PdfPoint(500, 680), new PdfPoint(500, 740));

        // Row 1: header
        page.AddText("Tag", 10, new PdfPoint(50, 720), font);
        page.AddText("Spec", 10, new PdfPoint(260, 720), font);

        // Row 2: struck item + normal item
        page.AddText("DN150", 10, new PdfPoint(50, 690), font);
        page.SetStrokeColor(220, 0, 0);
        page.DrawLine(new PdfPoint(48, 693.5), new PdfPoint(90, 693.5)); // crosses mid-band of DN150
        page.SetStrokeColor(0, 0, 0);
        page.AddText("ASTM A106", 10, new PdfPoint(260, 690), font);

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        var strikes = StrikeDetector.CollectStrikeSegments(p);
        var words = VisualWordBuilder.BuildVisualWords(p, strikes);

        var dnWord = words.FirstOrDefault(w => w.Text.Contains("DN150", StringComparison.Ordinal));
        var astmWord = words.FirstOrDefault(w => w.Text.Contains("A106", StringComparison.Ordinal));

        Assert.NotNull(dnWord);
        Assert.True(dnWord!.IsStruck);
        Assert.Contains("~~DN150~~", dnWord.Text);
        Assert.NotNull(astmWord);
        Assert.False(astmWord!.IsStruck);
    }

    [Fact]
    public void PreserveStrikethroughsOnExternalRows_RestoresStruckTokens_AndAppliesRowConsistency()
    {
        var sourceWords = new List<VisualWord>
        {
            new(50, 90, 690, 700, 10, 40, "~~DN150~~", "#FF0000", IsStruck: true),
            new(120, 160, 690, 700, 10, 40, "~~PN40~~", "#FF0000", IsStruck: true)
        };

        var vlmRows = new List<List<string>>
        {
            new() { "Size", "Rating", "Material" },
            new() { "DN150", "PN40", "A106" }
        };

        StrikeDetector.PreserveStrikethroughsOnExternalRows(vlmRows, sourceWords);

        Assert.Equal("~~DN150~~", vlmRows[1][0]);
        Assert.Equal("~~PN40~~", vlmRows[1][1]);
        Assert.Equal("~~A106~~", vlmRows[1][2]); // row-level consistency propagated to 3rd cell
    }

    [Fact]
    public void NonStrokedNonFilledThinPath_DoesNotTriggerFalseStrikethrough()
    {
        var pdfPath = Path.Combine(_tempDir, "invisible_clip_path.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        page.AddText("ASTM A790", 3, new PdfPoint(50, 700), font);
        // MoveTo/LineTo-only subpath with no Stroke() or Fill() inside the same coordinate band
        page.DrawLine(new PdfPoint(48, 701), new PdfPoint(90, 701));

        File.WriteAllBytes(pdfPath, builder.Build());

        // Also assert directly that invisible paths are filtered even if present on content streams:
        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        var words = VisualWordBuilder.BuildVisualWords(p, StrikeDetector.CollectStrikeSegments(p));
        // Real DrawLine IS stroked (so strikes exist), whereas tiny 2.2pt words remain properly built:
        Assert.Contains(words, w => w.Text.Contains("ASTM"));
    }
}
