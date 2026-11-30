using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReferralCheck.Eval;

/// <summary>
/// Executes the synthetic evaluation dataset against <c>ReferralCheck.Api</c> over HTTP.
/// </summary>
public static class EvalRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Runs all supplied <paramref name="cases"/> sequentially against <c>POST /api/referrals/check</c>
    /// and scores the collected observations.
    /// </summary>
    public static async Task<EvalReport> RunAsync(
        HttpClient httpClient,
        string baseUrl,
        IReadOnlyList<EvalCase> cases,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var observations = new List<EvalCaseObservation>(cases.Count);

        foreach (var evalCase in cases)
        {
            var observation = await ExecuteCaseAsync(httpClient, evalCase, ct);
            observations.Add(observation);
        }

        return EvalMetricsCalculator.Compute(baseUrl, timeProvider.GetUtcNow(), observations);
    }

    private static async Task<EvalCaseObservation> ExecuteCaseAsync(
        HttpClient httpClient,
        EvalCase evalCase,
        CancellationToken ct)
    {
        var request = new CheckReferralRequest(
            evalCase.PatientId,
            evalCase.ReferralText,
            CorrelationId: $"eval-{evalCase.CaseId.ToLowerInvariant()}-{Guid.NewGuid():N}");

        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            using var httpResponse = await httpClient.PostAsJsonAsync(
                "/api/referrals/check",
                request,
                JsonOptions,
                ct);

            var latencyMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;

            if (!httpResponse.IsSuccessStatusCode)
            {
                return new EvalCaseObservation(
                    evalCase,
                    Response: null,
                    LatencyMs: latencyMs,
                    TransportError: $"HTTP {(int)httpResponse.StatusCode} ({httpResponse.ReasonPhrase})");
            }

            var payload = await httpResponse.Content.ReadFromJsonAsync<CheckReferralResponse>(JsonOptions, ct);
            if (payload is null)
            {
                return new EvalCaseObservation(
                    evalCase,
                    Response: null,
                    LatencyMs: latencyMs,
                    TransportError: "API returned an empty JSON body.");
            }

            return new EvalCaseObservation(evalCase, payload, latencyMs);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var latencyMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            return new EvalCaseObservation(
                evalCase,
                Response: null,
                LatencyMs: latencyMs,
                TransportError: $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}
