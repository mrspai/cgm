using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ReferralCheck.Api.Features.CheckReferral;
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

    [Fact]
    public async Task PostCheckReferral_InvalidRequest_ReturnsBadRequestProblemDetails()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new { patientId = "", referralText = "" },
            ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal(400, doc.RootElement.GetProperty("status").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("errors", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PostCheckReferral_OmittedOrWhitespaceCorrelationId_GeneratesGuid(string? correlationId)
    {
        SetupChatResponse(CreateLlmResponse(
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
        var returnedId = doc.RootElement.GetProperty("correlationId").GetString();

        Assert.False(string.IsNullOrWhiteSpace(returnedId));
        Assert.True(Guid.TryParse(returnedId, out _));
    }

    [Fact]
    public async Task PostCheckReferral_AllCriteriaSatisfiedInText_ReturnsCompleteWithOrderedCriteriaAndStringEnums()
    {
        SetupChatResponse(CreateLlmResponse(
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
        SetupChatResponse(CreateLlmResponse(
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
    public async Task PostCheckReferral_ActiveFhirMedication_CannotBeOverriddenByAdversarialLlm()
    {
        SetupFhirEvidence(new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(
                true,
                [new MedicationStatementDto("med-1", "active")],
                false),
            Observations: new FhirEndpointOutcome<ObservationDto>(true, [], false)));

        // Adversarial LLM marks CurrentMedications=false; FHIR evidence must still win.
        SetupChatResponse(CreateLlmResponse(
            clinicalQuestion: true,
            symptomHistory: true,
            currentMedications: false,
            relevantDiagnostics: false));

        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new
            {
                patientId = "pat-active-meds-only",
                referralText = "67yo chest pain 3m on exertion. Question: CAD workup?",
                correlationId = "corr-fhir-precedence"
            },
            ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var criteria = root.GetProperty("criteria").EnumerateArray().ToList();

        Assert.Equal("Incomplete", root.GetProperty("status").GetString());
        Assert.Equal(1, root.GetProperty("missingCount").GetInt32());
        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("Fhir", criteria[2].GetProperty("source").GetString());
        Assert.Equal("Missing", criteria[3].GetProperty("status").GetString());
        Assert.Equal("None", criteria[3].GetProperty("source").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_LlmFailsWithActiveFhirMeds_PreservesFhirAndMarksRemainingNotEvaluated()
    {
        SetupFhirEvidence(new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(
                true,
                [new MedicationStatementDto("med-1", "active")],
                false),
            Observations: new FhirEndpointOutcome<ObservationDto>(true, [], false)));

        _factory.ChatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new TaskCanceledException("The request timed out."));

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
        Assert.Equal("NotEvaluated", criteria[1].GetProperty("status").GetString());
        Assert.Equal("Satisfied", criteria[2].GetProperty("status").GetString());
        Assert.Equal("Fhir", criteria[2].GetProperty("source").GetString());
        Assert.Equal("NotEvaluated", criteria[3].GetProperty("status").GetString());
    }

    [Fact]
    public async Task PostCheckReferral_PartialFhirFailure_PreservesSurvivingFhirAndDefersFailedCriterionToLlm()
    {
        SetupFhirEvidence(new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(
                true,
                [new MedicationStatementDto("med-1", "active")],
                false),
            Observations: new FhirEndpointOutcome<ObservationDto>(false, [], false)));

        SetupChatResponse(CreateLlmResponse(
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
    public async Task PostCheckReferral_CombinedFhirAndLlmFailure_ReturnsDegradedWithAllNotEvaluatedAndCombinedReason()
    {
        SetupFhirEvidence(new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(false, [], false),
            Observations: new FhirEndpointOutcome<ObservationDto>(false, [], false)));

        _factory.ChatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Model runner unreachable"));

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

    private void SetupFhirEvidence(FhirPatientEvidence evidence) =>
        _factory.FhirClient.GetPatientEvidenceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(evidence);

    private void SetupChatResponse(ChatResponse response) =>
        _factory.ChatClient.GetResponseAsync(
                Arg.Any<IEnumerable<ChatMessage>>(),
                Arg.Any<ChatOptions?>(),
                Arg.Any<CancellationToken>())
            .Returns(response);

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
