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
