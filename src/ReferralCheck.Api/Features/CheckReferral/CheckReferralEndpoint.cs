using System.Diagnostics;
using FastEndpoints;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Evaluates administrative completeness of a cardiology referral draft via Stage 1 FHIR and Stage 2 LLM.
/// </summary>
public sealed class CheckReferralEndpoint(
    FhirCompletenessEvaluator fhirEvaluator,
    LlmCompletenessEvaluator llmEvaluator,
    ReferralCheckTelemetry telemetry)
    : Endpoint<CheckReferralRequest, CheckReferralResponse>
{
    private static readonly CompletenessCriterion[] OrderedCriteria =
    [
        CompletenessCriterion.ClinicalQuestion,
        CompletenessCriterion.SymptomHistory,
        CompletenessCriterion.CurrentMedications,
        CompletenessCriterion.RelevantDiagnostics
    ];

    public override void Configure()
    {
        Post("/api/referrals/check");
        AllowAnonymous();
        Validator<CheckReferralValidator>();
        Summary(s =>
        {
            s.Summary = "Check administrative completeness of a cardiology referral draft.";
            s.Description = "Validates required cardiology referral criteria against structured FHIR data and referral draft text.";
        });
    }

    public override async Task HandleAsync(CheckReferralRequest req, CancellationToken ct)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        using var activity = telemetry.StartCheckActivity();

        var correlationId = string.IsNullOrWhiteSpace(req.CorrelationId)
            ? Guid.NewGuid().ToString("D")
            : req.CorrelationId;

        var fhirResult = await fhirEvaluator.EvaluateAsync(req.PatientId!, ct);

        var remainingCriteria = OrderedCriteria
            .Where(c => !fhirResult.SatisfiedCriteria.ContainsKey(c))
            .ToArray();

        var llmResult = await llmEvaluator.EvaluateAsync(req.ReferralText!, remainingCriteria, ct);

        var criteria = OrderedCriteria
            .Select(c => fhirResult.SatisfiedCriteria.TryGetValue(c, out var fhir) ? fhir : llmResult.Criteria[c])
            .ToArray();

        var missingCount = criteria.Count(c => c.Status == CriterionStatus.Missing);
        var isDegraded = fhirResult.IsDegraded || llmResult.IsDegraded;
        var status = isDegraded
            ? CheckStatus.Degraded
            : missingCount == 0
                ? CheckStatus.Complete
                : CheckStatus.Incomplete;

        var response = new CheckReferralResponse(
            correlationId,
            status,
            DegradedReason: CombineDegradedReasons(fhirResult.DegradedReason, llmResult.DegradedReason),
            MissingCount: missingCount,
            Criteria: criteria);

        var totalLatencyMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
        telemetry.RecordCheck(
            activity,
            response,
            fhirResult.IsDegraded,
            llmInvoked: remainingCriteria.Length > 0,
            llmResult,
            totalLatencyMs);

        await Send.OkAsync(response, cancellation: ct);
    }

    private static string? CombineDegradedReasons(string? fhirReason, string? llmReason) =>
        (fhirReason, llmReason) switch
        {
            (not null, not null) => $"{fhirReason} {llmReason}",
            (not null, null) => fhirReason,
            (null, not null) => llmReason,
            _ => null
        };
}
