using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class CheckReferralEndpointTests : IDisposable
{
    private readonly ReferralCheckTestFactory _factory = new();
    private readonly HttpClient _client;

    public CheckReferralEndpointTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PostCheckReferral_OmittedOrWhitespaceCorrelationId_GeneratesGuid(string? correlationId)
    {
        _factory.ChatHandler = (_, _, _) => Task.FromResult(CreateLlmResponse(
            clinicalQuestion: true,
            symptomHistory: true,
            currentMedications: true,
            relevantDiagnostics: true));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67-year-old man with 3 months exertional chest pain. On aspirin 75mg. ECG NAD. Please evaluate for CAD.",
                correlationId
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var returnedId = root.GetProperty("correlationId").GetString();

        Assert.False(string.IsNullOrWhiteSpace(returnedId));
        Assert.True(Guid.TryParse(returnedId, out _));
    }

    [Fact]
    public async Task PostCheckReferral_AllCriteriaSatisfiedInText_ReturnsCompleteWithOrderedCriteriaAndStringEnums()
    {
        _factory.ChatHandler = (_, options, _) =>
        {
            Assert.IsType<ChatResponseFormatJson>(options?.ResponseFormat);
            return Task.FromResult(CreateLlmResponse(
                clinicalQuestion: true,
                symptomHistory: true,
                currentMedications: true,
                relevantDiagnostics: true));
        };

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67-year-old man with 3 months exertional chest pain. No regular medications. ECG NAD. Question: CAD workup?",
                correlationId = "corr-complete-001"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("corr-complete-001", root.GetProperty("correlationId").GetString());
        Assert.Equal("Complete", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("degradedReason").ValueKind);
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal(4, criteria.Count);
        Assert.Equal(
            ["ClinicalQuestion", "SymptomHistory", "CurrentMedications", "RelevantDiagnostics"],
            criteria.Select(c => c.GetProperty("criterion").GetString()!).ToArray());

        foreach (var item in criteria)
        {
            Assert.Equal("Satisfied", item.GetProperty("status").GetString());
            Assert.Equal("ReferralText", item.GetProperty("source").GetString());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("reason").GetString()));
        }
    }

    [Fact]
    public async Task PostCheckReferral_MissingCriteriaInTextWithEmptyFhir_ReturnsIncompleteWithAccurateMissingCount()
    {
        _factory.ChatHandler = (_, _, _) => Task.FromResult(CreateLlmResponse(
            clinicalQuestion: false,
            symptomHistory: true,
            currentMedications: false,
            relevantDiagnostics: false));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess.",
                correlationId = "corr-incomplete-001"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("corr-incomplete-001", root.GetProperty("correlationId").GetString());
        Assert.Equal("Incomplete", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("degradedReason").ValueKind);
        Assert.Equal(3, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("Missing", criteria[0].GetProperty("status").GetString());
        Assert.Equal("None", criteria[0].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[1].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[1].GetProperty("source").GetString());
        Assert.Equal("Missing", criteria[2].GetProperty("status").GetString());
        Assert.Equal("None", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Missing", criteria[3].GetProperty("status").GetString());
        Assert.Equal("None", criteria[3].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmThrowsException_ReturnsDegradedWithNotEvaluatedCriteria()
    {
        _factory.ChatHandler = (_, _, _) =>
            Task.FromException<ChatResponse>(new HttpRequestException("Connection refused to model runner"));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67-year-old man with chest pain on exertion for 3 months. Please assess.",
                correlationId = "corr-llm-ex-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("corr-llm-ex-1", root.GetProperty("correlationId").GetString());
        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("degradedReason").GetString()));
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal(4, criteria.Count);
        foreach (var item in criteria)
        {
            Assert.Equal("NotEvaluated", item.GetProperty("status").GetString());
            Assert.Equal("None", item.GetProperty("source").GetString());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("reason").GetString()));
        }
    }

    [Fact]
    public async Task PostCheckReferral_LlmTimesOutWithActiveFhirMeds_PreservesFhirAndMarksRemainingNotEvaluated()
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
            {
                var medsPayload = new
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
                                status = "active",
                                medicationCodeableConcept = new { text = "Atorvastatin 40 mg daily" }
                            }
                        }
                    }
                };
                return Task.FromResult(ReferralCheckTestFactory.JsonResponse(medsPayload));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        _factory.ChatHandler = (_, _, _) =>
            Task.FromException<ChatResponse>(new TaskCanceledException("The request timed out."));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67-year-old man with chest pain on exertion for 3 months. Question: CAD?",
                correlationId = "corr-llm-timeout-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("degradedReason").GetString()));
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("NotEvaluated", criteria[0].GetProperty("status").GetString());
        Assert.Equal("None", criteria[0].GetProperty("source").GetString());
        Assert.Equal("NotEvaluated", criteria[1].GetProperty("status").GetString());
        Assert.Equal("None", criteria[1].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("Fhir", criteria[2].GetProperty("source").GetString());
        Assert.Equal("NotEvaluated", criteria[3].GetProperty("status").GetString());
        Assert.Equal("None", criteria[3].GetProperty("source").GetString());
    }

    [Theory]
    [InlineData("{not valid json")]
    [InlineData("Sure, the referral looks incomplete.")]
    [InlineData("{}")]
    [InlineData("""{"criteria":null}""")]
    public async Task PostCheckReferral_LlmReturnsMalformedOrSchemaInvalidJson_ReturnsDegradedWithJsonParseReason(
        string rawAssistantContent)
    {
        _factory.ChatHandler = (_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawAssistantContent)));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67-year-old man with chest pain on exertion for 3 months. Please assess.",
                correlationId = "corr-llm-bad-json"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        var degradedReason = root.GetProperty("degradedReason").GetString();
        Assert.False(string.IsNullOrWhiteSpace(degradedReason));
        Assert.Contains("json", degradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal(4, criteria.Count);
        foreach (var item in criteria)
        {
            Assert.Equal("NotEvaluated", item.GetProperty("status").GetString());
            Assert.Equal("None", item.GetProperty("source").GetString());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("reason").GetString()));
        }
    }

    [Fact]
    public async Task PostCheckReferral_FullFhirFailure_ReturnsDegradedAndEvaluatesAllCriteriaViaLlm()
    {
        _factory.FhirHandler = (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        _factory.ChatHandler = (_, _, _) => Task.FromResult(CreateLlmResponse(
            clinicalQuestion: true,
            symptomHistory: true,
            currentMedications: true,
            relevantDiagnostics: false));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-and-ecg",
                referralText = "67yo man with 3m exertional chest pain. No regular medications. Question: evaluate CAD?",
                correlationId = "corr-fhir-full-fail"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("degradedReason").GetString()));
        Assert.Equal(1, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("Satisfied", criteria[0].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[0].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[1].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[1].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Missing", criteria[3].GetProperty("status").GetString());
        Assert.Equal("None", criteria[3].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_PartialFhirFailureObservationFails_PreservesActiveMedsAndDefersDiagnosticsToLlm()
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
            {
                var medsPayload = new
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
                                status = "active",
                                medicationCodeableConcept = new { text = "Bisoprolol 5 mg daily" }
                            }
                        }
                    }
                };
                return Task.FromResult(ReferralCheckTestFactory.JsonResponse(medsPayload));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        };

        // LLM says CurrentMedications=false to prove FHIR precedence still holds during partial failure,
        // while RelevantDiagnostics=true from ReferralText shorthand ("ECG NAD").
        _factory.ChatHandler = (_, _, _) => Task.FromResult(CreateLlmResponse(
            clinicalQuestion: true,
            symptomHistory: true,
            currentMedications: false,
            relevantDiagnostics: true));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67yo man with 3m exertional chest pain. ECG NAD. Question: CAD workup?",
                correlationId = "corr-fhir-partial-obs-fail"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("degradedReason").GetString()));
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("Fhir", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[3].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[3].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_PartialFhirFailureMedicationTimesOut_PreservesDiagnosticsAndDefersMedsToLlm()
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
            {
                return Task.FromException<HttpResponseMessage>(new TaskCanceledException("FHIR medication timeout"));
            }

            var obsPayload = new
            {
                resourceType = "Bundle",
                type = "searchset",
                entry = new[]
                {
                    new
                    {
                        resource = new
                        {
                            resourceType = "Observation",
                            id = "obs-1",
                            status = "final",
                            code = new
                            {
                                coding = new[]
                                {
                                    new { system = "http://loinc.org", code = "11524-6", display = "ECG" }
                                }
                            },
                            effectiveDateTime = _factory.UtcNow.AddDays(-10).ToString("O"),
                            valueString = "Normal sinus rhythm"
                        }
                    }
                }
            };
            return Task.FromResult(ReferralCheckTestFactory.JsonResponse(obsPayload));
        };

        _factory.ChatHandler = (_, _, _) => Task.FromResult(CreateLlmResponse(
            clinicalQuestion: true,
            symptomHistory: true,
            currentMedications: false,
            relevantDiagnostics: false));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-recent-diag-only",
                referralText = "67yo man with 3m exertional chest pain. Question: evaluate CAD?",
                correlationId = "corr-fhir-partial-med-timeout"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("degradedReason").GetString()));
        Assert.Equal(1, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("Missing", criteria[2].GetProperty("status").GetString());
        Assert.Equal("None", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Satisfied", criteria[3].GetProperty("status").GetString());
        Assert.Equal("Fhir", criteria[3].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_CombinedFhirAndLlmFailure_ReturnsDegradedWithAllNotEvaluatedAndCombinedReason()
    {
        _factory.FhirHandler = (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        _factory.ChatHandler = (_, _, _) =>
            Task.FromException<ChatResponse>(new HttpRequestException("Model runner unreachable"));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-and-ecg",
                referralText = "67yo man with 3m exertional chest pain. Question: evaluate CAD?",
                correlationId = "corr-combined-fail"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("corr-combined-fail", root.GetProperty("correlationId").GetString());
        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var degradedReason = root.GetProperty("degradedReason").GetString();
        Assert.False(string.IsNullOrWhiteSpace(degradedReason));
        Assert.Contains("fhir", degradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ai", degradedReason, StringComparison.OrdinalIgnoreCase);

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal(4, criteria.Count);
        foreach (var item in criteria)
        {
            Assert.Equal("NotEvaluated", item.GetProperty("status").GetString());
            Assert.Equal("None", item.GetProperty("source").GetString());
            Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("reason").GetString()));
        }
    }

    private static ChatResponse CreateLlmResponse(
        bool clinicalQuestion,
        bool symptomHistory,
        bool currentMedications,
        bool relevantDiagnostics)
    {
        var payload = new
        {
            criteria = new[]
            {
                new { criterion = "ClinicalQuestion", satisfied = clinicalQuestion, reason = clinicalQuestion ? "Clear specialist question." : "Generic sign-off only." },
                new { criterion = "SymptomHistory", satisfied = symptomHistory, reason = symptomHistory ? "Onset, duration, and character present." : "Missing symptom details." },
                new { criterion = "CurrentMedications", satisfied = currentMedications, reason = currentMedications ? "Medications documented." : "No medications documented." },
                new { criterion = "RelevantDiagnostics", satisfied = relevantDiagnostics, reason = relevantDiagnostics ? "Diagnostics documented." : "No diagnostics documented." }
            }
        };

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(payload)));
    }
}
