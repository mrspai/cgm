namespace ReferralCheck.Eval;

/// <summary>
/// Overall outcome of a referral completeness check.
/// </summary>
public enum CheckStatus
{
    Complete,
    Incomplete,
    Degraded
}

/// <summary>
/// Required administrative items evaluated on every cardiology referral draft.
/// </summary>
public enum CompletenessCriterion
{
    ClinicalQuestion,
    SymptomHistory,
    CurrentMedications,
    RelevantDiagnostics
}

/// <summary>
/// Evaluation outcome for a single completeness criterion.
/// </summary>
public enum CriterionStatus
{
    Satisfied,
    Missing,
    NotEvaluated
}

/// <summary>
/// Source of evidence that satisfied a completeness criterion.
/// </summary>
public enum EvidenceSource
{
    Fhir,
    ReferralText,
    None
}

/// <summary>
/// Evaluation dataset category for grouping the 20 synthetic cases.
/// </summary>
public enum EvalCategory
{
    HappyPath,
    ClearOmissions,
    FhirAssisted,
    Adversarial
}

/// <summary>
/// Request payload sent to <c>POST /api/referrals/check</c>.
/// </summary>
public sealed record CheckReferralRequest(
    string PatientId,
    string ReferralText,
    string? CorrelationId = null);

/// <summary>
/// Outcome for a single completeness criterion returned by the API.
/// </summary>
public sealed record CriterionResult(
    CompletenessCriterion Criterion,
    CriterionStatus Status,
    EvidenceSource Source,
    string Reason);

/// <summary>
/// Response payload returned by <c>POST /api/referrals/check</c>.
/// </summary>
public sealed record CheckReferralResponse(
    string CorrelationId,
    CheckStatus Status,
    string? DegradedReason,
    int MissingCount,
    IReadOnlyList<CriterionResult> Criteria);

/// <summary>
/// Ground-truth expectation for a single criterion in an evaluation case.
/// </summary>
public sealed record ExpectedCriterion(
    CompletenessCriterion Criterion,
    CriterionStatus Status,
    EvidenceSource Source);

/// <summary>
/// A synthetic cardiology referral draft paired with expected completeness outcomes.
/// </summary>
public sealed record EvalCase(
    string CaseId,
    EvalCategory Category,
    string PatientId,
    string ReferralText,
    CheckStatus ExpectedStatus,
    IReadOnlyList<ExpectedCriterion> ExpectedCriteria);

/// <summary>
/// Raw execution result captured for a single evaluation case.
/// </summary>
public sealed record EvalCaseObservation(
    EvalCase Case,
    CheckReferralResponse? Response,
    double LatencyMs,
    string? TransportError = null);

/// <summary>
/// Per-criterion classification metrics with Positive = <see cref="CriterionStatus.Missing"/>.
/// </summary>
public sealed record PerCriterionMetrics(
    CompletenessCriterion Criterion,
    int EvaluatedCount,
    int NotEvaluatedCount,
    int TruePositives,
    int FalsePositives,
    int FalseNegatives,
    int TrueNegatives,
    double Precision,
    double Recall);

/// <summary>
/// Per-category exact-match count summary.
/// </summary>
public sealed record CategorySummary(
    EvalCategory Category,
    int TotalCases,
    int ExactMatchCount);

/// <summary>
/// Aggregate evaluation metrics across all executed cases.
/// </summary>
public sealed record EvalSummary(
    int TotalCases,
    int ExactMatchCount,
    double ExactMatchRate,
    int DegradedCount,
    int JsonParseFailureCount,
    int NotEvaluatedCriteriaCount,
    double P50LatencyMs,
    double P95LatencyMs,
    double MeanLatencyMs);

/// <summary>
/// Per-criterion ground-truth vs. observed comparison for a single case.
/// </summary>
public sealed record CriterionComparison(
    CompletenessCriterion Criterion,
    CriterionStatus ExpectedStatus,
    EvidenceSource ExpectedSource,
    CriterionStatus ActualStatus,
    EvidenceSource ActualSource,
    string ActualReason,
    bool Matches);

/// <summary>
/// Scored evaluation result for a single case.
/// </summary>
public sealed record EvalCaseReport(
    string CaseId,
    EvalCategory Category,
    string PatientId,
    bool ExactMatch,
    double LatencyMs,
    CheckStatus ExpectedStatus,
    CheckStatus ActualStatus,
    string? DegradedReason,
    string? TransportError,
    IReadOnlyList<CriterionComparison> CriteriaComparisons);

/// <summary>
/// Complete evaluation report containing summary metrics, per-criterion tables, and per-case outcomes.
/// </summary>
public sealed record EvalReport(
    DateTimeOffset GeneratedAtUtc,
    string BaseUrl,
    EvalSummary Summary,
    IReadOnlyList<CategorySummary> Categories,
    IReadOnlyList<PerCriterionMetrics> PerCriterion,
    IReadOnlyList<EvalCaseReport> Cases);
