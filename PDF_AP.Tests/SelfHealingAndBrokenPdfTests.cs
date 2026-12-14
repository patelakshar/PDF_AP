using OpenCvSharp;
using PDF_AP.Core.Local;
using PDF_AP.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace PDF_AP.Tests;

public class SelfHealingAndBrokenPdfTests : IDisposable
{
    private readonly string _tempDir;

    public SelfHealingAndBrokenPdfTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PDF_AP_SelfHeal_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void PdfHealthInspector_DetectsOutlinedVectorText_AndTriggersEscalation()
    {
        var pdfPath = Path.Combine(_tempDir, "outlined_fonts.pdf");
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(PageSize.A4);

        // Draw 180 tiny glyph-sized stroked paths (zero real Letter characters!)
        for (int row = 0; row < 9; row++)
        {
            for (int col = 0; col < 20; col++)
            {
                double x = 50 + col * 8;
                double y = 700 - row * 18;
                page.DrawRectangle(new PdfPoint(x, y), 4.0, 6.0);
            }
        }

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var health = PdfHealthInspector.Inspect(doc.GetPage(1));

        Assert.True(health.HasOutlinedVectorText);
        Assert.False(health.IsDigitalUsable);

        var emptyResult = new PageExtractionResult { PageNumber = 1, RouteUsed = "Empty" };
        var target = WordConservationGate.EvaluateEscalation(emptyResult, new ExtractionOptions(), isScannedPage: true, hasLargeImage: false, health);
        Assert.Equal(EscalationTarget.PaddleVlTable, target);
    }

    [Fact]
    public void PageQualityAuditor_RepairsShreddedProseAndHiddenOcrPunctNoise()
    {
        var result = new PageExtractionResult
        {
            PageNumber = 1,
            RouteUsed = "Local2D (Column Aligned)",
            SourceWordCount = 20,
            WordConservationPercent = 100.0,
            TableRows = new List<List<string>>
            {
                new() { "10.", "The", "pump", "shall", "operate", "safely", "across", "range." },
                new() { ",,,", "", "", "", "", "", "", "" },
                new() { "````````,,,,", "--", "", "", "", "", "", "" }
            }
        };

        var health = new PageHealthReport(20, 100, false, false, false, false, 0, 0.0, true, new List<string>());
        PageQualityAuditor.AuditAndRepair(result, health, new ExtractionOptions());

        Assert.Single(result.TableRows);
        Assert.Equal("10.", result.TableRows[0][0]);
        Assert.Equal("The pump shall operate safely across range.", result.TableRows[0][1]);
        Assert.Contains(result.AutoRepairsApplied, r => r.StartsWith("StrippedOcrPunctNoiseRows:2"));
        Assert.Contains(result.AutoRepairsApplied, r => r.StartsWith("CoalescedShreddedProseRows:1"));
        Assert.Equal(100, result.QualityScore);
    }

    [Fact]
    public void Api610DatasheetExtractor_DoesNotSplitContinuousNumberedProseNotes()
    {
        var pdfPath = Path.Combine(_tempDir, "numbered_notes.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        // Box around full width (includes vertical center line from an inner divider box far away or vertical page margin)
        page.DrawLine(new PdfPoint(295, 300), new PdfPoint(295, 760));
        for (int i = 0; i < 6; i++)
        {
            double y = 720 - i * 40;
            page.AddText((35 + i).ToString(), 9, new PdfPoint(40, y), font);
            // Continuous sentence deliberately crossing X=295
            page.AddText("Piping class specification requires full verification across both halves of this line cleanly.", 9, new PdfPoint(70, y), font);
        }

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        var words = VisualWordBuilder.BuildVisualWords(p, Array.Empty<StrikeBox>());
        var (hSegs, vSegs, _) = Vector2DGridExtractor.ExtractVectorSegments(p, p.Letters);

        bool hijackedByApi610 = Api610DatasheetExtractor.TryExtract(p, words, hSegs, vSegs, out _, out _, out _);
        Assert.False(hijackedByApi610);
    }

    [Fact]
    public void PopplerBatchAuditor_SplitsTocDotLeadersAccurately()
    {
        var extracted = new List<List<string>>
        {
            new() { "Annex D (normative)", "Standard baseplates...........................................106" }
        };
        var sourceWords = new List<VisualWord>
        {
            new(10, 80, 700, 710, 10, 70, "Annex"),
            new(85, 95, 700, 710, 10, 10, "D"),
            new(100, 160, 700, 710, 10, 60, "(normative)"),
            new(180, 240, 700, 710, 10, 60, "Standard"),
            new(245, 500, 700, 710, 10, 255, "baseplates...........................................106")
        };

        var (pct, missing) = PopplerBatchAuditor.EvaluateWordConservation(sourceWords, null, extracted);
        Assert.Equal(100.0, pct);
        Assert.Empty(missing);
    }

    [Fact]
    public void PageQualityAuditor_FlagsCorruptOutputChars_AndTriggersVlmEscalation()
    {
        var result = new PageExtractionResult
        {
            PageNumber = 1,
            RouteUsed = "Local2D (Column Aligned)",
            SourceWordCount = 30,
            WordConservationPercent = 96.0,
            TableRows = new List<List<string>>
            {
                new() { "Header", "Value" },
                new() { "Flow \uFFFD\uFFFD\uFFFD", "120 \uE001\uE002" }
            }
        };
        var health = new PageHealthReport(30, 60, true, false, false, false, 0, 0.0, false, new List<string> { "CorruptToUnicode(5/60)" });
        PageQualityAuditor.AuditAndRepair(result, health, new ExtractionOptions());

        Assert.True(result.QualityScore < 75);
        Assert.Contains("ReplacementCharsInOutput", result.QualityIssues);
        Assert.Contains("CorruptPdfFontEncoding", result.QualityIssues);

        var target = WordConservationGate.EvaluateEscalation(result, new ExtractionOptions(), isScannedPage: true, hasLargeImage: false, health);
        Assert.NotEqual(EscalationTarget.None, target);
    }

    [Fact]
    public void OpenCvFastAnalyzer_SplitsGridTableAndFreeTextRegions_ForSpecializedVlmRouting()
    {
        using var mat = new Mat(600, 600, MatType.CV_8UC3, new Scalar(255, 255, 255));

        // Top region (Y=30..210): bordered 2x2 table -> routes to PaddleOCR-VL-1.8
        Cv2.Line(mat, new Point(40, 30), new Point(540, 30), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(40, 120), new Point(540, 120), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(40, 210), new Point(540, 210), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(40, 30), new Point(40, 210), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(280, 30), new Point(280, 210), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(540, 30), new Point(540, 210), new Scalar(0, 0, 0), 2);
        Cv2.PutText(mat, "TAG", new Point(60, 85), HersheyFonts.HersheySimplex, 0.7, new Scalar(0, 0, 0), 2);
        Cv2.PutText(mat, "CLASS", new Point(300, 85), HersheyFonts.HersheySimplex, 0.7, new Scalar(0, 0, 0), 2);

        // Bottom region (Y=380..480): unruled text note -> routes to Chandra
        Cv2.PutText(mat, "NOTE: Verify hydrotest pressure", new Point(60, 420), HersheyFonts.HersheySimplex, 0.7, new Scalar(0, 0, 0), 2);

        Cv2.ImEncode(".png", mat, out var pngBytes);
        var regions = OpenCvFastAnalyzer.ExtractInkRegionCrops(pngBytes, maxRegions: 4);

        Assert.Equal(2, regions.Count);
        Assert.True(regions[0].HasTableGridLines);
        Assert.False(regions[1].HasTableGridLines);
    }

    [Fact]
    public void OpenCvFastAnalyzer_SortBoxesByXyCut_OrdersTwoTallColumnsLeftThenRight()
    {
        // Two side-by-side tall columns separated by a 60px central gutter
        var rightTop = new Rect(340, 50, 200, 120);
        var leftBottom = new Rect(40, 220, 200, 120);
        var leftTop = new Rect(40, 60, 200, 120);
        var rightBottom = new Rect(340, 210, 200, 120);

        var sorted = OpenCvFastAnalyzer.SortBoxesByXyCut(new List<Rect> { rightTop, leftBottom, leftTop, rightBottom });

        // Left column fully finishes (leftTop -> leftBottom) before Right column (rightTop -> rightBottom)
        Assert.Equal(new[] { leftTop, leftBottom, rightTop, rightBottom }, sorted);
    }
}
