using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using PDF_AP.Core.Chandra;
using PDF_AP.Core.Local;
using PDF_AP.Core.Models;
using PDF_AP.Core.Paddle;
using PDF_AP.Core.Pipeline;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 157_286_400; // 150 MB
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 157_286_400;
});

builder.Services.AddSingleton<UnifiedPdfExtractor>();
builder.Services.AddSingleton<PaddleVlClient>();
builder.Services.AddSingleton<ChandraClient>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var jobs = new ConcurrentDictionary<string, JobState>(StringComparer.OrdinalIgnoreCase);
var jsonOpts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

// Preload any existing .audit.json results from PDF_AP/output so the browser shows results immediately
var outputRoot = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "output"));
if (Directory.Exists(outputRoot))
{
    foreach (var auditFile in Directory.GetFiles(outputRoot, "*.audit.json", SearchOption.AllDirectories))
    {
        try
        {
            var doc = JsonSerializer.Deserialize<DocumentExtractionResult>(File.ReadAllText(auditFile), jsonOpts);
            if (doc != null)
            {
                string id = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(auditFile));
                jobs[id] = new JobState(id, Path.GetFileName(doc.FilePath), doc, new List<string> { $"Preloaded from {auditFile}" });
            }
        }
        catch { }
    }
}

app.MapGet("/api/engines", async (PaddleVlClient vl, ChandraClient chandra, CancellationToken ct) =>
{
    var opts = new ExtractionOptions();
    bool vlOnline = await vl.TryEnsureLocalServerStartedAsync(opts.PaddleVlServerUrl, opts.PaddleVlModelAlias, ct);
    var (chandraOnline, chandraUrl, chandraModel) = await chandra.ResolveEndpointAsync(opts.ChandraServerUrl, opts.ChandraModelName, ct);

    return Results.Ok(new
    {
        local2D = true,
        openCv = true,
        paddleSplit = true,
        poppler = PopplerBatchAuditor.IsAvailable,
        paddleVl = vlOnline,
        paddleVlUrl = opts.PaddleVlServerUrl,
        chandra = chandraOnline,
        chandraUrl,
        chandraModel
    });
});

app.MapGet("/api/jobs", () =>
{
    var list = jobs.Values
        .OrderByDescending(j => j.CreatedUtc)
        .Select(j => new
        {
            j.Id,
            j.FileName,
            j.Result.TotalPages,
            j.Result.TotalElapsedMs,
            j.Result.AverageWordConservationPercent,
            j.Result.ProfileUsed,
            j.Result.RouteCounts
        });
    return Results.Ok(list);
});

app.MapGet("/api/jobs/{id}", (string id) =>
{
    if (!jobs.TryGetValue(id, out var job)) return Results.NotFound();
    return Results.Ok(new
    {
        job.Id,
        job.FileName,
        job.Result,
        markdown = OutputExporter.BuildMarkdown(job.Result),
        trace = job.Trace
    });
});

app.MapPost("/api/extract", async (
    HttpRequest req,
    UnifiedPdfExtractor extractor,
    CancellationToken ct) =>
{
    if (!req.HasFormContentType) return Results.BadRequest("Expected multipart/form-data.");
    var form = await req.ReadFormAsync(ct);
    var file = form.Files.GetFile("file");
    if (file == null || file.Length == 0) return Results.BadRequest("Missing PDF file.");

    var profileStr = form["profile"].ToString().ToLowerInvariant();
    var profile = profileStr switch
    {
        "local" => ExtractionProfile.LocalFastOnly,
        "vl" => ExtractionProfile.PaddleVlOnly,
        "chandra" => ExtractionProfile.ChandraOnly,
        _ => ExtractionProfile.SmartBestOf3
    };
    int workers = int.TryParse(form["workers"], out int w) && w > 0 ? w : Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    string tempDir = Path.Combine(Path.GetTempPath(), $"PDF_AP_Web_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    string pdfPath = Path.Combine(tempDir, Path.GetFileName(file.FileName));

    try
    {
        await using (var fs = File.Create(pdfPath))
        {
            await file.CopyToAsync(fs, ct);
        }

        var trace = new List<string>();
        var traceLock = new object();
        var opts = new ExtractionOptions { Profile = profile, MaxDegreeOfParallelism = workers };
        var res = await extractor.ExtractDocumentAsync(pdfPath, opts, null, ct, msg =>
        {
            lock (traceLock) trace.Add(msg);
        });

        string id = $"{Path.GetFileNameWithoutExtension(file.FileName)}_{DateTime.Now:HHmmss}";
        jobs[id] = new JobState(id, file.FileName, res, trace);

        return Results.Ok(new { id });
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }
});

app.MapGet("/api/jobs/{id}/download/{format}", (string id, string format, bool excludeStruck = false) =>
{
    if (!jobs.TryGetValue(id, out var job)) return Results.NotFound();
    string baseName = Path.GetFileNameWithoutExtension(job.FileName);

    return format.ToLowerInvariant() switch
    {
        "xlsx" => Results.File(
            OutputExporter.BuildExcelBytes(job.Result, excludeStruck),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{baseName}.xlsx"),
        "csv" => Results.File(
            OutputExporter.BuildCsvBytes(job.Result, excludeStruck),
            "text/csv; charset=utf-8",
            $"{baseName}.csv"),
        "md" => Results.File(
            Encoding.UTF8.GetBytes(OutputExporter.BuildMarkdown(job.Result, excludeStruck)),
            "text/markdown; charset=utf-8",
            $"{baseName}.md"),
        "json" => Results.File(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(job.Result, new JsonSerializerOptions { WriteIndented = true })),
            "application/json",
            $"{baseName}.audit.json"),
        _ => Results.BadRequest("Unsupported format")
    };
});

var listenUrl = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:5055";
app.Urls.Clear();
foreach (var u in listenUrl.Split(';', StringSplitOptions.RemoveEmptyEntries))
    app.Urls.Add(u);

app.Run();

sealed record JobState(string Id, string FileName, DocumentExtractionResult Result, List<string> Trace)
{
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
}
