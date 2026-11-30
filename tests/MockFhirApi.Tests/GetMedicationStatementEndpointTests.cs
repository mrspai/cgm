using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace MockFhirApi.Tests;

public sealed class GetMedicationStatementEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetMedicationStatements_UnknownPatient_ReturnsEmptyFhirBundle()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/fhir/MedicationStatement?patient=pat-unknown-999", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Bundle", root.GetProperty("resourceType").GetString());
        Assert.Equal("searchset", root.GetProperty("type").GetString());
        Assert.Equal(0, root.GetProperty("entry").GetArrayLength());
    }

    [Theory]
    [InlineData("pat-empty")]
    [InlineData("pat-recent-diag-only")]
    [InlineData("pat-stale-and-noncardiac")]
    public async Task GetMedicationStatements_PatientsWithoutMedications_ReturnEmptyFhirBundle(string patientId)
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync($"/fhir/MedicationStatement?patient={patientId}", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Bundle", root.GetProperty("resourceType").GetString());
        Assert.Equal("searchset", root.GetProperty("type").GetString());
        Assert.Equal(0, root.GetProperty("entry").GetArrayLength());
    }

    [Theory]
    [InlineData("pat-active-meds-and-ecg", new[] { "Atorvastatin 40 mg daily", "Bisoprolol 5 mg daily" })]
    [InlineData("pat-active-meds-only", new[] { "Aspirin 75 mg daily", "Ramipril 5 mg daily" })]
    public async Task GetMedicationStatements_PatientsWithActiveMeds_ReturnExpectedActiveResources(
        string patientId,
        string[] expectedMedications)
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync($"/fhir/MedicationStatement?patient={patientId}", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var entries = doc.RootElement.GetProperty("entry").EnumerateArray().ToList();

        Assert.Equal(expectedMedications.Length, entries.Count);

        var actual = entries
            .Select(e => e.GetProperty("resource"))
            .Select(r =>
            {
                Assert.Equal("MedicationStatement", r.GetProperty("resourceType").GetString());
                Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("id").GetString()));
                Assert.Equal("active", r.GetProperty("status").GetString());
                return r.GetProperty("medicationCodeableConcept").GetProperty("text").GetString()!;
            })
            .ToArray();

        Assert.Equal(expectedMedications, actual);
    }

    [Fact]
    public async Task GetMedicationStatements_StoppedMedsOnlyPatient_ReturnsOnlyNonActiveStatuses()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/fhir/MedicationStatement?patient=pat-stopped-meds-only", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var entries = doc.RootElement.GetProperty("entry").EnumerateArray().ToList();

        var statuses = entries
            .Select(e => e.GetProperty("resource"))
            .Select(r =>
            {
                Assert.Equal("MedicationStatement", r.GetProperty("resourceType").GetString());
                Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("id").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(
                    r.GetProperty("medicationCodeableConcept").GetProperty("text").GetString()));
                return r.GetProperty("status").GetString()!;
            })
            .ToArray();

        Assert.Equal(["stopped", "completed", "entered-in-error"], statuses);
    }
}
