namespace ReferralCheck.Eval;

/// <summary>
/// Computes evaluation summary metrics, <c>Missing</c>-positive precision/recall,
/// exact-match counts, and latency percentiles from observed case executions.
/// </summary>
public static class EvalMetricsCalculator
{
    private static readonly CompletenessCriterion[] OrderedCriteria =
    [
        CompletenessCriterion.ClinicalQuestion,
        CompletenessCriterion.SymptomHistory,
        CompletenessCriterion.CurrentMedications,
        CompletenessCriterion.RelevantDiagnostics
    ];

    private static readonly EvalCategory[] OrderedCategories =
    [
        EvalCategory.HappyPath,
        EvalCategory.ClearOmissions,
        EvalCategory.FhirAssisted,
        EvalCategory.Adversarial
    ];

    /// <summary>
    /// Scores all observed cases and builds an <see cref="EvalReport"/>.
    /// </summary>
    public static EvalReport Compute(
        string baseUrl,
        DateTimeOffset generatedAtUtc,
        IReadOnlyList<EvalCaseObservation> observations)
    {
        var caseReports = observations.Select(ScoreCase).ToArray();
        var perCriterion = OrderedCriteria
            .Select(c => ComputeCriterionMetrics(c, caseReports))
            .ToArray();

        var categories = OrderedCategories
            .Select(cat =>
            {
                var matchingCases = caseReports.Where(c => c.Category == cat).ToArray();
                return new CategorySummary(
                    cat,
                    matchingCases.Length,
                    matchingCases.Count(c => c.ExactMatch));
            })
            .Where(cs => cs.TotalCases > 0)
            .ToArray();

        var degradedCount = observations.Count(o => o.Response is null || o.Response.Status == CheckStatus.Degraded);
        var jsonParseFailureCount = observations.Count(o =>
            o.Response is { Status: CheckStatus.Degraded, DegradedReason: not null }
            && o.Response.DegradedReason.Contains("JSON", StringComparison.OrdinalIgnoreCase));

        var notEvaluatedCriteriaCount = perCriterion.Sum(c => c.NotEvaluatedCount);
        var exactMatchCount = caseReports.Count(c => c.ExactMatch);
        var exactMatchRate = caseReports.Length > 0
            ? (double)exactMatchCount / caseReports.Length
            : 0d;

        var latencies = observations
            .Select(o => o.LatencyMs)
            .Order()
            .ToArray();

        var summary = new EvalSummary(
            TotalCases: caseReports.Length,
            ExactMatchCount: exactMatchCount,
            ExactMatchRate: exactMatchRate,
            DegradedCount: degradedCount,
            JsonParseFailureCount: jsonParseFailureCount,
            NotEvaluatedCriteriaCount: notEvaluatedCriteriaCount,
            P50LatencyMs: Percentile(latencies, 50),
            P95LatencyMs: Percentile(latencies, 95),
            MeanLatencyMs: latencies.Length > 0 ? latencies.Average() : 0d);

        return new EvalReport(
            generatedAtUtc,
            baseUrl,
            summary,
            categories,
            perCriterion,
            caseReports);
    }

    private static EvalCaseReport ScoreCase(EvalCaseObservation observation)
    {
        var actualByCriterion = observation.Response?.Criteria?
            .GroupBy(c => c.Criterion)
            .ToDictionary(g => g.Key, g => g.First())
            ?? new Dictionary<CompletenessCriterion, CriterionResult>();

        var comparisons = new List<CriterionComparison>(observation.Case.ExpectedCriteria.Count);
        foreach (var expected in observation.Case.ExpectedCriteria)
        {
            if (actualByCriterion.TryGetValue(expected.Criterion, out var actual))
            {
                var matches = actual.Status == expected.Status && actual.Source == expected.Source;
                comparisons.Add(new CriterionComparison(
                    expected.Criterion,
                    expected.Status,
                    expected.Source,
                    actual.Status,
                    actual.Source,
                    actual.Reason,
                    matches));
            }
            else
            {
                comparisons.Add(new CriterionComparison(
                    expected.Criterion,
                    expected.Status,
                    expected.Source,
                    CriterionStatus.NotEvaluated,
                    EvidenceSource.None,
                    observation.TransportError ?? "Criterion missing from API response.",
                    Matches: false));
            }
        }

        var actualStatus = observation.Response?.Status ?? CheckStatus.Degraded;
        var exactMatch = observation.Response is not null
            && actualStatus != CheckStatus.Degraded
            && actualStatus == observation.Case.ExpectedStatus
            && comparisons.All(c => c.Matches);

        return new EvalCaseReport(
            observation.Case.CaseId,
            observation.Case.Category,
            observation.Case.PatientId,
            exactMatch,
            observation.LatencyMs,
            observation.Case.ExpectedStatus,
            actualStatus,
            observation.Response?.DegradedReason,
            observation.TransportError,
            comparisons);
    }

    private static PerCriterionMetrics ComputeCriterionMetrics(
        CompletenessCriterion criterion,
        IReadOnlyList<EvalCaseReport> caseReports)
    {
        int tp = 0, fp = 0, fn = 0, tn = 0, notEvaluated = 0;

        foreach (var report in caseReports)
        {
            var comparison = report.CriteriaComparisons.FirstOrDefault(c => c.Criterion == criterion);
            if (comparison is null || comparison.ActualStatus == CriterionStatus.NotEvaluated)
            {
                notEvaluated++;
                continue;
            }

            var expectedMissing = comparison.ExpectedStatus == CriterionStatus.Missing;
            var actualMissing = comparison.ActualStatus == CriterionStatus.Missing;

            switch (expectedMissing, actualMissing)
            {
                case (true, true):
                    tp++;
                    break;
                case (false, true):
                    fp++;
                    break;
                case (true, false):
                    fn++;
                    break;
                case (false, false):
                    tn++;
                    break;
            }
        }

        var precision = (tp + fp) > 0 ? (double)tp / (tp + fp) : 0d;
        var recall = (tp + fn) > 0 ? (double)tp / (tp + fn) : 0d;

        return new PerCriterionMetrics(
            criterion,
            EvaluatedCount: tp + fp + fn + tn,
            NotEvaluatedCount: notEvaluated,
            TruePositives: tp,
            FalsePositives: fp,
            FalseNegatives: fn,
            TrueNegatives: tn,
            Precision: precision,
            Recall: recall);
    }

    private static double Percentile(double[] sortedValues, int percentile)
    {
        if (sortedValues.Length == 0)
        {
            return 0d;
        }

        var rank = (int)Math.Ceiling(percentile / 100.0 * sortedValues.Length);
        var index = Math.Clamp(rank - 1, 0, sortedValues.Length - 1);
        return sortedValues[index];
    }
}
