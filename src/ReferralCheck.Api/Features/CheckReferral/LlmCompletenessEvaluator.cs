using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Polly.Timeout;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Structured output payload requested from the LLM completeness evaluator.
/// </summary>
public sealed record LlmCompletenessResult(
    IReadOnlyList<LlmCriterionOutcome> Criteria);

/// <summary>
/// Single criterion outcome produced by the LLM.
/// </summary>
public sealed record LlmCriterionOutcome(
    CompletenessCriterion Criterion,
    bool Satisfied,
    string Reason);

/// <summary>
/// Stage 2 LLM evaluation outcome including fallback metadata and token/latency metrics.
/// </summary>
public sealed record LlmEvaluationResult(
    IReadOnlyDictionary<CompletenessCriterion, CriterionResult> Criteria,
    bool IsDegraded,
    string? DegradedReason,
    string ProviderName,
    string ModelName,
    double LatencyMs,
    long InputTokenCount,
    long OutputTokenCount);

/// <summary>
/// Evaluates unstructured referral draft text via Microsoft.Extensions.AI using strict JSON structured output.
/// </summary>
public sealed class LlmCompletenessEvaluator(IChatClient chatClient, IOptions<LlmOptions> llmOptions)
{
    private static readonly JsonSerializerOptions StructuredJsonOptions = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<LlmEvaluationResult> EvaluateAsync(
        string referralText,
        IReadOnlyList<CompletenessCriterion> criteriaToEvaluate,
        CancellationToken ct)
    {
        var metadata = chatClient.GetService<ChatClientMetadata>();
        var providerName = string.IsNullOrWhiteSpace(metadata?.ProviderName)
            ? "openai-compatible"
            : metadata.ProviderName;
        var modelName = llmOptions.Value.Model;

        if (criteriaToEvaluate.Count == 0)
        {
            return new LlmEvaluationResult(
                new Dictionary<CompletenessCriterion, CriterionResult>(),
                IsDegraded: false,
                DegradedReason: null,
                ProviderName: providerName,
                ModelName: modelName,
                LatencyMs: 0d,
                InputTokenCount: 0,
                OutputTokenCount: 0);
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

        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            var response = await chatClient.GetResponseAsync<LlmCompletenessResult>(
                messages,
                StructuredJsonOptions,
                chatOptions,
                useJsonSchemaResponseFormat: true,
                cancellationToken: ct);

            var call = new LlmCallContext(
                providerName,
                string.IsNullOrWhiteSpace(response.ModelId) ? modelName : response.ModelId,
                Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds,
                response.Usage?.InputTokenCount ?? 0,
                response.Usage?.OutputTokenCount ?? 0);

            if (!response.TryGetResult(out var parsed) ||
                !TryMapCriteria(criteriaToEvaluate, parsed.Criteria, out var criteria))
            {
                return BuildInvalidJsonResult(criteriaToEvaluate, call);
            }

            return new LlmEvaluationResult(
                criteria,
                IsDegraded: false,
                DegradedReason: null,
                ProviderName: call.ProviderName,
                ModelName: call.ModelName,
                LatencyMs: call.LatencyMs,
                InputTokenCount: call.InputTokenCount,
                OutputTokenCount: call.OutputTokenCount);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutRejectedException or OperationCanceledException)
        {
            return BuildDegradedResult(
                criteriaToEvaluate,
                "AI completeness service timed out.",
                "Not evaluated because the AI completeness service timed out.",
                new LlmCallContext(providerName, modelName, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds));
        }
        catch (JsonException)
        {
            return BuildInvalidJsonResult(
                criteriaToEvaluate,
                new LlmCallContext(providerName, modelName, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds));
        }
        catch (Exception)
        {
            return BuildDegradedResult(
                criteriaToEvaluate,
                "AI completeness service was unavailable.",
                "Not evaluated because the AI completeness service was unavailable.",
                new LlmCallContext(providerName, modelName, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds));
        }
    }

    private static bool TryMapCriteria(
        IReadOnlyList<CompletenessCriterion> criteriaToEvaluate,
        IReadOnlyList<LlmCriterionOutcome>? outcomes,
        out IReadOnlyDictionary<CompletenessCriterion, CriterionResult> mapped)
    {
        mapped = new Dictionary<CompletenessCriterion, CriterionResult>();
        if (outcomes is null)
        {
            return false;
        }

        var byCriterion = new Dictionary<CompletenessCriterion, LlmCriterionOutcome>(outcomes.Count);
        foreach (var item in outcomes)
        {
            if (item is null || !Enum.IsDefined(item.Criterion) || !byCriterion.TryAdd(item.Criterion, item))
            {
                return false;
            }
        }

        var results = new Dictionary<CompletenessCriterion, CriterionResult>(criteriaToEvaluate.Count);
        foreach (var criterion in criteriaToEvaluate)
        {
            if (!byCriterion.TryGetValue(criterion, out var outcome))
            {
                return false;
            }

            results[criterion] = outcome.Satisfied
                ? new CriterionResult(
                    criterion,
                    CriterionStatus.Satisfied,
                    EvidenceSource.ReferralText,
                    FormatReason(outcome.Reason, "Documented in referral text."))
                : new CriterionResult(
                    criterion,
                    CriterionStatus.Missing,
                    EvidenceSource.None,
                    FormatReason(outcome.Reason, "Missing from referral text."));
        }

        mapped = results;
        return true;
    }

    private static LlmEvaluationResult BuildInvalidJsonResult(
        IReadOnlyList<CompletenessCriterion> criteriaToEvaluate,
        LlmCallContext call) =>
        BuildDegradedResult(
            criteriaToEvaluate,
            "AI completeness response could not be parsed as valid JSON.",
            "Not evaluated because the AI completeness response was invalid JSON.",
            call);

    private static LlmEvaluationResult BuildDegradedResult(
        IReadOnlyList<CompletenessCriterion> criteriaToEvaluate,
        string degradedReason,
        string criterionReason,
        LlmCallContext call)
    {
        var results = new Dictionary<CompletenessCriterion, CriterionResult>(criteriaToEvaluate.Count);
        foreach (var criterion in criteriaToEvaluate)
        {
            results[criterion] = new CriterionResult(
                criterion,
                CriterionStatus.NotEvaluated,
                EvidenceSource.None,
                criterionReason);
        }

        return new LlmEvaluationResult(
            results,
            IsDegraded: true,
            DegradedReason: degradedReason,
            ProviderName: call.ProviderName,
            ModelName: call.ModelName,
            LatencyMs: call.LatencyMs,
            InputTokenCount: call.InputTokenCount,
            OutputTokenCount: call.OutputTokenCount);
    }

    private sealed record LlmCallContext(
        string ProviderName,
        string ModelName,
        double LatencyMs,
        long InputTokenCount = 0,
        long OutputTokenCount = 0);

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
