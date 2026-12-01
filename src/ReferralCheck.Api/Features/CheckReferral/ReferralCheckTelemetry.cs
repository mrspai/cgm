using System.Collections;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Emits PDL-compliant OpenTelemetry spans, metrics, and structured audit logs for referral completeness checks.
/// </summary>
public sealed class ReferralCheckTelemetry(
    ILogger<ReferralCheckTelemetry> logger,
    IMeterFactory meterFactory) : IDisposable
{
    public const string SourceName = "ReferralCheck.Api";
    private static readonly EventId AuditEventId = new(1001, nameof(LogAudit));

    private readonly ActivitySource _activitySource = new(SourceName);
    private readonly Instruments _instruments = Instruments.Create(meterFactory);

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

        _instruments.Requests.Add(
            1,
            new KeyValuePair<string, object?>("check_status", checkStatus),
            new KeyValuePair<string, object?>("degraded", isDegraded));

        if (isDegraded)
        {
            _instruments.Degraded.Add(
                1,
                new KeyValuePair<string, object?>("fhir_degraded", fhirDegraded),
                new KeyValuePair<string, object?>("llm_degraded", llmResult.IsDegraded));
        }

        _instruments.Duration.Record(
            totalLatencyMs,
            new KeyValuePair<string, object?>("check_status", checkStatus));

        if (llmInvoked)
        {
            _instruments.LlmDuration.Record(
                llmResult.LatencyMs,
                new KeyValuePair<string, object?>("llm_degraded", llmResult.IsDegraded));
        }

        if (llmResult.InputTokenCount > 0)
        {
            _instruments.Tokens.Add(
                llmResult.InputTokenCount,
                new KeyValuePair<string, object?>("token_type", "input"),
                new KeyValuePair<string, object?>("llm_model", llmResult.ModelName));
        }

        if (llmResult.OutputTokenCount > 0)
        {
            _instruments.Tokens.Add(
                llmResult.OutputTokenCount,
                new KeyValuePair<string, object?>("token_type", "output"),
                new KeyValuePair<string, object?>("llm_model", llmResult.ModelName));
        }

        foreach (var item in response.Criteria)
        {
            _instruments.CriteriaOutcomes.Add(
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
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var state = AuditLogState.Create(response, llmResult, totalLatencyMs);
        logger.Log(
            LogLevel.Information,
            AuditEventId,
            state,
            exception: null,
            formatter: static (s, _) => s.Message);
    }

    private static string GetCriterionTagPrefix(CompletenessCriterion criterion) => criterion switch
    {
        CompletenessCriterion.ClinicalQuestion => "referral_check.criterion.clinical_question",
        CompletenessCriterion.SymptomHistory => "referral_check.criterion.symptom_history",
        CompletenessCriterion.CurrentMedications => "referral_check.criterion.current_medications",
        CompletenessCriterion.RelevantDiagnostics => "referral_check.criterion.relevant_diagnostics",
        _ => throw new ArgumentOutOfRangeException(nameof(criterion), criterion, null)
    };

    public void Dispose()
    {
        _activitySource.Dispose();
        _instruments.Meter.Dispose();
    }

    private sealed record Instruments(
        Meter Meter,
        Counter<long> Requests,
        Counter<long> Degraded,
        Histogram<double> Duration,
        Histogram<double> LlmDuration,
        Counter<long> Tokens,
        Counter<long> CriteriaOutcomes)
    {
        public static Instruments Create(IMeterFactory meterFactory)
        {
            var meter = meterFactory.Create(SourceName);
            return new Instruments(
                meter,
                meter.CreateCounter<long>(
                    "referral_check.requests",
                    "{checks}",
                    "Total referral completeness checks executed."),
                meter.CreateCounter<long>(
                    "referral_check.degraded",
                    "{checks}",
                    "Total referral completeness checks resulting in Degraded status."),
                meter.CreateHistogram<double>(
                    "referral_check.duration",
                    "ms",
                    "End-to-end duration of a referral completeness check in milliseconds."),
                meter.CreateHistogram<double>(
                    "referral_check.llm.duration",
                    "ms",
                    "Stage 2 LLM evaluation duration in milliseconds."),
                meter.CreateCounter<long>(
                    "referral_check.llm.tokens",
                    "{tokens}",
                    "LLM input and output token counts."),
                meter.CreateCounter<long>(
                    "referral_check.criteria.outcomes",
                    "{criteria}",
                    "Per-criterion evaluation outcomes."));
        }
    }

    private sealed class AuditLogState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly KeyValuePair<string, object?>[] _fields;

        private AuditLogState(KeyValuePair<string, object?>[] fields, string message)
        {
            _fields = fields;
            Message = message;
        }

        public string Message { get; }

        public int Count => _fields.Length;

        public KeyValuePair<string, object?> this[int index] => _fields[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<string, object?>>)_fields).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _fields.GetEnumerator();

        public static AuditLogState Create(
            CheckReferralResponse response,
            LlmEvaluationResult llmResult,
            double totalLatencyMs)
        {
            var fields = new List<KeyValuePair<string, object?>>(9 + (response.Criteria.Count * 2))
            {
                new("CorrelationId", response.CorrelationId),
                new("LlmProvider", llmResult.ProviderName),
                new("LlmModel", llmResult.ModelName),
                new("TotalLatencyMs", totalLatencyMs),
                new("LlmLatencyMs", llmResult.LatencyMs),
                new("InputTokenCount", llmResult.InputTokenCount),
                new("OutputTokenCount", llmResult.OutputTokenCount),
                new("CheckStatus", response.Status),
                new("DegradedReason", response.DegradedReason)
            };

            foreach (var item in response.Criteria)
            {
                fields.Add(new($"{item.Criterion}Status", item.Status));
                fields.Add(new($"{item.Criterion}Source", item.Source));
            }

            var criteriaSummary = string.Join(
                ' ',
                response.Criteria.Select(item => $"{item.Criterion}={item.Status}({item.Source})"));

            var message = string.Create(
                CultureInfo.InvariantCulture,
                $"CompletenessCheck {response.CorrelationId} completed with status {response.Status} (DegradedReason={response.DegradedReason ?? "(null)"}) via {llmResult.ProviderName}/{llmResult.ModelName} in {totalLatencyMs:F2}ms (LLM {llmResult.LatencyMs:F2}ms, Tokens {llmResult.InputTokenCount}/{llmResult.OutputTokenCount}) | {criteriaSummary}");

            return new AuditLogState([.. fields], message);
        }
    }
}
