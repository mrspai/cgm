using System.Globalization;
using ReferralCheck.Eval;

var configPath = ResolveConfigPath();
var configContent = configPath is not null ? await File.ReadAllTextAsync(configPath) : null;
var options = EvalOptions.Resolve(args, Environment.GetEnvironmentVariable, configContent);

using var httpClient = new HttpClient
{
    BaseAddress = new Uri(options.BaseUrl),
    Timeout = TimeSpan.FromSeconds(60)
};

Console.WriteLine($"Running {EvalDataset.All.Count} evaluation cases against {options.BaseUrl}...");

var report = await EvalRunner.RunAsync(
    httpClient,
    options.BaseUrl,
    EvalDataset.All,
    TimeProvider.System,
    CancellationToken.None);

Directory.CreateDirectory(options.OutputDir);
var markdownPath = Path.Combine(options.OutputDir, "eval-report.md");
var jsonPath = Path.Combine(options.OutputDir, "eval-report.json");

await File.WriteAllTextAsync(markdownPath, EvalReportFormatter.FormatMarkdown(report));
await File.WriteAllTextAsync(jsonPath, EvalReportFormatter.FormatJson(report));

var ic = CultureInfo.InvariantCulture;
Console.WriteLine(string.Create(
    ic,
    $"Done: {report.Summary.ExactMatchCount}/{report.Summary.TotalCases} exact matches ({report.Summary.ExactMatchRate * 100.0:F1}%), Degraded={report.Summary.DegradedCount}, JsonParseFailures={report.Summary.JsonParseFailureCount}, p50={report.Summary.P50LatencyMs:F1}ms, p95={report.Summary.P95LatencyMs:F1}ms"));
Console.WriteLine($"Markdown report: {Path.GetFullPath(markdownPath)}");
Console.WriteLine($"JSON report:     {Path.GetFullPath(jsonPath)}");

static string? ResolveConfigPath()
{
    var localConfig = Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json");
    if (File.Exists(localConfig))
    {
        return localConfig;
    }

    var baseDirConfig = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    return File.Exists(baseDirConfig) ? baseDirConfig : null;
}
