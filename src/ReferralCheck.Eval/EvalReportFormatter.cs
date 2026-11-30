using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReferralCheck.Eval;

/// <summary>
/// Formats <see cref="EvalReport"/> results into human-readable Markdown and machine-readable JSON.
/// </summary>
public static class EvalReportFormatter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Formats the evaluation report as GitHub-flavored Markdown using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    public static string FormatMarkdown(EvalReport report)
    {
        var ic = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();

        sb.AppendLine("# Referral Completeness Evaluation Report");
        sb.AppendLine();
        sb.AppendLine(string.Create(ic, $"- **Generated (UTC):** {report.GeneratedAtUtc:O}"));
        sb.AppendLine(string.Create(ic, $"- **Target Base URL:** `{report.BaseUrl}`"));
        sb.AppendLine();

        AppendSummarySection(sb, report.Summary, report.Categories, ic);
        AppendPerCriterionSection(sb, report.PerCriterion, ic);
        AppendFailureBreakdownSection(sb, report.Cases, ic);

        return sb.ToString();
    }

    /// <summary>
    /// Formats the evaluation report as indented JSON with string enum values.
    /// </summary>
    public static string FormatJson(EvalReport report) =>
        JsonSerializer.Serialize(report, JsonOptions);

    private static void AppendSummarySection(
        StringBuilder sb,
        EvalSummary summary,
        IReadOnlyList<CategorySummary> categories,
        CultureInfo ic)
    {
        sb.AppendLine("## Summary Metrics");
        sb.AppendLine();
        sb.AppendLine("| Metric | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine(string.Create(ic, $"| Total Cases | {summary.TotalCases} |"));
        sb.AppendLine(string.Create(ic, $"| Exact Matches | {summary.ExactMatchCount}/{summary.TotalCases} ({summary.ExactMatchRate * 100.0:F1}%) |"));
        sb.AppendLine(string.Create(ic, $"| Degraded Responses | {summary.DegradedCount} |"));
        sb.AppendLine(string.Create(ic, $"| JSON Parse Failures | {summary.JsonParseFailureCount} |"));
        sb.AppendLine(string.Create(ic, $"| NotEvaluated Criteria | {summary.NotEvaluatedCriteriaCount} |"));
        sb.AppendLine(string.Create(ic, $"| Latency p50 (ms) | {summary.P50LatencyMs:F1} |"));
        sb.AppendLine(string.Create(ic, $"| Latency p95 (ms) | {summary.P95LatencyMs:F1} |"));
        sb.AppendLine(string.Create(ic, $"| Latency Mean (ms) | {summary.MeanLatencyMs:F1} |"));
        sb.AppendLine();

        if (categories.Count == 0)
        {
            return;
        }

        sb.AppendLine("### By Category");
        sb.AppendLine();
        sb.AppendLine("| Category | Exact Matches | Total |");
        sb.AppendLine("|---|---|---|");
        foreach (var cat in categories)
        {
            sb.AppendLine(string.Create(ic, $"| {cat.Category} | {cat.ExactMatchCount} | {cat.TotalCases} |"));
        }

        sb.AppendLine();
    }

    private static void AppendPerCriterionSection(
        StringBuilder sb,
        IReadOnlyList<PerCriterionMetrics> perCriterion,
        CultureInfo ic)
    {
        sb.AppendLine("## Per-Criterion Precision & Recall (Positive = Missing)");
        sb.AppendLine();
        sb.AppendLine("| Criterion | Evaluated | NotEvaluated | TP | FP | FN | TN | Precision | Recall |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");

        foreach (var c in perCriterion)
        {
            sb.AppendLine(string.Create(
                ic,
                $"| {c.Criterion} | {c.EvaluatedCount} | {c.NotEvaluatedCount} | {c.TruePositives} | {c.FalsePositives} | {c.FalseNegatives} | {c.TrueNegatives} | {c.Precision * 100.0:F1}% | {c.Recall * 100.0:F1}% |"));
        }

        sb.AppendLine();
    }

    private static void AppendFailureBreakdownSection(
        StringBuilder sb,
        IReadOnlyList<EvalCaseReport> cases,
        CultureInfo ic)
    {
        sb.AppendLine("## Detailed Failure Breakdown");
        sb.AppendLine();

        var failures = cases.Where(c => !c.ExactMatch).ToArray();
        if (failures.Length == 0)
        {
            sb.AppendLine("No failures — all cases matched ground truth.");
            return;
        }

        foreach (var failure in failures)
        {
            sb.AppendLine(string.Create(ic, $"### {failure.CaseId} ({failure.Category}, `{failure.PatientId}`)"));
            sb.AppendLine();
            sb.AppendLine(string.Create(ic, $"- **Status:** expected `{failure.ExpectedStatus}`, actual `{failure.ActualStatus}` ({failure.LatencyMs:F1} ms)"));
            if (!string.IsNullOrWhiteSpace(failure.DegradedReason))
            {
                sb.AppendLine($"- **DegradedReason:** {failure.DegradedReason}");
            }

            if (!string.IsNullOrWhiteSpace(failure.TransportError))
            {
                sb.AppendLine($"- **TransportError:** {failure.TransportError}");
            }

            sb.AppendLine();
            sb.AppendLine("| Criterion | Expected | Actual | Match | Actual Reason |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var comp in failure.CriteriaComparisons)
            {
                var matchText = comp.Matches ? "Yes" : "No";
                var sanitizedReason = comp.ActualReason.Replace("|", "\\|", StringComparison.Ordinal);
                sb.AppendLine($"| {comp.Criterion} | `{comp.ExpectedStatus}` (`{comp.ExpectedSource}`) | `{comp.ActualStatus}` (`{comp.ActualSource}`) | {matchText} | {sanitizedReason} |");
            }

            sb.AppendLine();
        }
    }
}
