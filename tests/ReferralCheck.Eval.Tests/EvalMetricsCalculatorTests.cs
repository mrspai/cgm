using ReferralCheck.Eval;
using Xunit;

namespace ReferralCheck.Eval.Tests;

public sealed class EvalMetricsCalculatorTests
{
    [Fact]
    public void Compute_ExactMatchRequiresNonDegradedAndBothStatusAndSourceMatch()
    {
        var case1 = CreateCase("c1", EvalCategory.HappyPath, CheckStatus.Complete,
            (CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.Fhir),
            (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.ReferralText));

        var case2 = CreateCase("c2", EvalCategory.FhirAssisted, CheckStatus.Complete,
            (CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.Fhir),
            (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.Fhir));

        var observations = new[]
        {
            // Exact match
            new EvalCaseObservation(
                case1,
                CreateResponse(CheckStatus.Complete, null,
                    (CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                    (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                    (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.Fhir, "ok"),
                    (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok")),
                LatencyMs: 100.0),
            // Status matches (Satisfied), but EvidenceSource differs (ReferralText instead of Fhir) -> NOT exact match
            new EvalCaseObservation(
                case2,
                CreateResponse(CheckStatus.Complete, null,
                    (CompletenessCriterion.ClinicalQuestion, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                    (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                    (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "from text"),
                    (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.Fhir, "ok")),
                LatencyMs: 200.0)
        };

        var report = EvalMetricsCalculator.Compute(
            "http://localhost:5000",
            DateTimeOffset.Parse("2026-11-30T10:00:00Z"),
            observations);

        Assert.Equal(2, report.Summary.TotalCases);
        Assert.Equal(1, report.Summary.ExactMatchCount);
        Assert.Equal(0.5, report.Summary.ExactMatchRate, precision: 6);
        Assert.True(report.Cases[0].ExactMatch);
        Assert.False(report.Cases[1].ExactMatch);
    }

    [Fact]
    public void Compute_MissingPositivePrecisionRecallAndNotEvaluatedExclusion()
    {
        // Ground truth for ClinicalQuestion across 4 cases:
        // c1: Missing -> predicted Missing (TP)
        // c2: Satisfied -> predicted Missing (FP)
        // c3: Missing -> predicted Satisfied (FN)
        // c4: Satisfied -> predicted Satisfied (TN)
        // c5: Missing -> predicted NotEvaluated in Degraded (excluded from denominator)
        var cases = new[]
        {
            CreateSingleCriterionFocusCase("c1", CriterionStatus.Missing, EvidenceSource.None),
            CreateSingleCriterionFocusCase("c2", CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            CreateSingleCriterionFocusCase("c3", CriterionStatus.Missing, EvidenceSource.None),
            CreateSingleCriterionFocusCase("c4", CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            CreateSingleCriterionFocusCase("c5", CriterionStatus.Missing, EvidenceSource.None)
        };

        var observations = new[]
        {
            ObservationForFocus(cases[0], CheckStatus.Incomplete, null, CriterionStatus.Missing, EvidenceSource.None, 50),
            ObservationForFocus(cases[1], CheckStatus.Incomplete, null, CriterionStatus.Missing, EvidenceSource.None, 60),
            ObservationForFocus(cases[2], CheckStatus.Complete, null, CriterionStatus.Satisfied, EvidenceSource.ReferralText, 70),
            ObservationForFocus(cases[3], CheckStatus.Complete, null, CriterionStatus.Satisfied, EvidenceSource.ReferralText, 80),
            ObservationForFocus(cases[4], CheckStatus.Degraded, "AI completeness response could not be parsed as valid JSON.", CriterionStatus.NotEvaluated, EvidenceSource.None, 90)
        };

        var report = EvalMetricsCalculator.Compute(
            "http://localhost:5000",
            DateTimeOffset.Parse("2026-11-30T10:00:00Z"),
            observations);

        var cq = Assert.Single(report.PerCriterion, c => c.Criterion == CompletenessCriterion.ClinicalQuestion);
        Assert.Equal(4, cq.EvaluatedCount);
        Assert.Equal(1, cq.NotEvaluatedCount);
        Assert.Equal(1, cq.TruePositives);
        Assert.Equal(1, cq.FalsePositives);
        Assert.Equal(1, cq.FalseNegatives);
        Assert.Equal(1, cq.TrueNegatives);
        Assert.Equal(0.5, cq.Precision, precision: 6);
        Assert.Equal(0.5, cq.Recall, precision: 6);

        Assert.Equal(1, report.Summary.DegradedCount);
        Assert.Equal(1, report.Summary.JsonParseFailureCount);
        Assert.Equal(1, report.Summary.NotEvaluatedCriteriaCount);
    }

    [Fact]
    public void Compute_CalculatesP50AndP95Latencies()
    {
        // 20 observations with latencies 10, 20, ..., 200 ms
        // Nearest-rank p50 = ceil(0.50 * 20) = 10th element = 100 ms
        // Nearest-rank p95 = ceil(0.95 * 20) = 19th element = 190 ms
        var observations = Enumerable.Range(1, 20)
            .Select(i =>
            {
                var c = CreateSingleCriterionFocusCase($"c{i}", CriterionStatus.Satisfied, EvidenceSource.ReferralText);
                return ObservationForFocus(
                    c,
                    CheckStatus.Complete,
                    null,
                    CriterionStatus.Satisfied,
                    EvidenceSource.ReferralText,
                    latencyMs: i * 10.0);
            })
            .Reverse() // verify sorting happens inside calculator
            .ToArray();

        var report = EvalMetricsCalculator.Compute(
            "http://localhost:5000",
            DateTimeOffset.Parse("2026-11-30T10:00:00Z"),
            observations);

        Assert.Equal(100.0, report.Summary.P50LatencyMs, precision: 6);
        Assert.Equal(190.0, report.Summary.P95LatencyMs, precision: 6);
        Assert.Equal(105.0, report.Summary.MeanLatencyMs, precision: 6);
    }

    private static EvalCase CreateSingleCriterionFocusCase(
        string caseId,
        CriterionStatus clinicalQuestionStatus,
        EvidenceSource clinicalQuestionSource) =>
        CreateCase(
            caseId,
            EvalCategory.ClearOmissions,
            clinicalQuestionStatus == CriterionStatus.Missing ? CheckStatus.Incomplete : CheckStatus.Complete,
            (CompletenessCriterion.ClinicalQuestion, clinicalQuestionStatus, clinicalQuestionSource),
            (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.ReferralText),
            (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.ReferralText));

    private static EvalCaseObservation ObservationForFocus(
        EvalCase evalCase,
        CheckStatus status,
        string? degradedReason,
        CriterionStatus cqStatus,
        EvidenceSource cqSource,
        double latencyMs) =>
        new(
            evalCase,
            CreateResponse(
                status,
                degradedReason,
                (CompletenessCriterion.ClinicalQuestion, cqStatus, cqSource, "reason"),
                (CompletenessCriterion.SymptomHistory, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                (CompletenessCriterion.CurrentMedications, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok"),
                (CompletenessCriterion.RelevantDiagnostics, CriterionStatus.Satisfied, EvidenceSource.ReferralText, "ok")),
            latencyMs);

    private static EvalCase CreateCase(
        string caseId,
        EvalCategory category,
        CheckStatus expectedStatus,
        params (CompletenessCriterion Criterion, CriterionStatus Status, EvidenceSource Source)[] criteria) =>
        new(
            caseId,
            category,
            "pat-empty",
            "Synthetic referral draft.",
            expectedStatus,
            criteria.Select(c => new ExpectedCriterion(c.Criterion, c.Status, c.Source)).ToArray());

    private static CheckReferralResponse CreateResponse(
        CheckStatus status,
        string? degradedReason,
        params (CompletenessCriterion Criterion, CriterionStatus Status, EvidenceSource Source, string Reason)[] criteria) =>
        new(
            "corr-1",
            status,
            degradedReason,
            criteria.Count(c => c.Status == CriterionStatus.Missing),
            criteria.Select(c => new CriterionResult(c.Criterion, c.Status, c.Source, c.Reason)).ToArray());
}
