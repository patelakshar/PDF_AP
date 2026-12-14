using System.IO.Compression;
using OpenCvSharp;
using PDF_AP.Core.Local;
using PDF_AP.Core.Models;
using PDF_AP.Core.Paddle;
using PDF_AP.Core.Pipeline;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace PDF_AP.Tests;

public class PipelineAndParsersTests : IDisposable
{
    private readonly string _tempDir;

    public PipelineAndParsersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PDF_AP_PipeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void StructuredTableParser_ParsesPaddleVlOtslWithColAndRowSpans()
    {
        string otsl =
            "<fcel>ALLOWABLE LOADS<lcel><lcel><nl>" +
            "<fcel>NOZZLE<fcel>FX (kN)<fcel>FY (kN)<nl>" +
            "<fcel>N1<fcel>12.5<fcel>8.0<nl>";

        var (rows, merges, aligned) = StructuredTableParser.ParseAny(otsl);

        Assert.Equal(3, rows.Count);
        Assert.Equal("ALLOWABLE LOADS", rows[0][0]);
        Assert.Contains(merges, m => m.Row == 0 && m.Col == 0 && m.ColSpan == 3);
        Assert.Contains("N1 | 12.5 | 8.0", aligned);
    }

    [Fact]
    public void StructuredTableParser_ParsesChandraHtmlWithCheckboxesAndSpans()
    {
        string chandraHtml = """
            <table>
              <tr><th colspan="2">Pump Inspection</th></tr>
              <tr><td>Hydrotest Passed</td><td><input type="checkbox" checked> Yes</td></tr>
              <tr><td>Witnessed</td><td><input type="checkbox"> Hold</td></tr>
            </table>
            """;

        var (rows, merges, _) = StructuredTableParser.ParseAny(chandraHtml);

        Assert.Equal(3, rows.Count);
        Assert.Contains(merges, m => m.Row == 0 && m.Col == 0 && m.ColSpan == 2);
        Assert.Contains("☑", rows[1][1]);
        Assert.Contains("☐", rows[2][1]);
    }

    [Fact]
    public void OpenCvFastAnalyzer_MorphologicalGridCells_FindsNonEmptyCellsOnly()
    {
        using var mat = new Mat(300, 400, MatType.CV_8UC3, new Scalar(255, 255, 255));
        // Draw 2x2 table grid lines
        Cv2.Line(mat, new Point(20, 20), new Point(380, 20), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(20, 150), new Point(380, 150), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(20, 280), new Point(380, 280), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(20, 20), new Point(20, 280), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(200, 20), new Point(200, 280), new Scalar(0, 0, 0), 2);
        Cv2.Line(mat, new Point(380, 20), new Point(380, 280), new Scalar(0, 0, 0), 2);

        // Put text pixels inside 3 cells and leave bottom-right cell empty
        Cv2.PutText(mat, "TAG", new Point(50, 90), HersheyFonts.HersheySimplex, 0.8, new Scalar(0, 0, 0), 2);
        Cv2.PutText(mat, "P-101", new Point(230, 90), HersheyFonts.HersheySimplex, 0.8, new Scalar(0, 0, 0), 2);
        Cv2.PutText(mat, "FLOW", new Point(50, 220), HersheyFonts.HersheySimplex, 0.8, new Scalar(0, 0, 0), 2);

        var cells = OpenCvFastAnalyzer.ExtractMorphologicalCellBoxes(mat);

        Assert.Equal(3, cells.Count);
        Assert.DoesNotContain(cells, c => c.Row == 1 && c.Col == 1);
    }

    [Fact]
    public async Task UnifiedPdfExtractor_EndToEndMultiPage_ExtractsAndExportsAllFormats()
    {
        var pdfPath = Path.Combine(_tempDir, "multi_page_spec.pdf");
        var outDir = Path.Combine(_tempDir, "out");

        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        // Page 1: Bordered table with struck value & correction rule target ("Plug NPT")
        var p1 = builder.AddPage(PageSize.A4);
        p1.DrawLine(new PdfPoint(40, 740), new PdfPoint(500, 740));
        p1.DrawLine(new PdfPoint(40, 710), new PdfPoint(500, 710));
        p1.DrawLine(new PdfPoint(40, 680), new PdfPoint(500, 680));
        p1.DrawLine(new PdfPoint(40, 680), new PdfPoint(40, 740));
        p1.DrawLine(new PdfPoint(220, 680), new PdfPoint(220, 740));
        p1.DrawLine(new PdfPoint(500, 680), new PdfPoint(500, 740));
        p1.AddText("Component", 10, new PdfPoint(50, 720), font);
        p1.AddText("Material", 10, new PdfPoint(230, 720), font);
        p1.AddText("Drain", 10, new PdfPoint(50, 690), font);
        p1.AddText("Plug NPT", 10, new PdfPoint(230, 690), font);
        p1.SetStrokeColor(255, 0, 0);
        p1.DrawLine(new PdfPoint(48, 693.5), new PdfPoint(82, 693.5));

        // Page 2: Clean digital text specs
        var p2 = builder.AddPage(PageSize.A4);
        p2.AddText("Tag No", 10, new PdfPoint(50, 720), font);
        p2.AddText("P-201A", 10, new PdfPoint(180, 720), font);
        p2.AddText("Design Pressure", 10, new PdfPoint(50, 700), font);
        p2.AddText("45 bar.g", 10, new PdfPoint(180, 700), font);

        File.WriteAllBytes(pdfPath, builder.Build());

        using var extractor = new UnifiedPdfExtractor();
        var docRes = await extractor.ExtractDocumentAsync(pdfPath, new ExtractionOptions
        {
            Profile = ExtractionProfile.LocalFastOnly,
            EnablePopplerBatchAudit = false
        });

        Assert.Equal(2, docRes.TotalPages);
        Assert.Equal(100.0, docRes.AverageWordConservationPercent);
        Assert.Contains("~~Drain~~", docRes.Pages[0].AlignedText);
        Assert.Contains("Plug-NPT", docRes.Pages[0].AlignedText); // CorrectionApplier default rule applied!
        Assert.Contains("P-201A", docRes.Pages[1].AlignedText);

        OutputExporter.ExportAll(docRes, outDir);

        string xlsx = Path.Combine(outDir, "multi_page_spec.xlsx");
        string csv = Path.Combine(outDir, "multi_page_spec.csv");
        string md = Path.Combine(outDir, "multi_page_spec.md");
        string json = Path.Combine(outDir, "multi_page_spec.audit.json");

        Assert.True(File.Exists(xlsx));
        Assert.True(File.Exists(csv));
        Assert.True(File.Exists(md));
        Assert.True(File.Exists(json));

        using var zip = ZipFile.OpenRead(xlsx);
        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheetEntry);
        using var sr = new StreamReader(sheetEntry!.Open());
        string xml = await sr.ReadToEndAsync();
        Assert.Contains("<strike/>", xml);
        Assert.Contains("Drain", xml);
    }
}
