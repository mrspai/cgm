using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using ReferralCheck.Api.Features.CheckReferral;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class ReferralCheckTelemetryTests
{
    [Fact]
    public async Task PostCheckReferral_NormalCheck_EmitsSpanAttributesMetricsAndStructuredAuditLog()
    {
        var logCapture = new InMemoryLoggerProvider();
        var activities = new ConcurrentBag<Activity>();
        var measurements = new ConcurrentBag<CapturedMeasurement>();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "ReferralCheck.Api",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add(activity)
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "ReferralCheck.Api")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.Start();

        await using var factory = new TelemetryTestFactory(
            logCapture,
            fhirHandler: (req, _) =>
            {
                if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
                {
                    var meds = new
                    {
                        resourceType = "Bundle",
                        type = "searchset",
                        entry = new[]
                        {
                            new
                            {
                                resource = new
                                {
                                    resourceType = "MedicationStatement",
                                    id = "med-1",
                                    status = "active"
                                }
                            }
                        }
                    };
                    return Task.FromResult(ReferralCheckTestFactory.JsonResponse(meds));
                }

                return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
            },
            chatHandler: (_, _, _) =>
            {
                var payload = JsonSerializer.Serialize(new
                {
                    criteria = new[]
                    {
                        new { criterion = "ClinicalQuestion", satisfied = true, reason = "Clear question." },
                        new { criterion = "SymptomHistory", satisfied = true, reason = "Clear history." },
                        new { criterion = "RelevantDiagnostics", satisfied = false, reason = "Missing diagnostics." }
                    }
                });

                var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, payload))
                {
                    ModelId = "ai/qwen2.5:7B-Q4_K_M",
                    Usage = new UsageDetails
                    {
                        InputTokenCount = 123,
                        OutputTokenCount = 45
                    }
                };
                return Task.FromResult(response);
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var httpResponse = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67yo exertional chest pain 3m. Question: CAD workup?",
                correlationId = "corr-telemetry-001"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, httpResponse.StatusCode);

        // Verify OTel Span attributes
        var checkActivity = Assert.Single(
            activities,
            a => a.OperationName == "CompletenessCheck"
                && a.GetTagItem("correlation.id")?.ToString() == "corr-telemetry-001");
        Assert.Equal("corr-telemetry-001", checkActivity.GetTagItem("correlation.id"));
        Assert.False(string.IsNullOrWhiteSpace(checkActivity.GetTagItem("llm.provider")?.ToString()));
        Assert.Equal("ai/qwen2.5:7B-Q4_K_M", checkActivity.GetTagItem("llm.model"));
        Assert.True(Convert.ToDouble(checkActivity.GetTagItem("referral_check.total_latency_ms")) >= 0);
        Assert.True(Convert.ToDouble(checkActivity.GetTagItem("referral_check.llm_latency_ms")) >= 0);
        Assert.Equal(123L, Convert.ToInt64(checkActivity.GetTagItem("gen_ai.usage.input_tokens")));
        Assert.Equal(45L, Convert.ToInt64(checkActivity.GetTagItem("gen_ai.usage.output_tokens")));
        Assert.Equal("Incomplete", checkActivity.GetTagItem("referral_check.status"));
        Assert.Null(checkActivity.GetTagItem("referral_check.degraded_reason"));

        Assert.Equal("Satisfied", checkActivity.GetTagItem("referral_check.criterion.clinical_question.status"));
        Assert.Equal("ReferralText", checkActivity.GetTagItem("referral_check.criterion.clinical_question.source"));
        Assert.Equal("Satisfied", checkActivity.GetTagItem("referral_check.criterion.symptom_history.status"));
        Assert.Equal("ReferralText", checkActivity.GetTagItem("referral_check.criterion.symptom_history.source"));
        Assert.Equal("Satisfied", checkActivity.GetTagItem("referral_check.criterion.current_medications.status"));
        Assert.Equal("Fhir", checkActivity.GetTagItem("referral_check.criterion.current_medications.source"));
        Assert.Equal("Missing", checkActivity.GetTagItem("referral_check.criterion.relevant_diagnostics.status"));
        Assert.Equal("None", checkActivity.GetTagItem("referral_check.criterion.relevant_diagnostics.source"));

        // Verify custom metrics
        Assert.Contains(measurements, m => m.Name == "referral_check.requests" && m.Value == 1 && m.Tags["check_status"]?.ToString() == "Incomplete");
        Assert.Contains(measurements, m => m.Name == "referral_check.duration" && m.Value >= 0);
        Assert.Contains(measurements, m => m.Name == "referral_check.llm.duration" && m.Value >= 0);
        Assert.Contains(measurements, m => m.Name == "referral_check.llm.tokens" && m.Value == 123 && m.Tags["token_type"]?.ToString() == "input");
        Assert.Contains(measurements, m => m.Name == "referral_check.llm.tokens" && m.Value == 45 && m.Tags["token_type"]?.ToString() == "output");
        Assert.Contains(measurements, m => m.Name == "referral_check.criteria.outcomes" && m.Tags["criterion"]?.ToString() == "ClinicalQuestion" && m.Tags["criterion_status"]?.ToString() == "Satisfied" && m.Tags["evidence_source"]?.ToString() == "ReferralText");
        Assert.Contains(measurements, m => m.Name == "referral_check.criteria.outcomes" && m.Tags["criterion"]?.ToString() == "SymptomHistory" && m.Tags["criterion_status"]?.ToString() == "Satisfied" && m.Tags["evidence_source"]?.ToString() == "ReferralText");
        Assert.Contains(measurements, m => m.Name == "referral_check.criteria.outcomes" && m.Tags["criterion"]?.ToString() == "CurrentMedications" && m.Tags["criterion_status"]?.ToString() == "Satisfied" && m.Tags["evidence_source"]?.ToString() == "Fhir");
        Assert.Contains(measurements, m => m.Name == "referral_check.criteria.outcomes" && m.Tags["criterion"]?.ToString() == "RelevantDiagnostics" && m.Tags["criterion_status"]?.ToString() == "Missing" && m.Tags["evidence_source"]?.ToString() == "None");

        // Verify structured audit log
        var auditLog = Assert.Single(logCapture.Entries, e => e.State.ContainsKey("CorrelationId"));
        Assert.Equal("corr-telemetry-001", auditLog.State["CorrelationId"]?.ToString());
        Assert.False(string.IsNullOrWhiteSpace(auditLog.State["LlmProvider"]?.ToString()));
        Assert.Equal("ai/qwen2.5:7B-Q4_K_M", auditLog.State["LlmModel"]?.ToString());
        Assert.True(Convert.ToDouble(auditLog.State["TotalLatencyMs"]) >= 0);
        Assert.True(Convert.ToDouble(auditLog.State["LlmLatencyMs"]) >= 0);
        Assert.Equal(123L, Convert.ToInt64(auditLog.State["InputTokenCount"]));
        Assert.Equal(45L, Convert.ToInt64(auditLog.State["OutputTokenCount"]));
        Assert.Equal("Incomplete", auditLog.State["CheckStatus"]?.ToString());
        Assert.Null(auditLog.State["DegradedReason"]);
        Assert.Equal("Satisfied", auditLog.State["ClinicalQuestionStatus"]?.ToString());
        Assert.Equal("ReferralText", auditLog.State["ClinicalQuestionSource"]?.ToString());
        Assert.Equal("Satisfied", auditLog.State["SymptomHistoryStatus"]?.ToString());
        Assert.Equal("ReferralText", auditLog.State["SymptomHistorySource"]?.ToString());
        Assert.Equal("Satisfied", auditLog.State["CurrentMedicationsStatus"]?.ToString());
        Assert.Equal("Fhir", auditLog.State["CurrentMedicationsSource"]?.ToString());
        Assert.Equal("Missing", auditLog.State["RelevantDiagnosticsStatus"]?.ToString());
        Assert.Equal("None", auditLog.State["RelevantDiagnosticsSource"]?.ToString());
    }

    [Fact]
    public async Task PostCheckReferral_DegradedCheck_EmitsDegradedReasonAndDegradedMetric()
    {
        var logCapture = new InMemoryLoggerProvider();
        var activities = new ConcurrentBag<Activity>();
        var measurements = new ConcurrentBag<CapturedMeasurement>();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "ReferralCheck.Api",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add(activity)
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "ReferralCheck.Api")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.Start();

        await using var factory = new TelemetryTestFactory(
            logCapture,
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            chatHandler: (_, _, _) => Task.FromException<ChatResponse>(new HttpRequestException("Unavailable")));

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var httpResponse = await client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo exertional chest pain 3m. Please assess.",
                correlationId = "corr-telemetry-degraded"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, httpResponse.StatusCode);

        var checkActivity = Assert.Single(
            activities,
            a => a.OperationName == "CompletenessCheck"
                && a.GetTagItem("correlation.id")?.ToString() == "corr-telemetry-degraded");
        Assert.Equal("Degraded", checkActivity.GetTagItem("referral_check.status"));
        Assert.False(string.IsNullOrWhiteSpace(checkActivity.GetTagItem("referral_check.degraded_reason")?.ToString()));

        Assert.Contains(measurements, m => m.Name == "referral_check.degraded" && m.Value == 1);

        var auditLog = Assert.Single(logCapture.Entries, e => e.State.ContainsKey("CorrelationId"));
        Assert.Equal("Degraded", auditLog.State["CheckStatus"]?.ToString());
        Assert.False(string.IsNullOrWhiteSpace(auditLog.State["DegradedReason"]?.ToString()));
    }

    [Fact]
    public async Task PostCheckReferral_NormalAndDegradedPaths_NeverLeakPatientIdNamesOrReferralDraftToSpansMetricsOrLogs()
    {
        const string sentinelPatientId = "pat-pdl-sentinel-987654";
        const string sentinelPatientName = "Alice SentinelPatient";
        const string sentinelDraftToken = "SECRET_REFERRAL_PROSE_XYZ_9911";
        var sentinelReferralText =
            $"Patient {sentinelPatientName} presents with {sentinelDraftToken} exertional chest pain for 3 months. Question: evaluate CAD?";

        var logCapture = new InMemoryLoggerProvider();
        var activities = new ConcurrentBag<Activity>();
        var measurements = new ConcurrentBag<CapturedMeasurement>();
        var scenario = 0;

        // Host a real loopback HTTP endpoint for MockFhirApi so SocketsHttpHandler,
        // HttpClient logging filters, and OpenTelemetry HTTP instrumentation all execute.
        var fhirAppBuilder = WebApplication.CreateBuilder();
        fhirAppBuilder.Logging.ClearProviders();
        fhirAppBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var fhirServer = fhirAppBuilder.Build();
        fhirServer.MapGet("/fhir/{**rest}", (HttpContext context) =>
        {
            if (scenario == 5)
            {
                context.Abort();
                return Results.Empty;
            }

            return scenario switch
            {
                1 or 4 => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
                2 => Results.Text("{invalid-fhir-json", "application/json"),
                _ => Results.Text("""{"resourceType":"Bundle","type":"searchset","entry":[]}""", "application/json")
            };
        });
        await fhirServer.StartAsync(TestContext.Current.CancellationToken);
        var fhirBaseUrl = fhirServer.Services
            .GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>()!
            .Addresses
            .Single();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Add(activity)
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument)
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            measurements.Add(new CapturedMeasurement(instrument.Name, measurement, ToTagDictionary(tags))));
        meterListener.Start();

        await using var factory = new RealFhirHttpTestFactory(
            logCapture,
            fhirBaseUrl,
            chatHandler: (_, _, _) =>
            {
                if (scenario == 3 || scenario == 4)
                {
                    return Task.FromException<ChatResponse>(
                        new InvalidOperationException($"LLM error for {sentinelDraftToken}"));
                }

                // Adversarial LLM echoes sensitive text in its reason field; telemetry/audit log must never emit it.
                var payload = JsonSerializer.Serialize(new
                {
                    criteria = new[]
                    {
                        new { criterion = "ClinicalQuestion", satisfied = true, reason = $"Question found for {sentinelPatientName}: {sentinelDraftToken}" },
                        new { criterion = "SymptomHistory", satisfied = true, reason = "3 months exertional chest pain." },
                        new { criterion = "CurrentMedications", satisfied = false, reason = "Not documented." },
                        new { criterion = "RelevantDiagnostics", satisfied = false, reason = "Not documented." }
                    }
                });

                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, payload))
                {
                    ModelId = "ai/qwen2.5:7B-Q4_K_M",
                    Usage = new UsageDetails { InputTokenCount = 80, OutputTokenCount = 30 }
                });
            });

        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        // 0: Normal, 1: FHIR 503, 2: FHIR malformed JSON, 3: LLM exception, 4: Combined failure, 5: FHIR aborted socket
        for (scenario = 0; scenario <= 5; scenario++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/referrals/check",
                new
                {
                    patientId = sentinelPatientId,
                    referralText = sentinelReferralText,
                    correlationId = $"corr-pdl-{scenario}"
                },
                ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // Ensure outgoing FHIR HTTP spans were actually captured and query-string redacted (not a vacuous pass).
        var fhirClientSpans = activities
            .Where(a => a.Source.Name == "System.Net.Http"
                && a.TagObjects.Any(t =>
                    t.Key == "url.full"
                    && t.Value?.ToString()?.Contains("/fhir/", StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
        Assert.NotEmpty(fhirClientSpans);
        Assert.All(
            fhirClientSpans,
            a =>
            {
                var urlFull = a.TagObjects.Single(t => t.Key == "url.full").Value?.ToString() ?? string.Empty;
                Assert.Contains("?*", urlFull, StringComparison.Ordinal);
                Assert.DoesNotContain(sentinelPatientId, urlFull, StringComparison.OrdinalIgnoreCase);
            });
        Assert.DoesNotContain(logCapture.Entries, e => e.Category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal));

        string[] forbiddenValues = [sentinelPatientId, sentinelPatientName, sentinelDraftToken];

        foreach (var activity in activities)
        {
            foreach (var forbidden in forbiddenValues)
            {
                Assert.DoesNotContain(forbidden, activity.OperationName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(forbidden, activity.DisplayName, StringComparison.OrdinalIgnoreCase);

                foreach (var tag in activity.TagObjects)
                {
                    var tagValue = tag.Value?.ToString() ?? string.Empty;
                    Assert.False(
                        tagValue.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        $"Forbidden value '{forbidden}' leaked into span '{activity.OperationName}' tag '{tag.Key}' = '{tagValue}'.");
                }

                foreach (var evt in activity.Events)
                {
                    Assert.DoesNotContain(forbidden, evt.Name, StringComparison.OrdinalIgnoreCase);
                    foreach (var tag in evt.Tags)
                    {
                        var tagValue = tag.Value?.ToString() ?? string.Empty;
                        Assert.False(
                            tagValue.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                            $"Forbidden value '{forbidden}' leaked into span event '{evt.Name}' tag '{tag.Key}' = '{tagValue}'.");
                    }
                }
            }
        }

        foreach (var measurement in measurements)
        {
            foreach (var tag in measurement.Tags)
            {
                var tagValue = tag.Value?.ToString() ?? string.Empty;
                foreach (var forbidden in forbiddenValues)
                {
                    Assert.False(
                        tagValue.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        $"Forbidden value '{forbidden}' leaked into metric '{measurement.Name}' tag '{tag.Key}' = '{tagValue}'.");
                }
            }
        }

        foreach (var log in logCapture.Entries)
        {
            foreach (var forbidden in forbiddenValues)
            {
                Assert.False(
                    log.Message.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    $"Forbidden value '{forbidden}' leaked into log message from '{log.Category}' ({log.Level}): '{log.Message}'.");

                if (log.ExceptionText is not null)
                {
                    Assert.False(
                        log.ExceptionText.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        $"Forbidden value '{forbidden}' leaked into log exception from '{log.Category}' ({log.Level}): '{log.ExceptionText}'.");
                }

                foreach (var pair in log.State)
                {
                    var stateValue = pair.Value?.ToString() ?? string.Empty;
                    Assert.False(
                        stateValue.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        $"Forbidden value '{forbidden}' leaked into log state '{pair.Key}' from '{log.Category}' ({log.Level}): '{stateValue}'.");
                }
            }
        }
    }

    [Fact]
    public async Task StructuredLogging_CheckReferralRequest_RedactsPdlClassifiedProperties()
    {
        const string sentinelPatientId = "PAT-REDACT-987654";
        const string sentinelReferralText = "CONFIDENTIAL_REFERRAL_PROSE_42";
        const string correlationId = "corr-redaction-test-001";

        var logCapture = new InMemoryLoggerProvider();
        await using var factory = new TelemetryTestFactory(
            logCapture,
            fhirHandler: (req, _) => Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req)),
            chatHandler: (_, _, _) => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"criteria":[]}"""))));

        using var scope = factory.Services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<ReferralCheckTelemetryTests>>();

        var request = new CheckReferralRequest(sentinelPatientId, sentinelReferralText, correlationId);
        PdlProbeLog.LogIncomingRequest(logger, request);

        var entry = Assert.Single(
            logCapture.Entries,
            e => e.Category == typeof(ReferralCheckTelemetryTests).FullName);

        Assert.Equal(correlationId, entry.State["request.CorrelationId"]?.ToString());
        Assert.Equal(string.Empty, entry.State["request.PatientId"]?.ToString());
        Assert.Equal(string.Empty, entry.State["request.ReferralText"]?.ToString());
        Assert.DoesNotContain(sentinelPatientId, entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(sentinelReferralText, entry.Message, StringComparison.OrdinalIgnoreCase);

        foreach (var pair in entry.State)
        {
            var value = pair.Value?.ToString() ?? string.Empty;
            Assert.DoesNotContain(sentinelPatientId, value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(sentinelReferralText, value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static Dictionary<string, object?> ToTagDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            dict[tag.Key] = tag.Value;
        }

        return dict;
    }

    private sealed record CapturedMeasurement(
        string Name,
        double Value,
        IReadOnlyDictionary<string, object?> Tags);

    private sealed record CapturedLogEntry(
        LogLevel Level,
        string Category,
        string Message,
        string? ExceptionText,
        IReadOnlyDictionary<string, object?> State);

    private sealed class InMemoryLoggerProvider : ILoggerProvider
    {
        public ConcurrentBag<CapturedLogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new InMemoryLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class InMemoryLogger(
            string categoryName,
            ConcurrentBag<CapturedLogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var stateDict = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        stateDict[pair.Key] = pair.Value?.GetType().Name == "JustInTimeRedactor"
                            ? pair.Value.ToString()
                            : pair.Value;
                    }
                }

                entries.Add(new CapturedLogEntry(
                    logLevel,
                    categoryName,
                    formatter(state, exception),
                    exception?.ToString(),
                    stateDict));
            }
        }
    }

    private sealed class TelemetryTestFactory(
        ILoggerProvider loggerProvider,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fhirHandler,
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> chatHandler)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(new StubChatClient(chatHandler));

                services.ConfigureAll<HttpClientFactoryOptions>(options =>
                {
                    options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                    {
                        if (handlerBuilder.Name == "fhir")
                        {
                            handlerBuilder.PrimaryHandler = new StubHttpHandler(fhirHandler);
                        }
                    });
                });
            });
        }

        private sealed class StubHttpHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken) =>
                handler(request, cancellationToken);
        }
    }

    private sealed class RealFhirHttpTestFactory(
        ILoggerProvider loggerProvider,
        string fhirBaseUrl,
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> chatHandler)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["services:mockfhirapi:http:0"] = fhirBaseUrl,
                ["services:mockfhirapi:https:0"] = fhirBaseUrl
            }));

            builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(new StubChatClient(chatHandler));
            });
        }
    }

    private sealed class StubChatClient(
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            handler(messages.ToList(), options, cancellationToken);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

internal static partial class PdlProbeLog
{
    [LoggerMessage(EventId = 9001, Level = LogLevel.Information, Message = "Probe request received.")]
    public static partial void LogIncomingRequest(ILogger logger, [LogProperties] CheckReferralRequest request);
}
