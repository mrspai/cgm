using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Structured output payload requested from the LLM completeness evaluator.
/// </summary>
public sealed record LlmCompletenessResult(
    IReadOnlyList<LlmCriterionAssessment> Criteria);

/// <summary>
/// Single criterion evaluation produced by the LLM.
/// </summary>
public sealed record LlmCriterionAssessment(
    CompletenessCriterion Criterion,
    bool Satisfied,
    string Reason);

/// <summary>
/// Evaluates unstructured referral draft text via Microsoft.Extensions.AI using strict JSON structured output.
/// </summary>
public sealed class LlmCompletenessEvaluator(IChatClient chatClient)
{
    private static readonly JsonSerializerOptions StructuredJsonOptions = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyDictionary<CompletenessCriterion, CriterionResult>> EvaluateAsync(
        string referralText,
        IReadOnlyList<CompletenessCriterion> criteriaToEvaluate,
        CancellationToken ct)
    {
        if (criteriaToEvaluate.Count == 0)
        {
            return new Dictionary<CompletenessCriterion, CriterionResult>();
        }

        List<ChatMessage> messages =
        [
            new(ChatRole.System, BuildSystemPrompt(criteriaToEvaluate)),
            new(ChatRole.User, $"Evaluate this cardiology referral draft:\n\n{referralText}")
        ];

        var chatOptions = new ChatOptions
        {
            Temperature = 0f
        };

        var response = await chatClient.GetResponseAsync<LlmCompletenessResult>(
            messages,
            StructuredJsonOptions,
            chatOptions,
            useJsonSchemaResponseFormat: true,
            cancellationToken: ct);

        if (!response.TryGetResult(out var parsed) || parsed.Criteria is null)
        {
            throw new InvalidOperationException("LLM response did not match the expected structured JSON schema.");
        }

        var byCriterion = parsed.Criteria
            .GroupBy(c => c.Criterion)
            .ToDictionary(g => g.Key, g => g.First());

        var results = new Dictionary<CompletenessCriterion, CriterionResult>(criteriaToEvaluate.Count);
        foreach (var criterion in criteriaToEvaluate)
        {
            if (!byCriterion.TryGetValue(criterion, out var assessment))
            {
                results[criterion] = new CriterionResult(
                    criterion,
                    CriterionStatus.Missing,
                    EvidenceSource.None,
                    "Criterion was not confirmed in the referral text.");
                continue;
            }

            results[criterion] = assessment.Satisfied
                ? new CriterionResult(
                    criterion,
                    CriterionStatus.Satisfied,
                    EvidenceSource.ReferralText,
                    FormatReason(assessment.Reason, "Documented in referral text."))
                : new CriterionResult(
                    criterion,
                    CriterionStatus.Missing,
                    EvidenceSource.None,
                    FormatReason(assessment.Reason, "Missing from referral text."));
        }

        return results;
    }

    private static string BuildSystemPrompt(IReadOnlyList<CompletenessCriterion> criteriaToEvaluate)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are an administrative referral completeness checker for cardiology referrals.");
        sb.AppendLine("Check only whether required administrative documentation is present in the referral text.");
        sb.AppendLine("Never provide clinical advice, diagnoses, or treatment recommendations.");
        sb.AppendLine("Return JSON matching the schema, with concise English reasons for each requested criterion.");
        sb.AppendLine();
        sb.AppendLine("Evaluate ONLY the following criteria:");

        foreach (var criterion in criteriaToEvaluate)
        {
            sb.Append("- ").Append(criterion).Append(": ").AppendLine(GetCriterionGuidance(criterion));
        }

        return sb.ToString();
    }

    private static string GetCriterionGuidance(CompletenessCriterion criterion) => criterion switch
    {
        CompletenessCriterion.ClinicalQuestion =>
            "Requires a concrete clinical question or specific requested workup/action for cardiology. Reject generic sign-offs such as 'Please assess', 'Please review', or 'Thank you' as satisfied=false.",
        CompletenessCriterion.SymptomHistory =>
            "Requires onset, duration, and character of the patient's symptoms.",
        CompletenessCriterion.CurrentMedications =>
            "Accept a medication list or an explicit negation such as 'no regular medications', 'no current meds', or 'NKDA, no regular meds' as satisfied=true.",
        CompletenessCriterion.RelevantDiagnostics =>
            "Accept documented cardiology-relevant test/exam findings including English clinical shorthand such as 'ECG NAD', 'BP 132/78', 'TnT negative', or 'normal sinus rhythm' as satisfied=true.",
        _ => throw new ArgumentOutOfRangeException(nameof(criterion), criterion, null)
    };

    private static string FormatReason(string? reason, string fallback) =>
        string.IsNullOrWhiteSpace(reason) ? fallback : reason.Trim();
}
