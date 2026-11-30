using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class FhirCompletenessEvaluatorTests : IDisposable
{
    private readonly ReferralCheckTestFactory _factory = new();
    private readonly HttpClient _client;

    public FhirCompletenessEvaluatorTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task PostCheckReferral_ActiveFhirMedication_SatisfiesCurrentMedicationsFromFhirAndCannotBeOverriddenByLlm()
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
            {
                return Task.FromResult(MedicationBundle(("med-1", "Active", "Atorvastatin 40 mg daily")));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        // Adversarial LLM attempts to mark everything missing, including CurrentMedications.
        _factory.ChatHandler = (_, _, _) => Task.FromResult(LlmResponse(
            ("ClinicalQuestion", true, "Question present."),
            ("SymptomHistory", true, "History present."),
            ("CurrentMedications", false, "No meds in text."),
            ("RelevantDiagnostics", false, "No diagnostics in text.")));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67yo chest pain 3m on exertion. Question: CAD workup?",
                correlationId = "corr-fhir-med-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();

        Assert.Equal("Incomplete", root.GetProperty("status").GetString());
        Assert.Equal(1, root.GetProperty("missingCount").GetInt32());

        var meds = criteria[2];
        Assert.Equal("CurrentMedications", meds.GetProperty("criterion").GetString());
        Assert.Equal("Satisfied", meds.GetProperty("status").GetString());
        Assert.Equal("Fhir", meds.GetProperty("source").GetString());

        var diag = criteria[3];
        Assert.Equal("RelevantDiagnostics", diag.GetProperty("criterion").GetString());
        Assert.Equal("Missing", diag.GetProperty("status").GetString());
        Assert.Equal("None", diag.GetProperty("source").GetString());
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("completed")]
    [InlineData("entered-in-error")]
    public async Task PostCheckReferral_NonActiveFhirMedication_DefersToLlm(string status)
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/MedicationStatement")
            {
                return Task.FromResult(MedicationBundle(("med-1", status, "Aspirin 75 mg daily")));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        _factory.ChatHandler = (_, _, _) => Task.FromResult(LlmResponse(
            ("ClinicalQuestion", true, "Question present."),
            ("SymptomHistory", true, "History present."),
            ("CurrentMedications", true, "Explicit negation in text."),
            ("RelevantDiagnostics", true, "ECG NAD in text.")));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-stopped-meds-only",
                referralText = "67yo exertional chest pain 3m. No regular medications. ECG NAD. Question: CAD?",
                correlationId = "corr-fhir-med-inactive"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var meds = doc.RootElement.GetProperty("criteria")[2];
        Assert.Equal("Satisfied", meds.GetProperty("status").GetString());
        Assert.Equal("ReferralText", meds.GetProperty("source").GetString());
    }

    [Theory]
    [InlineData("final", "http://loinc.org", "11524-6", 0, true)]
    [InlineData("amended", "http://loinc.org", "85354-9", -180, true)]
    [InlineData("Corrected", "http://loinc.org", "6598-7", -14, true)]
    [InlineData("final", "http://loinc.org", "10839-9", -1, true)]
    [InlineData("final", "http://loinc.org", "33762-6", -1, true)]
    [InlineData("final", "http://loinc.org", "57698-3", -1, true)]
    [InlineData("final", "http://loinc.org", "13457-7", -1, true)]
    [InlineData("final", "http://loinc.org", "718-7", -1, true)]
    [InlineData("final", "http://loinc.org", "2160-0", -1, true)]
    [InlineData("entered-in-error", "http://loinc.org", "11524-6", -5, false)]
    [InlineData("preliminary", "http://loinc.org", "11524-6", -5, false)]
    [InlineData("final", "http://loinc.org", "8302-2", -7, false)]
    [InlineData("final", "http://snomed.info/sct", "11524-6", -7, false)]
    [InlineData("final", "http://loinc.org", "11524-6", -181, false)]
    [InlineData("final", "http://loinc.org", "11524-6", 1, false)]
    public async Task PostCheckReferral_ObservationStatusLoincAndWindow_EvaluatesQualifyingRules(
        string status,
        string system,
        string loincCode,
        int offsetDays,
        bool expectedFhirSatisfied)
    {
        var effective = _factory.UtcNow.AddDays(offsetDays);

        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/Observation")
            {
                return Task.FromResult(ObservationBundle(
                    ("obs-1", status, system, loincCode, effective.ToString("O"))));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        _factory.ChatHandler = (_, _, _) => Task.FromResult(LlmResponse(
            ("ClinicalQuestion", true, "Question present."),
            ("SymptomHistory", true, "History present."),
            ("CurrentMedications", false, "No meds."),
            ("RelevantDiagnostics", false, "No diagnostics in text.")));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-obs-test",
                referralText = "67yo exertional chest pain 3m. Question: evaluate CAD.",
                correlationId = "corr-obs-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var diag = doc.RootElement.GetProperty("criteria")[3];

        Assert.Equal("RelevantDiagnostics", diag.GetProperty("criterion").GetString());
        Assert.Equal(expectedFhirSatisfied ? "Satisfied" : "Missing", diag.GetProperty("status").GetString());
        Assert.Equal(expectedFhirSatisfied ? "Fhir" : "None", diag.GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_UnparseableObservationEffectiveDateTime_DefersToLlm()
    {
        _factory.FhirHandler = (req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/fhir/Observation")
            {
                return Task.FromResult(ObservationBundle(
                    ("obs-bad-date", "final", "http://loinc.org", "11524-6", "not-a-date")));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        _factory.ChatHandler = (_, _, _) => Task.FromResult(LlmResponse(
            ("ClinicalQuestion", true, "Question present."),
            ("SymptomHistory", true, "History present."),
            ("CurrentMedications", true, "No regular meds."),
            ("RelevantDiagnostics", false, "No diagnostics in text.")));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-bad-date",
                referralText = "67yo exertional chest pain 3m. No regular meds. Question: evaluate CAD.",
                correlationId = "corr-obs-bad-date"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var diag = doc.RootElement.GetProperty("criteria")[3];

        Assert.Equal("Missing", diag.GetProperty("status").GetString());
        Assert.Equal("None", diag.GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_BothFhirCriteriaSatisfied_CallsFhirEndpointsAndReturnsComplete()
    {
        var requestedPaths = new List<string>();
        var gate = new SemaphoreSlim(0, 2);
        var arrived = 0;

        _factory.FhirHandler = async (req, ct) =>
        {
            lock (requestedPaths)
            {
                requestedPaths.Add(req.RequestUri!.PathAndQuery);
            }

            // Prove MedicationStatement and Observation execute concurrently via Task.WhenAll.
            if (Interlocked.Increment(ref arrived) == 2)
            {
                gate.Release(2);
            }

            var bothArrived = await gate.WaitAsync(TimeSpan.FromSeconds(2), ct);
            Assert.True(bothArrived, "Expected FHIR MedicationStatement and Observation requests to run in parallel.");

            return req.RequestUri.AbsolutePath == "/fhir/MedicationStatement"
                ? MedicationBundle(("med-1", "active", "Bisoprolol 5 mg daily"))
                : ObservationBundle(("obs-1", "final", "http://loinc.org", "11524-6", _factory.UtcNow.AddDays(-14).ToString("O")));
        };

        _factory.ChatHandler = (_, _, _) => Task.FromResult(LlmResponse(
            ("ClinicalQuestion", true, "Clear question."),
            ("SymptomHistory", true, "Clear history.")));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-and-ecg",
                referralText = "67yo man with 3m exertional chest pain. Question: rule out angina?",
                correlationId = "corr-parallel-1"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, requestedPaths.Count);
        Assert.Contains("/fhir/MedicationStatement?patient=pat-active-meds-and-ecg", requestedPaths);
        Assert.Contains("/fhir/Observation?patient=pat-active-meds-and-ecg", requestedPaths);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        Assert.Equal("Complete", root.GetProperty("status").GetString());
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal("ReferralText", criteria[0].GetProperty("source").GetString());
        Assert.Equal("ReferralText", criteria[1].GetProperty("source").GetString());
        Assert.Equal("Fhir", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Fhir", criteria[3].GetProperty("source").GetString());
    }

    private static HttpResponseMessage MedicationBundle(params (string Id, string Status, string Text)[] items)
    {
        var payload = new
        {
            resourceType = "Bundle",
            type = "searchset",
            entry = items.Select(m => new
            {
                resource = new
                {
                    resourceType = "MedicationStatement",
                    id = m.Id,
                    status = m.Status,
                    medicationCodeableConcept = new { text = m.Text }
                }
            }).ToArray()
        };

        return ReferralCheckTestFactory.JsonResponse(payload);
    }

    private static HttpResponseMessage ObservationBundle(
        params (string Id, string Status, string System, string Code, string EffectiveDateTime)[] items)
    {
        var payload = new
        {
            resourceType = "Bundle",
            type = "searchset",
            entry = items.Select(o => new
            {
                resource = new
                {
                    resourceType = "Observation",
                    id = o.Id,
                    status = o.Status,
                    code = new
                    {
                        coding = new[]
                        {
                            new
                            {
                                system = o.System,
                                code = o.Code,
                                display = "Test observation"
                            }
                        }
                    },
                    effectiveDateTime = o.EffectiveDateTime,
                    valueString = "Normal"
                }
            }).ToArray()
        };

        return ReferralCheckTestFactory.JsonResponse(payload);
    }

    private static ChatResponse LlmResponse(params (string Criterion, bool Satisfied, string Reason)[] items)
    {
        var payload = new
        {
            criteria = items.Select(i => new
            {
                criterion = i.Criterion,
                satisfied = i.Satisfied,
                reason = i.Reason
            }).ToArray()
        };

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(payload)));
    }
}
