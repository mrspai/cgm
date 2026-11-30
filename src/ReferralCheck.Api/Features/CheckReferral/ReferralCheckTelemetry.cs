using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Emits PDL-compliant OpenTelemetry spans, metrics, and structured audit logs for referral completeness checks.
/// </summary>
public sealed partial class ReferralCheckTelemetry : IDisposable
{
    public const string SourceName = "ReferralCheck.Api";

    private readonly ActivitySource _activitySource = new(SourceName);
    private readonly Meter _meter = new(SourceName);
    private readonly ILogger<ReferralCheckTelemetry> _logger;

    private readonly Counter<long> _requestsCounter;
    private readonly Counter<long> _degradedCounter;
    private readonly Histogram<double> _durationHistogram;
    private readonly Histogram<double> _llmDurationHistogram;
    private readonly Counter<long> _tokensCounter;
    private readonly Counter<long> _criteriaOutcomesCounter;

    public ReferralCheckTelemetry(ILogger<ReferralCheckTelemetry> logger)
    {
        _logger = logger;
        _requestsCounter = _meter.CreateCounter<long>(
            "referral_check.requests",
            "{checks}",
            "Total referral completeness checks executed.");
        _degradedCounter = _meter.CreateCounter<long>(
            "referral_check.degraded",
            "{checks}",
            "Total referral completeness checks resulting in Degraded status.");
        _durationHistogram = _meter.CreateHistogram<double>(
            "referral_check.duration",
            "ms",
            "End-to-end duration of a referral completeness check in milliseconds.");
        _llmDurationHistogram = _meter.CreateHistogram<double>(
            "referral_check.llm.duration",
            "ms",
            "Stage 2 LLM evaluation duration in milliseconds.");
        _tokensCounter = _meter.CreateCounter<long>(
            "referral_check.llm.tokens",
            "{tokens}",
            "LLM input and output token counts.");
        _criteriaOutcomesCounter = _meter.CreateCounter<long>(
            "referral_check.criteria.outcomes",
            "{criteria}",
            "Per-criterion evaluation outcomes.");
    }

    public Activity? StartCheckActivity() =>
        _activitySource.StartActivity("CompletenessCheck", ActivityKind.Internal);

    public void RecordCheck(
        Activity? activity,
        CheckReferralResponse response,
        bool fhirDegraded,
        bool llmInvoked,
        LlmEvaluationResult llmResult,
        double totalLatencyMs)
    {
        EnrichActivity(activity, response, llmResult, totalLatencyMs);
        RecordMetrics(response, fhirDegraded, llmInvoked, llmResult, totalLatencyMs);
        LogAudit(response, llmResult, totalLatencyMs);
    }

    private static void EnrichActivity(
        Activity? activity,
        CheckReferralResponse response,
        LlmEvaluationResult llmResult,
        double totalLatencyMs)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetTag("correlation.id", response.CorrelationId);
        activity.SetTag("llm.provider", llmResult.ProviderName);
        activity.SetTag("llm.model", llmResult.ModelName);
        activity.SetTag("referral_check.total_latency_ms", totalLatencyMs);
        activity.SetTag("referral_check.llm_latency_ms", llmResult.LatencyMs);
        activity.SetTag("gen_ai.usage.input_tokens", llmResult.InputTokenCount);
        activity.SetTag("gen_ai.usage.output_tokens", llmResult.OutputTokenCount);
        activity.SetTag("referral_check.status", response.Status.ToString());
        activity.SetTag("referral_check.missing_count", response.MissingCount);

        if (response.DegradedReason is not null)
        {
            activity.SetTag("referral_check.degraded_reason", response.DegradedReason);
        }

        foreach (var item in response.Criteria)
        {
            var key = GetCriterionTagPrefix(item.Criterion);
            activity.SetTag($"{key}.status", item.Status.ToString());
            activity.SetTag($"{key}.source", item.Source.ToString());
        }
    }

    private void RecordMetrics(
        CheckReferralResponse response,
        bool fhirDegraded,
        bool llmInvoked,
        LlmEvaluationResult llmResult,
        double totalLatencyMs)
    {
        var checkStatus = response.Status.ToString();
        var isDegraded = response.Status == CheckStatus.Degraded;

        _requestsCounter.Add(
            1,
            new KeyValuePair<string, object?>("check_status", checkStatus),
            new KeyValuePair<string, object?>("degraded", isDegraded));

        if (isDegraded)
        {
            _degradedCounter.Add(
                1,
                new KeyValuePair<string, object?>("fhir_degraded", fhirDegraded),
                new KeyValuePair<string, object?>("llm_degraded", llmResult.IsDegraded));
        }

        _durationHistogram.Record(
            totalLatencyMs,
            new KeyValuePair<string, object?>("check_status", checkStatus));

        if (llmInvoked)
        {
            _llmDurationHistogram.Record(
                llmResult.LatencyMs,
                new KeyValuePair<string, object?>("llm_degraded", llmResult.IsDegraded));
        }

        if (llmResult.InputTokenCount > 0)
        {
            _tokensCounter.Add(
                llmResult.InputTokenCount,
                new KeyValuePair<string, object?>("token_type", "input"),
                new KeyValuePair<string, object?>("llm_model", llmResult.ModelName));
        }

        if (llmResult.OutputTokenCount > 0)
        {
            _tokensCounter.Add(
                llmResult.OutputTokenCount,
                new KeyValuePair<string, object?>("token_type", "output"),
                new KeyValuePair<string, object?>("llm_model", llmResult.ModelName));
        }

        foreach (var item in response.Criteria)
        {
            _criteriaOutcomesCounter.Add(
                1,
                new KeyValuePair<string, object?>("criterion", item.Criterion.ToString()),
                new KeyValuePair<string, object?>("criterion_status", item.Status.ToString()),
                new KeyValuePair<string, object?>("evidence_source", item.Source.ToString()));
        }
    }

    private void LogAudit(
        CheckReferralResponse response,
        LlmEvaluationResult llmResult,
        double totalLatencyMs)
    {
        var byCriterion = response.Criteria.ToDictionary(c => c.Criterion);
        var clinicalQuestion = byCriterion[CompletenessCriterion.ClinicalQuestion];
        var symptomHistory = byCriterion[CompletenessCriterion.SymptomHistory];
        var currentMedications = byCriterion[CompletenessCriterion.CurrentMedications];
        var relevantDiagnostics = byCriterion[CompletenessCriterion.RelevantDiagnostics];

        LogCompletenessCheckAudit(
            _logger,
            response.CorrelationId,
            llmResult.ProviderName,
            llmResult.ModelName,
            totalLatencyMs,
            llmResult.LatencyMs,
            llmResult.InputTokenCount,
            llmResult.OutputTokenCount,
            response.Status,
            response.DegradedReason,
            clinicalQuestion.Status,
            clinicalQuestion.Source,
            symptomHistory.Status,
            symptomHistory.Source,
            currentMedications.Status,
            currentMedications.Source,
            relevantDiagnostics.Status,
            relevantDiagnostics.Source);
    }

    private static string GetCriterionTagPrefix(CompletenessCriterion criterion) => criterion switch
    {
        CompletenessCriterion.ClinicalQuestion => "referral_check.criterion.clinical_question",
        CompletenessCriterion.SymptomHistory => "referral_check.criterion.symptom_history",
        CompletenessCriterion.CurrentMedications => "referral_check.criterion.current_medications",
        CompletenessCriterion.RelevantDiagnostics => "referral_check.criterion.relevant_diagnostics",
        _ => throw new ArgumentOutOfRangeException(nameof(criterion), criterion, null)
    };

    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "CompletenessCheck {CorrelationId} completed with status {CheckStatus} (DegradedReason={DegradedReason}) via {LlmProvider}/{LlmModel} in {TotalLatencyMs:F2}ms (LLM {LlmLatencyMs:F2}ms, Tokens {InputTokenCount}/{OutputTokenCount}) | ClinicalQuestion={ClinicalQuestionStatus}({ClinicalQuestionSource}) SymptomHistory={SymptomHistoryStatus}({SymptomHistorySource}) CurrentMedications={CurrentMedicationsStatus}({CurrentMedicationsSource}) RelevantDiagnostics={RelevantDiagnosticsStatus}({RelevantDiagnosticsSource})")]
    private static partial void LogCompletenessCheckAudit(
        ILogger logger,
        string correlationId,
        string llmProvider,
        string llmModel,
        double totalLatencyMs,
        double llmLatencyMs,
        long inputTokenCount,
        long outputTokenCount,
        CheckStatus checkStatus,
        string? degradedReason,
        CriterionStatus clinicalQuestionStatus,
        EvidenceSource clinicalQuestionSource,
        CriterionStatus symptomHistoryStatus,
        EvidenceSource symptomHistorySource,
        CriterionStatus currentMedicationsStatus,
        EvidenceSource currentMedicationsSource,
        CriterionStatus relevantDiagnosticsStatus,
        EvidenceSource relevantDiagnosticsSource);

    public void Dispose()
    {
        _activitySource.Dispose();
        _meter.Dispose();
    }
}
