using FastEndpoints;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Evaluates administrative completeness of a cardiology referral draft via Stage 1 FHIR and Stage 2 LLM.
/// </summary>
public sealed class CheckReferralEndpoint(
    FhirCompletenessEvaluator fhirEvaluator,
    LlmCompletenessEvaluator llmEvaluator)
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
        Summary(s =>
        {
            s.Summary = "Check administrative completeness of a cardiology referral draft.";
            s.Description = "Validates required cardiology referral criteria against structured FHIR data and referral draft text.";
        });
    }

    public override async Task HandleAsync(CheckReferralRequest req, CancellationToken ct)
    {
        var correlationId = string.IsNullOrWhiteSpace(req.CorrelationId)
            ? Guid.NewGuid().ToString("D")
            : req.CorrelationId;

        var fhirResults = await fhirEvaluator.EvaluateAsync(req.PatientId!, ct);

        var remainingCriteria = OrderedCriteria
            .Where(c => !fhirResults.ContainsKey(c))
            .ToArray();

        var llmResults = await llmEvaluator.EvaluateAsync(req.ReferralText!, remainingCriteria, ct);

        var criteria = OrderedCriteria
            .Select(c => fhirResults.TryGetValue(c, out var fhir) ? fhir : llmResults[c])
            .ToArray();

        var missingCount = criteria.Count(c => c.Status == CriterionStatus.Missing);
        var status = missingCount == 0 ? CheckStatus.Complete : CheckStatus.Incomplete;

        var response = new CheckReferralResponse(
            correlationId,
            status,
            DegradedReason: null,
            MissingCount: missingCount,
            Criteria: criteria);

        await Send.OkAsync(response, cancellation: ct);
    }
}
