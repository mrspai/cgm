using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class LlmCompletenessEvaluatorTests : IDisposable
{
    private readonly ReferralCheckTestFactory _factory = new();
    private readonly HttpClient _client;

    public LlmCompletenessEvaluatorTests()
    {
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData("""{"criteria":[]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Clear question."}]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"}]}""")]
    [InlineData("""{"criteria":[{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q1"},{"criterion":"ClinicalQuestion","satisfied":false,"reason":"Q2"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    [InlineData("""{"criteria":[null,{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    [InlineData("""{"criteria":[{"criterion":99,"satisfied":true,"reason":"Invalid enum"},{"criterion":"ClinicalQuestion","satisfied":true,"reason":"Q"},{"criterion":"SymptomHistory","satisfied":true,"reason":"S"},{"criterion":"CurrentMedications","satisfied":true,"reason":"M"},{"criterion":"RelevantDiagnostics","satisfied":true,"reason":"D"}]}""")]
    public async Task PostCheckReferral_LlmReturnsEmptyPartialDuplicateOrInvalidCriteria_ReturnsDegradedWithNotEvaluated(
        string rawAssistantJson)
    {
        _factory.ChatHandler = (_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawAssistantJson)));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
                correlationId = "corr-llm-incomplete-criteria"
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
    public async Task PostCheckReferral_LlmOmitsDeferredCriterionWhileFhirSatisfiedMeds_PreservesFhirAndMarksRemainingNotEvaluated()
    {
        _factory.FhirHandler = (req, _) =>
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
                                status = "active",
                                medicationCodeableConcept = new { text = "Atorvastatin 40 mg daily" }
                            }
                        }
                    }
                };
                return Task.FromResult(ReferralCheckTestFactory.JsonResponse(meds));
            }

            return Task.FromResult(ReferralCheckTestFactory.EmptyBundleResponse(req));
        };

        // Omits RelevantDiagnostics even though it was deferred to the LLM.
        var partialJson = JsonSerializer.Serialize(new
        {
            criteria = new[]
            {
                new { criterion = "ClinicalQuestion", satisfied = true, reason = "Clear question." },
                new { criterion = "SymptomHistory", satisfied = true, reason = "Clear history." }
            }
        });

        _factory.ChatHandler = (_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, partialJson)));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
                correlationId = "corr-llm-partial-with-fhir"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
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
    [InlineData("{not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"criteria":null}""")]
    public async Task PostCheckReferral_LlmReturnsMalformedOrNullCriteriaJson_ReturnsDegradedWithJsonParseReason(
        string rawAssistantJson)
    {
        _factory.ChatHandler = (_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, rawAssistantJson)));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo man with 3 months exertional chest pain. Question: evaluate CAD?",
                correlationId = "corr-llm-malformed"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Degraded", root.GetProperty("status").GetString());
        Assert.Contains("json", root.GetProperty("degradedReason").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, root.GetProperty("missingCount").GetInt32());
        Assert.All(
            root.GetProperty("criteria").EnumerateArray(),
            item =>
            {
                Assert.Equal("NotEvaluated", item.GetProperty("status").GetString());
                Assert.Equal("None", item.GetProperty("source").GetString());
            });
    }

    [Fact]
    public async Task PostCheckReferral_LlmReturnsOutOfOrderCriteriaAndBlankReasons_MapsOrderedOutcomesAndFallbackReasons()
    {
        var payload = JsonSerializer.Serialize(new
        {
            criteria = new[]
            {
                new { criterion = "RelevantDiagnostics", satisfied = false, reason = "   " },
                new { criterion = "CurrentMedications", satisfied = true, reason = "   " },
                new { criterion = "SymptomHistory", satisfied = false, reason = "  Missing symptom duration.  " },
                new { criterion = "ClinicalQuestion", satisfied = true, reason = "  Specific CAD evaluation requested.  " }
            }
        });

        _factory.ChatHandler = (_, _, _) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, payload)));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-empty",
                referralText = "67yo man. No regular meds. Requesting CAD workup.",
                correlationId = "corr-llm-mapping"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Incomplete", root.GetProperty("status").GetString());
        Assert.Equal(2, root.GetProperty("missingCount").GetInt32());

        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();
        Assert.Equal(
            ["ClinicalQuestion", "SymptomHistory", "CurrentMedications", "RelevantDiagnostics"],
            criteria.Select(c => c.GetProperty("criterion").GetString()!).ToArray());

        Assert.Equal("Satisfied", criteria[0].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[0].GetProperty("source").GetString());
        Assert.Equal("Specific CAD evaluation requested.", criteria[0].GetProperty("reason").GetString());

        Assert.Equal("Missing", criteria[1].GetProperty("status").GetString());
        Assert.Equal("None", criteria[1].GetProperty("source").GetString());
        Assert.Equal("Missing symptom duration.", criteria[1].GetProperty("reason").GetString());

        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("ReferralText", criteria[2].GetProperty("source").GetString());
        Assert.False(string.IsNullOrWhiteSpace(criteria[2].GetProperty("reason").GetString()));

        Assert.Equal("Missing", criteria[3].GetProperty("status").GetString());
        Assert.Equal("None", criteria[3].GetProperty("source").GetString());
        Assert.False(string.IsNullOrWhiteSpace(criteria[3].GetProperty("reason").GetString()));
    }
}
