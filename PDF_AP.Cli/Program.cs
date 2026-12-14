using OpenCvSharp;
using PDF_AP.Core.Chandra;
using PDF_AP.Core.Local;
using PDF_AP.Core.Models;
using PDF_AP.Core.Paddle;
using PDF_AP.Core.Pipeline;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace PDF_AP.Cli;

public static class Program
{
    private static readonly object ConsoleLock = new();

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string cmd = args[0].ToLowerInvariant();
        if (cmd == "inspect-page" && args.Length >= 3 && int.TryParse(args[2], out int pgNum))
        {
            InspectPage(args[1], pgNum);
            return 0;
        }
        if (cmd == "check-engines")
        {
            var opts = ParseOptions(args.Skip(1).ToArray(), out _, out _, out _);
            await CheckEnginesAsync(opts);
            return 0;
        }

        if (cmd == "demo")
        {
            var opts = ParseOptions(args.Skip(1).ToArray(), out string? outDir, out bool excludeStruck, out _);
            outDir ??= Path.Combine(Path.GetTempPath(), $"PDF_AP_Demo_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(outDir);
            string demoPdf = Path.Combine(outDir, "sample_3page_mixed.pdf");
            BuildDemoPdf(demoPdf);
            return await RunExtractAsync(demoPdf, outDir, opts, excludeStruck, trace: true);
        }

        if (cmd == "extract")
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Missing <input.pdf> path.");
                PrintUsage();
                return 1;
            }

            string pdfPath = args[1];
            var opts = ParseOptions(args.Skip(2).ToArray(), out string? outDir, out bool excludeStruck, out bool trace);
            outDir ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pdfPath)) ?? ".", "PDF_AP_Output");
            return await RunExtractAsync(pdfPath, outDir, opts, excludeStruck, trace);
        }

        Console.Error.WriteLine($"Unknown command: {args[0]}");
        PrintUsage();
        return 1;
    }

    private static async Task<int> RunExtractAsync(
        string pdfPath,
        string outDir,
        ExtractionOptions opts,
        bool excludeStruck,
        bool trace)
    {
        using var extractor = new UnifiedPdfExtractor();
        Action<string>? traceLog = trace
            ? msg => { lock (ConsoleLock) Console.WriteLine(msg); }
            : null;

        var progress = trace
            ? null
            : new Progress<(int Done, int Total, string Route)>(p =>
            {
                if (p.Done == 1 || p.Done == p.Total || p.Done % 10 == 0)
                {
                    lock (ConsoleLock) Console.WriteLine($"[{p.Done}/{p.Total}] Route: {p.Route}");
                }
            });

        var result = await extractor.ExtractDocumentAsync(pdfPath, opts, progress, CancellationToken.None, traceLog);
        OutputExporter.ExportAll(result, outDir, excludeStruck);

        string baseName = Path.GetFileNameWithoutExtension(result.FilePath);
        Console.WriteLine();
        Console.WriteLine("=== SUMMARY ===");
        Console.WriteLine($"Completed {result.TotalPages} page(s) in {result.TotalElapsedMs} ms | Avg Conservation: {result.AverageWordConservationPercent:0.0}% | Avg Quality: {result.AverageQualityScore:0.0}/100 | Flagged Pages: {result.LowQualityPageCount}");
        var flagged = result.Pages.Where(p => p.QualityIssues.Count > 0 || p.QualityScore < 85).Take(8).ToList();
        if (flagged.Count > 0)
        {
            Console.WriteLine("Self-Audit Warnings:");
            foreach (var fp in flagged)
                Console.WriteLine($"  - Page {fp.PageNumber} ({fp.QualityScore}/100): {string.Join(", ", fp.QualityIssues)}");
        }
        Console.WriteLine("Routes used:");
        foreach (var kv in result.RouteCounts.OrderByDescending(k => k.Value))
        {
            Console.WriteLine($"  - {kv.Key}: {kv.Value} page(s)");
        }
        Console.WriteLine("Output files:");
        Console.WriteLine($"  - Excel : {Path.GetFullPath(Path.Combine(outDir, $"{baseName}.xlsx"))}");
        Console.WriteLine($"  - CSV   : {Path.GetFullPath(Path.Combine(outDir, $"{baseName}.csv"))}");
        Console.WriteLine($"  - MD    : {Path.GetFullPath(Path.Combine(outDir, $"{baseName}.md"))}");
        Console.WriteLine($"  - Audit : {Path.GetFullPath(Path.Combine(outDir, $"{baseName}.audit.json"))}");
        return 0;
    }

    private static void BuildDemoPdf(string pdfPath)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        // Page 1: Digital bordered table with red vector strikethrough + CorrectionMemory target ("Plug NPT")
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
        p1.SetStrokeColor(220, 0, 0);
        p1.DrawLine(new PdfPoint(48, 693.5), new PdfPoint(82, 693.5));

        // Page 2: API 610 2-panel continuation sheet
        var p2 = builder.AddPage(PageSize.A4);
        p2.DrawLine(new PdfPoint(300, 480), new PdfPoint(300, 740));
        int[] ys = [720, 680, 640, 600, 560];
        for (int i = 0; i < ys.Length; i++)
        {
            int num = 41 + i;
            p2.AddText(num.ToString(), 9, new PdfPoint(30, ys[i]), font);
            p2.AddText($"Casing {num}", 9, new PdfPoint(55, ys[i]), font);
            p2.AddText("A216 WCB", 9, new PdfPoint(200, ys[i]), font);
            p2.AddText($"Seal {num}", 9, new PdfPoint(315, ys[i]), font);
            p2.AddText("Plan 11", 9, new PdfPoint(440, ys[i]), font);
            p2.DrawLine(new PdfPoint(25, ys[i] - 10), new PdfPoint(560, ys[i] - 10));
        }

        // Page 3: Real scanned image table (triggers OpenCV cell-crop + Split PaddleOCR rec-only + red pen strike!)
        var p3 = builder.AddPage(PageSize.A4);
        using var scanMat = new Mat(500, 900, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.Line(scanMat, new Point(40, 40), new Point(860, 40), new Scalar(0, 0, 0), 3);
        Cv2.Line(scanMat, new Point(40, 180), new Point(860, 180), new Scalar(0, 0, 0), 3);
        Cv2.Line(scanMat, new Point(40, 320), new Point(860, 320), new Scalar(0, 0, 0), 3);
        Cv2.Line(scanMat, new Point(40, 40), new Point(40, 320), new Scalar(0, 0, 0), 3);
        Cv2.Line(scanMat, new Point(440, 40), new Point(440, 320), new Scalar(0, 0, 0), 3);
        Cv2.Line(scanMat, new Point(860, 40), new Point(860, 320), new Scalar(0, 0, 0), 3);
        Cv2.PutText(scanMat, "ITEM", new Point(80, 125), HersheyFonts.HersheySimplex, 1.4, new Scalar(0, 0, 0), 3);
        Cv2.PutText(scanMat, "STATUS", new Point(480, 125), HersheyFonts.HersheySimplex, 1.4, new Scalar(0, 0, 0), 3);
        Cv2.PutText(scanMat, "DN150", new Point(80, 265), HersheyFonts.HersheySimplex, 1.4, new Scalar(0, 0, 0), 3);
        Cv2.PutText(scanMat, "APPROVED", new Point(480, 265), HersheyFonts.HersheySimplex, 1.4, new Scalar(0, 0, 0), 3);
        // Red pen strike through DN150
        Cv2.Line(scanMat, new Point(70, 250), new Point(250, 250), new Scalar(0, 0, 230), 4);
        Cv2.ImEncode(".png", scanMat, out var scanPng);
        p3.AddPng(scanPng, new PdfRectangle(40, 350, 550, 740));

        File.WriteAllBytes(pdfPath, builder.Build());
    }

    private static void InspectPage(string pdfPath, int pageNum)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdfPath);
        var page = doc.GetPage(pageNum);
        var (hSegs, vSegs, dashed) = Vector2DGridExtractor.ExtractVectorSegments(page, page.Letters);
        var strikes = StrikeDetector.CollectStrikeSegments(page);
        var words = VisualWordBuilder.BuildVisualWords(page, strikes);

        Console.WriteLine($"Page {pageNum}: {page.Width:0.0}x{page.Height:0.0}, Letters={page.Letters.Count}, Paths={StrikeDetector.GetPagePaths(page)?.Count ?? 0}");
        Console.WriteLine($"HSegs={hSegs.Count}, VSegs={vSegs.Count}, DashedH={dashed}, Strikes={strikes.Count}");
        var tableH = hSegs.Where(h => h.Right - h.Left >= page.Width * 0.16).ToList();
        var rowYs = Vector2DGridExtractor.ClusterCoords(tableH.Select(h => h.Y).ToList(), 2.2).OrderByDescending(y => y).ToList();
        var tallVs = vSegs.Where(v => v.Top - v.Bottom >= Math.Min(28.0, page.Height * 0.04)).ToList();
        var globalCols = Vector2DGridExtractor.ClusterCoords(tallVs.Select(v => v.X).ToList(), 2.5).OrderBy(x => x).ToList();
        Console.WriteLine($"rowYs ({rowYs.Count}): {string.Join(", ", rowYs.Take(12).Select(y => y.ToString("0.1")))} ... {string.Join(", ", rowYs.TakeLast(4).Select(y => y.ToString("0.1")))}");
        Console.WriteLine($"globalCols ({globalCols.Count}): {string.Join(", ", globalCols.Select(x => x.ToString("0.1")))}");
        var topStrikes = strikes.Where(s => s.CenterY >= 720).Take(20).ToList();
        Console.WriteLine($"Strikes y>=720 ({strikes.Count(s => s.CenterY >= 720)}): {string.Join(" | ", topStrikes.Select(s => $"y={s.CenterY:0.2}(h={s.Height:0.2}) [{s.Left:0.1}..{s.Right:0.1}] {s.ColorHex}"))}");
        var astmLetters = page.Letters.Where(l => l.BoundingBox.Bottom >= 765 && l.BoundingBox.Bottom <= 775 && l.BoundingBox.Left >= 200 && l.BoundingBox.Left <= 230).Take(8).ToList();
        Console.WriteLine($"ASTM letters: {string.Join(" ", astmLetters.Select(l => $"{l.Value}[B={l.BoundingBox.Bottom:0.2},T={l.BoundingBox.Top:0.2},L={l.BoundingBox.Left:0.1},R={l.BoundingBox.Right:0.1}]"))}");
        var struckWordsInTop = words.Where(w => w.IsStruck && w.Top > (rowYs.Count > 8 ? rowYs[8] : 0)).Take(15).ToList();
        Console.WriteLine($"Struck words above row 8 ({struckWordsInTop.Count}): {string.Join(" | ", struckWordsInTop.Select(w => $"{w.Text}@({w.Left:0.1},{w.Bottom:0.2}..{w.Top:0.2})"))}");
        var hdrLetters = page.Letters.Where(l => l.BoundingBox.Bottom >= 777 && l.BoundingBox.Left <= 130).OrderBy(l => l.BoundingBox.Left).Take(18).ToList();
        Console.WriteLine($"Header letters: {string.Join(" | ", hdrLetters.Select(l => $"'{l.Value}'[{l.BoundingBox.Left:0.2}..{l.BoundingBox.Right:0.2},h={l.BoundingBox.Height:0.2}]"))}");
        var designTempVs = vSegs.Where(v => v.X >= 360 && v.X <= 460 && v.Top >= 775).ToList();
        Console.WriteLine($"Header DesignTemp VSegs: {string.Join(", ", designTempVs.Select(v => $"x={v.X:0.1}[{v.Bottom:0.1}..{v.Top:0.1}]"))}");
        var words2 = VisualWordBuilder.BuildVisualWords(page, strikes, globalCols, vSegs.Select(v => (v.X, v.Bottom, v.Top)).ToList(), rowYs);
        Console.WriteLine($"rowYs (6 first): {string.Join(", ", rowYs.Take(6).Select(y => y.ToString("F1")))} | (6 last): {string.Join(", ", rowYs.TakeLast(6).Select(y => y.ToString("F1")))}");
        for (int r = 0; r < Math.Min(4, rowYs.Count - 1); r++)
        {
            double yt = rowYs[r], yb = rowYs[r + 1];
            var rw = words2.Where(w => (w.Bottom + w.Top) / 2.0 <= yt + 1.5 && (w.Bottom + w.Top) / 2.0 >= yb - 1.5).Take(12).ToList();
            Console.WriteLine($"Band {r} [{yb:F1}..{yt:F1}] words={words2.Count(w => (w.Bottom + w.Top) / 2.0 <= yt + 1.5 && (w.Bottom + w.Top) / 2.0 >= yb - 1.5)}: {string.Join(" | ", rw.Select(w => $"{w.Text}({w.Left:F1}..{w.Right:F1},y={w.Bottom:F1}..{w.Top:F1})"))}");
        }
        var row95Letters = page.Letters.Where(l => l.BoundingBox.Bottom >= 755 && l.BoundingBox.Top <= 776 && l.BoundingBox.Left >= 60 && l.BoundingBox.Right <= 260).OrderByDescending(l => l.BoundingBox.Bottom).ThenBy(l => l.BoundingBox.Left).Take(45).ToList();
        Console.WriteLine($"Row94/95 letters(60..260): {string.Join(" ", row95Letters.Select(l => $"'{l.Value}'[{l.BoundingBox.Left:F1}..{l.BoundingBox.Right:F1},B={l.BoundingBox.Bottom:F2},T={l.BoundingBox.Top:F2}]"))}");
        bool ok2d = Vector2DGridExtractor.TryExtract2DTable(page, strikes, out var res2d, out var merges2d, out _, out var diag2d);
        Console.WriteLine($"2D ok={ok2d} rows={res2d.Count} merges={merges2d.Count} diag={diag2d}");
        for (int r = 0; r < Math.Min(10, res2d.Count); r++)
        {
            var row = res2d[r];
            Console.WriteLine($"  2D R{r:D2} cols={row.Count}: {string.Join(" | ", row.Select((c, idx) => $"{idx}:{c}").Where(s => !s.EndsWith(":")).Take(10))}");
        }
        for (int r = Math.Max(0, res2d.Count - 8); r < res2d.Count; r++)
        {
            var row = res2d[r];
            Console.WriteLine($"  2D R{r:D2} cols={row.Count}: {string.Join(" | ", row.Select((c, idx) => $"{idx}:{c}").Where(s => !s.EndsWith(":")).Take(8))}");
        }
    }

    private static async Task CheckEnginesAsync(ExtractionOptions opts)
    {
        var vl = new PaddleVlClient();
        var chandra = new ChandraClient();
        bool vlUp = await vl.IsServerOnlineAsync(opts.PaddleVlServerUrl, CancellationToken.None);
        bool chandraUp = await chandra.IsServerOnlineAsync(opts.ChandraServerUrl, CancellationToken.None);

        Console.WriteLine("PDF_AP Engine Status:");
        Console.WriteLine("  [READY] Local 2D Vector + API-610 + Strike Engine (PdfPig)");
        Console.WriteLine("  [READY] OpenCvSharp4 (HSV/Dark Strike + Cell Cropper + Deskew)");
        Console.WriteLine("  [READY] Split Classic PaddleOCR (PP-OCRv5 rec-only & det+rec)");
        Console.WriteLine($"  [{(PopplerBatchAuditor.IsAvailable ? "READY" : "MISSING")}] Poppler pdftotext batch auditor");
        Console.WriteLine($"  [{(vlUp ? "ONLINE" : "OFFLINE")}] PaddleOCR-VL-1.8 server @ {opts.PaddleVlServerUrl}");
        Console.WriteLine($"  [{(chandraUp ? "ONLINE" : "OFFLINE")}] Chandra VLM server @ {opts.ChandraServerUrl}");
    }

    private static ExtractionOptions ParseOptions(string[] args, out string? outDir, out bool excludeStruck, out bool trace)
    {
        var opts = new ExtractionOptions();
        outDir = null;
        excludeStruck = false;
        trace = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (a.ToLowerInvariant())
            {
                case "--out":
                case "-o":
                    outDir = Next();
                    break;
                case "--profile":
                    opts.Profile = (Next()?.ToLowerInvariant()) switch
                    {
                        "local" => ExtractionProfile.LocalFastOnly,
                        "vl" => ExtractionProfile.PaddleVlOnly,
                        "chandra" => ExtractionProfile.ChandraOnly,
                        _ => ExtractionProfile.SmartBestOf3
                    };
                    break;
                case "--workers":
                    if (int.TryParse(Next(), out int w) && w > 0) opts.MaxDegreeOfParallelism = w;
                    break;
                case "--vl-url":
                    opts.PaddleVlServerUrl = Next() ?? opts.PaddleVlServerUrl;
                    break;
                case "--chandra-url":
                    opts.ChandraServerUrl = Next() ?? opts.ChandraServerUrl;
                    break;
                case "--rules":
                    opts.CorrectionRulesJsonPath = Next();
                    break;
                case "--exclude-struck":
                    excludeStruck = true;
                    break;
                case "--no-poppler":
                    opts.EnablePopplerBatchAudit = false;
                    break;
                case "--trace":
                case "-v":
                    trace = true;
                    break;
            }
        }
        return opts;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            PDF_AP — Unified Best-of-3 Engineering PDF Extractor (Local 2D + Strike + Split PaddleOCR + PaddleVL-1.8 + Chandra)

            Usage:
              dotnet run --project PDF_AP.Cli -- check-engines [--vl-url URL] [--chandra-url URL]
              dotnet run --project PDF_AP.Cli -- demo [--out <dir>]
              dotnet run --project PDF_AP.Cli -- extract <input.pdf> [options]

            Options:
              --out, -o <dir>       Output directory for .xlsx, .csv, .md, and .audit.json
              --profile <mode>      smart (default) | local | vl | chandra
              --workers <n>         Parallel page workers (default: CPU/2)
              --trace, -v           Print detailed step-by-step routing logs per page
              --vl-url <url>        PaddleOCR-VL-1.8 llama-server URL (default: http://127.0.0.1:8118/v1)
              --chandra-url <url>   Chandra chandra_vllm URL (default: http://127.0.0.1:8000/v1)
              --rules <file.json>   Optional CorrectionMemory JSON rules file
              --exclude-struck      Omit ~~struck~~ spans from exported cells
              --no-poppler          Skip batched pdftotext audit
            """);
    }
}
