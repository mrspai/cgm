using System.Globalization;
using System.Text.Json;
using ReferralCheck.Eval;
using Xunit;

namespace ReferralCheck.Eval.Tests;

public sealed class EvalReportFormatterTests
{
    [Fact]
    public void FormatMarkdown_UnderCommaDecimalCulture_UsesInvariantCultureAndIncludesAllRequiredTables()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");

            var report = BuildSampleReportWithOneFailure();
            var markdown = EvalReportFormatter.FormatMarkdown(report);

            Assert.Contains("## Summary Metrics", markdown);
            Assert.Contains("## Per-Criterion Precision & Recall (Positive = Missing)", markdown);
            Assert.Contains("## Detailed Failure Breakdown", markdown);

            // InvariantCulture dot decimals (not Swedish comma decimals)
            Assert.Contains("50.0%", markdown);
            Assert.Contains("123.4", markdown);
            Assert.Contains("234.5", markdown);
            Assert.DoesNotContain("123,4", markdown);
            Assert.DoesNotContain("234,5", markdown);
            Assert.DoesNotContain("50,0%", markdown);

            // Failure breakdown includes the failing case and omits the passing case
            Assert.Contains("case-fail", markdown);
            Assert.Contains("AI completeness response could not be parsed as valid JSON.", markdown);
            Assert.DoesNotContain("### case-pass", markdown);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void FormatMarkdown_WhenAllCasesMatch_StatesNoFailures()
    {
        var report = new EvalReport(
            DateTimeOffset.Parse("2026-11-30T10:00:00Z", CultureInfo.InvariantCulture),
            "http://localhost:5000",
            new EvalSummary(1, 1, 1.0, 0, 0, 0, 42.0, 42.0, 42.0),
            [new CategorySummary(EvalCategory.HappyPath, 1, 1)],
            [
                new PerCriterionMetrics(CompletenessCriterion.ClinicalQuestion, 1, 0, 0, 0, 0, 1, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.SymptomHistory, 1, 0, 0, 0, 0, 1, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.CurrentMedications, 1, 0, 0, 0, 0, 1, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.RelevantDiagnostics, 1, 0, 0, 0, 0, 1, 0d, 0d)
            ],
            [
                new EvalCaseReport(
                    "case-pass",
                    EvalCategory.HappyPath,
                    "pat-empty",
                    ExactMatch: true,
                    LatencyMs: 42.0,
                    CheckStatus.Complete,
                    CheckStatus.Complete,
                    DegradedReason: null,
                    TransportError: null,
                    [
                        new CriterionComparison(CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok", true)
                    ])
            ]);

        var markdown = EvalReportFormatter.FormatMarkdown(report);

        Assert.Contains("No failures", markdown);
    }

    [Fact]
    public void FormatJson_SerializesStringEnumsAndMetrics()
    {
        var report = BuildSampleReportWithOneFailure();

        var json = EvalReportFormatter.FormatJson(report);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("http://localhost:5000", root.GetProperty("baseUrl").GetString());
        Assert.Equal(2, root.GetProperty("summary").GetProperty("totalCases").GetInt32());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("degradedCount").GetInt32());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("jsonParseFailureCount").GetInt32());

        var firstCriterion = root.GetProperty("perCriterion")[0];
        Assert.Equal("ClinicalQuestion", firstCriterion.GetProperty("criterion").GetString());

        var secondCase = root.GetProperty("cases")[1];
        Assert.Equal("case-fail", secondCase.GetProperty("caseId").GetString());
        Assert.Equal("Degraded", secondCase.GetProperty("actualStatus").GetString());
    }

    private static EvalReport BuildSampleReportWithOneFailure() =>
        new(
            DateTimeOffset.Parse("2026-11-30T10:00:00Z", CultureInfo.InvariantCulture),
            "http://localhost:5000",
            new EvalSummary(
                TotalCases: 2,
                ExactMatchCount: 1,
                ExactMatchRate: 0.5,
                DegradedCount: 1,
                JsonParseFailureCount: 1,
                NotEvaluatedCriteriaCount: 3,
                P50LatencyMs: 123.4,
                P95LatencyMs: 234.5,
                MeanLatencyMs: 178.95),
            [
                new CategorySummary(EvalCategory.HappyPath, 1, 1),
                new CategorySummary(EvalCategory.ClearOmissions, 1, 0)
            ],
            [
                new PerCriterionMetrics(CompletenessCriterion.ClinicalQuestion, 1, 1, 0, 0, 0, 1, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.SymptomHistory, 1, 1, 0, 0, 0, 1, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.CurrentMedications, 2, 0, 0, 0, 0, 2, 0d, 0d),
                new PerCriterionMetrics(CompletenessCriterion.RelevantDiagnostics, 1, 1, 0, 0, 0, 1, 0d, 0d)
            ],
            [
                new EvalCaseReport(
                    "case-pass",
                    EvalCategory.HappyPath,
                    "pat-empty",
                    ExactMatch: true,
                    LatencyMs: 123.4,
                    CheckStatus.Complete,
                    CheckStatus.Complete,
                    DegradedReason: null,
                    TransportError: null,
                    [
                        new CriterionComparison(CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok", true),
                        new CriterionComparison(CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok", true),
                        new CriterionComparison(CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok", true),
                        new CriterionComparison(CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok", true)
                    ]),
                new EvalCaseReport(
                    "case-fail",
                    EvalCategory.ClearOmissions,
                    "pat-active-meds-only",
                    ExactMatch: false,
                    LatencyMs: 234.5,
                    CheckStatus.Incomplete,
                    CheckStatus.Degraded,
                    DegradedReason: "AI completeness response could not be parsed as valid JSON.",
                    TransportError: null,
                    [
                        new CriterionComparison(CompletenessCriterion.ClinicalQuestion, CriterionStatus.Missing, EvidenceSource.None, CriterionStatus.NotEvaluated, EvidenceSource.None, "Invalid JSON", false),
                        new CriterionComparison(CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText, CriterionStatus.NotEvaluated, EvidenceSource.None, "Invalid JSON", false),
                        new CriterionComparison(CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.Fhir, CriterionStatus.Satisfied, EvidenceSource.Fhir, "Active meds in FHIR", true),
                        new CriterionComparison(CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Missing, EvidenceSource.None, CriterionStatus.NotEvaluated, EvidenceSource.None, "Invalid JSON", false)
                    ])
            ]);
}
