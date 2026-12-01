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

    [Fact]
    public async Task GetMedicationStatements_KnownPatient_ReturnsSerializedFhirBundle()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/fhir/MedicationStatement?patient=pat-active-meds-and-ecg", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var entries = doc.RootElement.GetProperty("entry").EnumerateArray().ToList();

        Assert.Equal(2, entries.Count);
        var first = entries[0].GetProperty("resource");
        Assert.Equal("MedicationStatement", first.GetProperty("resourceType").GetString());
        Assert.Equal("active", first.GetProperty("status").GetString());
        Assert.Equal("Atorvastatin 40 mg daily", first.GetProperty("medicationCodeableConcept").GetProperty("text").GetString());
    }
}
