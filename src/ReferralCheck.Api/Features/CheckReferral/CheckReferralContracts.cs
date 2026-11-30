using ServiceDefaults;

namespace ReferralCheck.Api.Features.CheckReferral;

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
/// Request payload for checking a cardiology referral draft.
/// </summary>
public sealed record CheckReferralRequest(
    [property: PdlPatientId] string? PatientId,
    [property: PdlClinicalText] string? ReferralText,
    string? CorrelationId = null);

/// <summary>
/// Outcome for a single completeness criterion.
/// </summary>
public sealed record CriterionResult(
    CompletenessCriterion Criterion,
    CriterionStatus Status,
    EvidenceSource Source,
    string Reason);

/// <summary>
/// Structured completeness check result returned to the caller.
/// </summary>
public sealed record CheckReferralResponse(
    string CorrelationId,
    CheckStatus Status,
    string? DegradedReason,
    int MissingCount,
    IReadOnlyList<CriterionResult> Criteria);
