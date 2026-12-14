using PDF_AP.Core.Local;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace PDF_AP.Tests;

public class Vector2DAndApi610Tests : IDisposable
{
    private readonly string _tempDir;

    public Vector2DAndApi610Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PDF_AP_VecTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void VisualWordBuilder_OutOfStreamOrderLetters_SortsVisuallyWithoutMissingWords()
    {
        var pdfPath = Path.Combine(_tempDir, "stream_order.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        // Intentionally write right-side token BEFORE left-side token on the same line
        page.AddText("250", 10, new PdfPoint(220, 700), font);
        page.AddText("Rated Flow", 10, new PdfPoint(50, 700), font);
        page.AddText("m3/h", 10, new PdfPoint(255, 700), font);

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        var words = VisualWordBuilder.BuildVisualWords(p, Array.Empty<PDF_AP.Core.Models.StrikeBox>());

        Assert.Contains(words, w => w.Text == "Rated");
        Assert.Contains(words, w => w.Text == "Flow");
        Assert.Contains(words, w => w.Text == "250");
        Assert.Contains(words, w => w.Text == "m3/h");
        // Left-to-right visual order preserved
        var ratedIdx = words.FindIndex(w => w.Text == "Rated");
        var flowValIdx = words.FindIndex(w => w.Text == "250");
        Assert.True(ratedIdx < flowValIdx);
    }

    [Fact]
    public void Vector2DGridExtractor_MixedColumnBands_AndSingleOutsideNoteWord_ConservesAllWords()
    {
        var pdfPath = Path.Combine(_tempDir, "mixed_bands.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        // Outer box: X [40..520], Y [600..740]
        page.DrawLine(new PdfPoint(40, 740), new PdfPoint(520, 740));
        page.DrawLine(new PdfPoint(40, 710), new PdfPoint(520, 710));
        page.DrawLine(new PdfPoint(40, 675), new PdfPoint(520, 675));
        page.DrawLine(new PdfPoint(40, 640), new PdfPoint(520, 640));
        page.DrawLine(new PdfPoint(40, 640), new PdfPoint(40, 740));
        page.DrawLine(new PdfPoint(520, 640), new PdfPoint(520, 740));

        // Band 1 (Y 710..740): 2 columns (split at X=260)
        page.DrawLine(new PdfPoint(260, 710), new PdfPoint(260, 740));
        page.AddText("Service", 10, new PdfPoint(50, 720), font);
        page.AddText("Boiler Feed Pump", 10, new PdfPoint(270, 720), font);

        // Band 2 (Y 675..710 & 640..675): 4 columns (splits at X=160, 280, 400)
        page.DrawLine(new PdfPoint(160, 640), new PdfPoint(160, 710));
        page.DrawLine(new PdfPoint(280, 640), new PdfPoint(280, 710));
        page.DrawLine(new PdfPoint(400, 640), new PdfPoint(400, 710));

        page.AddText("Item", 10, new PdfPoint(50, 690), font);
        page.AddText("Rated", 10, new PdfPoint(170, 690), font);
        page.AddText("Normal", 10, new PdfPoint(290, 690), font);
        page.AddText("Unit", 10, new PdfPoint(410, 690), font);

        page.AddText("Flow", 10, new PdfPoint(50, 655), font);
        page.AddText("180", 10, new PdfPoint(170, 655), font);
        page.AddText("150", 10, new PdfPoint(290, 655), font);
        page.AddText("m3/h", 10, new PdfPoint(410, 655), font);

        // Single stray note word outside the bottom border (must NOT be dropped!)
        page.AddText("NOTE-1", 9, new PdfPoint(45, 620), font);

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        bool ok = Vector2DGridExtractor.TryExtract2DTable(
            p, Array.Empty<PDF_AP.Core.Models.StrikeBox>(),
            out var rows, out _, out var allWords, out _);

        Assert.True(ok);
        var flat = string.Join(" ", rows.SelectMany(r => r));
        Assert.Contains("Boiler Feed Pump", flat);
        Assert.Contains("180", flat);
        Assert.Contains("150", flat);
        Assert.Contains("NOTE-1", flat);

        // Band 1 kept "Boiler Feed Pump" together in col 1 (not chopped by X=280/400 from Band 2!)
        Assert.Contains(rows, r => r.Any(c => c.Contains("Boiler Feed Pump")));
        var (cov, _) = PopplerBatchAuditor.EvaluateWordConservation(allWords, null, rows);
        Assert.Equal(100.0, cov);
    }

    [Fact]
    public void Api610DatasheetExtractor_ContinuationSheet_SolidLines_ExtractsBothPanels()
    {
        var pdfPath = Path.Combine(_tempDir, "api610_cont.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);

        // Center vertical divider across body (X = 300)
        page.DrawLine(new PdfPoint(300, 450), new PdfPoint(300, 740));

        // 5 sequential rows (continuation sheet < 12 rows, solid lines instead of dashed)
        int[] ys = [720, 670, 620, 570, 520];
        for (int i = 0; i < ys.Length; i++)
        {
            int rowNum = 41 + i;
            page.AddText(rowNum.ToString(), 9, new PdfPoint(30, ys[i]), font);
            page.AddText($"Casing Material {rowNum}", 9, new PdfPoint(55, ys[i]), font);
            page.AddText("A216 WCB", 9, new PdfPoint(200, ys[i]), font);
            page.AddText($"Seal Plan {rowNum}", 9, new PdfPoint(315, ys[i]), font);
            page.AddText("Plan 11", 9, new PdfPoint(440, ys[i]), font);
            page.DrawLine(new PdfPoint(25, ys[i] - 12), new PdfPoint(560, ys[i] - 12));
        }

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        bool ok = Vector2DGridExtractor.TryExtract2DTable(
            p, Array.Empty<PDF_AP.Core.Models.StrikeBox>(),
            out var rows, out _, out _, out var label);

        Assert.True(ok);
        Assert.Contains("API-610", label);
        Assert.Contains(rows, r => r[0] == "41" && r.Any(c => c.Contains("A216 WCB")) && r.Any(c => c.Contains("Plan 11")));
        Assert.Contains(rows, r => r[0] == "45" && r.Any(c => c.Contains("Seal Plan 45")));
    }

    [Fact]
    public void TinyA3PmsFont_DecimalsSpacesAndMultiColumnGrid_PreservesColumnsAndValues()
    {
        var pdfPath = Path.Combine(_tempDir, "tiny_a3_pms.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A3);

        // 7 vertical dividers => 6 columns (>=6 triggers full 2D grid, NOT API-610)
        double[] colXs = [50, 70, 110, 140, 260, 310, 360];
        double[] rowYs = [790, 775, 755, 740, 725, 710];
        foreach (double y in rowYs) page.DrawLine(new PdfPoint(colXs[0], y), new PdfPoint(colXs[^1], y));
        foreach (double x in colXs) page.DrawLine(new PdfPoint(x, rowYs[^1]), new PdfPoint(x, rowYs[0]));

        page.AddText("Sr. No", 2.5, new PdfPoint(53, 780), font);
        page.AddText("Pipe Class", 2.5, new PdfPoint(73, 780), font);
        page.AddText("Rating", 2.5, new PdfPoint(113, 780), font);
        page.AddText("Service", 2.5, new PdfPoint(143, 780), font);
        page.AddText("CA", 2.5, new PdfPoint(263, 780), font);
        page.AddText("Temp", 2.5, new PdfPoint(313, 780), font);

        // Sequential rows 94..97 with wrapped description in row 94 and decimals (-5.0, 0.0, 3.0)
        page.AddText("94", 2.2, new PdfPoint(55, 763), font);
        page.AddText("17320NX", 2.2, new PdfPoint(73, 763), font);
        page.AddText("150", 2.2, new PdfPoint(115, 763), font);
        page.AddText("COOLING WATER (U/G)", 2.2, new PdfPoint(143, 768), font);
        page.AddText("SURFACE WATER DRAINS", 2.2, new PdfPoint(143, 762), font);
        page.AddText("0.0", 2.2, new PdfPoint(265, 763), font);
        page.AddText("-5.0", 2.2, new PdfPoint(315, 763), font);

        string[] classes = ["31008N", "11008N-KS", "11210NX"];
        for (int i = 0; i < 3; i++)
        {
            double y = 746 - i * 15;
            page.AddText((95 + i).ToString(), 2.2, new PdfPoint(55, y), font);
            page.AddText(classes[i], 2.2, new PdfPoint(73, y), font);
            page.AddText("300", 2.2, new PdfPoint(115, y), font);
            page.AddText("ASTM A106 GRADE B", 2.2, new PdfPoint(143, y), font);
            page.AddText("3.0", 2.2, new PdfPoint(265, y), font);
            page.AddText("0.0", 2.2, new PdfPoint(315, y), font);
        }

        File.WriteAllBytes(pdfPath, builder.Build());

        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);
        bool ok = Vector2DGridExtractor.TryExtract2DTable(
            p, StrikeDetector.CollectStrikeSegments(p),
            out var rows, out _, out _, out var label);

        Assert.True(ok);
        Assert.Contains("Vector Grid", label);
        Assert.Equal(5, rows.Count);
        Assert.Equal("94", rows[1][0]);
        Assert.Equal("17320NX", rows[1][1]);
        Assert.Equal("150", rows[1][2]);
        Assert.Contains("COOLING WATER (U/G)", rows[1][3]);
        Assert.Contains("SURFACE WATER DRAINS", rows[1][3]);
        Assert.Equal("0.0", rows[1][4]);
        Assert.Equal("-5.0", rows[1][5]);
        Assert.Equal("11008N-KS", rows[3][1]);
        Assert.Equal("ASTM A106 GRADE B", rows[3][3]);
        Assert.Equal("3.0", rows[3][4]);
    }

    [Fact]
    public void Vector2DGridExtractor_TwinTablesOverFullWidthLedgerLines_SplitsWithoutRowCollisions()
    {
        var pdfPath = Path.Combine(_tempDir, "twin_ledger_tables.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(842, 595); // Landscape

        // Outer full-width page ledger horizontal lines every 16pt spanning [40..780] (between rows)
        for (int i = 0; i < 12; i++)
        {
            double y = 522 - i * 16;
            page.DrawLine(new PdfPoint(40, y), new PdfPoint(780, y));
        }
        // Vertical box divider between left & right panels at x=360
        page.DrawLine(new PdfPoint(360, 340), new PdfPoint(360, 522));
        // Disjoint sub-header lines on left vs right
        page.DrawLine(new PdfPoint(50, 504), new PdfPoint(330, 504));
        page.DrawLine(new PdfPoint(385, 504), new PdfPoint(750, 504));

        // Left table (Material descriptions - 4 cols, ends well before x=360)
        page.AddText("CODE", 7, new PdfPoint(55, 508), font);
        page.AddText("ITEM", 7, new PdfPoint(110, 508), font);
        page.AddText("DN", 7, new PdfPoint(190, 508), font);
        page.AddText("MATERIAL", 7, new PdfPoint(250, 508), font);
        for (int r = 1; r <= 6; r++)
        {
            double y = 508 - r * 16;
            page.AddText($"L{r}", 7, new PdfPoint(55, y), font);
            page.AddText($"LeftPart {r}", 7, new PdfPoint(110, y), font);
            page.AddText("DN 15-40", 7, new PdfPoint(190, y), font);
            page.AddText("ASTM A105N", 7, new PdfPoint(250, y), font);
        }

        // Right table (Components + sizes - completely different items!)
        page.AddText("COMPONENT", 7, new PdfPoint(390, 508), font);
        page.AddText("MESC", 7, new PdfPoint(510, 508), font);
        page.AddText("15", 7, new PdfPoint(580, 508), font);
        page.AddText("20", 7, new PdfPoint(620, 508), font);
        for (int r = 1; r <= 6; r++)
        {
            double y = 510 - r * 16 - 2; // independent Y inside cell band (never intersecting ledger line)
            page.AddText($"RightValve {r}", 7, new PdfPoint(390, y), font);
            page.AddText($"77110{r}", 7, new PdfPoint(510, y), font);
            page.AddText($"10{r}1", 7, new PdfPoint(580, y), font);
            page.AddText($"20{r}1", 7, new PdfPoint(620, y), font);
        }

        File.WriteAllBytes(pdfPath, builder.Build());
        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);

        var ok = Vector2DGridExtractor.TryExtract2DTable(
            p, StrikeDetector.CollectStrikeSegments(p),
            out var rows, out _, out _, out _);

        Assert.True(ok);
        // No single row should ever pair a Left table token with a Right table token!
        Assert.DoesNotContain(rows, r =>
            r.Any(c => c.Contains("LeftPart")) && r.Any(c => c.Contains("RightValve")));
        Assert.Contains(rows, r => r.Any(c => c == "LeftPart 3") && r.Any(c => c == "ASTM A105N"));
        Assert.Contains(rows, r => r.Any(c => c == "RightValve 4") && r.Any(c => c == "771104"));
    }

    [Fact]
    public void Vector2DGridExtractor_SingleWideTableWithDenseFiveCharCodes_KeepsSingleRowAndSplitsColumns()
    {
        var pdfPath = Path.Combine(_tempDir, "wide_dense_codes.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(842, 595);

        // Outer ledger lines + ONE inner spanning rule connecting Item..Sizes
        for (int i = 0; i < 8; i++)
        {
            double y = 520 - i * 16;
            page.DrawLine(new PdfPoint(50, y), new PdfPoint(650, y));
        }
        page.DrawLine(new PdfPoint(70, 504), new PdfPoint(580, 504));

        // Wide table: Item description | MESC | 15 | 20 | 25 | 40
        // Leave >= 22pt gap between Item description and MESC so we also test X-cut protection!
        double[] xs = { 70, 175, 220, 241, 262, 283 };
        string[] hdr = { "Item description", "MESC", "15", "20", "25", "40" };
        for (int c = 0; c < hdr.Length; c++)
            page.AddText(hdr[c], 6, new PdfPoint(xs[c], 508), font);

        string[][] data =
        {
            new[] { "Pipe", "743623", "181S", "261S", "341S", "501S" },
            new[] { "Spacer ring", "768915", "558S", "562S", "566S", "568S" },
            new[] { "Blind flange", "766510", "5001S", "5011S", "5021S", "5031S" },
            new[] { "Spade", "768950", "3721S", "3741S", "3761S", "3781S" }
        };
        for (int r = 0; r < data.Length; r++)
        {
            double y = 492 - r * 16;
            for (int c = 0; c < data[r].Length; c++)
                page.AddText(data[r][c], 6, new PdfPoint(xs[c], y), font);
        }

        File.WriteAllBytes(pdfPath, builder.Build());
        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);

        var ok = Vector2DGridExtractor.TryExtract2DTable(
            p, StrikeDetector.CollectStrikeSegments(p),
            out var rows, out _, out _, out _);

        Assert.True(ok);
        var blindRow = rows.FirstOrDefault(r => r.Any(c => c.Contains("Blind flange")));
        Assert.NotNull(blindRow);
        // Must stay on ONE row with MESC and EVERY 5-char code separated into its own column
        Assert.Contains("766510", blindRow!);
        Assert.Contains("5001S", blindRow!);
        Assert.Contains("5011S", blindRow!);
        Assert.Contains("5021S", blindRow!);
        Assert.Contains("5031S", blindRow!);
        Assert.DoesNotContain(blindRow!, c => c.Contains("5001S 5011S"));
    }

    [Fact]
    public void Vector2DGridExtractor_PartialCornerBoxOverProseLines_DoesNotClipProseAtBoxEdge()
    {
        var pdfPath = Path.Combine(_tempDir, "partial_corner_prose.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(842, 595);

        // Reproduce P03 geometry: outer horizontal frame + small top-left vertical divider at x=206
        page.DrawLine(new PdfPoint(50, 560), new PdfPoint(780, 560));
        page.DrawLine(new PdfPoint(50, 520), new PdfPoint(206, 520));
        page.DrawLine(new PdfPoint(50, 500), new PdfPoint(770, 500));
        page.DrawLine(new PdfPoint(50, 260), new PdfPoint(770, 260));
        page.DrawLine(new PdfPoint(206, 500), new PdfPoint(206, 520));
        page.DrawLine(new PdfPoint(770, 260), new PdfPoint(770, 500));

        page.AddText("CLASS 33421N", 8, new PdfPoint(60, 506), font);
        page.AddText("This piping class is derived from Shell DEP specification for process service.", 8, new PdfPoint(80, 475), font);
        page.AddText("7. No threaded or Socket Weld fittings are allowed in process piping.", 8, new PdfPoint(80, 445), font);
        page.AddText("37. Usage of soft seated ball valves shall be restricted to 150 deg C.", 8, new PdfPoint(80, 415), font);

        File.WriteAllBytes(pdfPath, builder.Build());
        using var doc = PdfDocument.Open(pdfPath);
        var p = doc.GetPage(1);

        var ok = Vector2DGridExtractor.TryExtract2DTable(
            p, StrikeDetector.CollectStrikeSegments(p),
            out var rows, out _, out _, out _);

        Assert.True(ok);
        Assert.Contains(rows, r => r.Any(c => c.Contains("7. No threaded or Socket Weld fittings are allowed in process piping.")));
        Assert.Contains(rows, r => r.Any(c => c.Contains("37. Usage of soft seated ball valves shall be restricted to 150 deg C.")));
    }
}
