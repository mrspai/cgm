using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MockFhirApi.Tests;

public sealed class GetObservationEndpointTests : IClassFixture<WebApplicationFactory<Program>>, IDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly WebApplicationFactory<Program> _customFactory;
    private readonly HttpClient _client;

    public GetObservationEndpointTests(WebApplicationFactory<Program> factory)
    {
        _customFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedUtcNow));
            });
        });

        _client = _customFactory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _customFactory.Dispose();
    }

    [Fact]
    public async Task GetObservations_UnknownPatient_ReturnsEmptyFhirBundle()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/fhir/Observation?patient=pat-unknown-999", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        Assert.Equal("Bundle", root.GetProperty("resourceType").GetString());
        Assert.Equal("searchset", root.GetProperty("type").GetString());
        Assert.Equal(0, root.GetProperty("entry").GetArrayLength());
    }

    [Theory]
    [InlineData("pat-empty")]
    [InlineData("pat-active-meds-only")]
    [InlineData("pat-stopped-meds-only")]
    public async Task GetObservations_PatientsWithoutObservations_ReturnEmptyFhirBundle(string patientId)
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync($"/fhir/Observation?patient={patientId}", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal(0, doc.RootElement.GetProperty("entry").GetArrayLength());
    }

    [Fact]
    public async Task GetObservations_ActiveMedsAndEcgPatient_ReturnsRecentFinalEcgAndBp()
    {
        var observations = await GetObservationsAsync("pat-active-meds-and-ecg");

        Assert.Collection(
            observations,
            ecg =>
            {
                AssertObservationShape(ecg, "final", "11524-6", new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero));
            },
            bp =>
            {
                AssertObservationShape(bp, "final", "85354-9", new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero));
            });
    }

    [Fact]
    public async Task GetObservations_RecentDiagOnlyPatient_ReturnsRecentFinalEcgAndTroponin()
    {
        var observations = await GetObservationsAsync("pat-recent-diag-only");

        Assert.Collection(
            observations,
            ecg =>
            {
                AssertObservationShape(ecg, "final", "11524-6", new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));
            },
            troponin =>
            {
                AssertObservationShape(troponin, "final", "6598-7", new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));
            });
    }

    [Fact]
    public async Task GetObservations_StaleAndNoncardiacPatient_ReturnsStaleNonCardiacAndEnteredInErrorRecords()
    {
        var observations = await GetObservationsAsync("pat-stale-and-noncardiac");

        Assert.Collection(
            observations,
            staleEcg =>
            {
                AssertObservationShape(staleEcg, "final", "11524-6", new DateTimeOffset(2026, 4, 4, 10, 0, 0, TimeSpan.Zero));
            },
            bodyHeight =>
            {
                AssertObservationShape(bodyHeight, "final", "8302-2", new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero));
            },
            errorBp =>
            {
                AssertObservationShape(errorBp, "entered-in-error", "85354-9", new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
            });
    }

    private async Task<List<JsonElement>> GetObservationsAsync(string patientId)
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync($"/fhir/Observation?patient={patientId}", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("Bundle", doc.RootElement.GetProperty("resourceType").GetString());
        Assert.Equal("searchset", doc.RootElement.GetProperty("type").GetString());

        return doc.RootElement
            .GetProperty("entry")
            .EnumerateArray()
            .Select(e => e.GetProperty("resource").Clone())
            .ToList();
    }

    private static void AssertObservationShape(
        JsonElement resource,
        string expectedStatus,
        string expectedLoincCode,
        DateTimeOffset expectedEffectiveDateTime)
    {
        Assert.Equal("Observation", resource.GetProperty("resourceType").GetString());
        Assert.False(string.IsNullOrWhiteSpace(resource.GetProperty("id").GetString()));
        Assert.Equal(expectedStatus, resource.GetProperty("status").GetString());

        var coding = resource.GetProperty("code").GetProperty("coding")[0];
        Assert.Equal("http://loinc.org", coding.GetProperty("system").GetString());
        Assert.Equal(expectedLoincCode, coding.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(coding.GetProperty("display").GetString()));

        var effectiveDateTime = DateTimeOffset.Parse(
            resource.GetProperty("effectiveDateTime").GetString()!,
            CultureInfo.InvariantCulture);
        Assert.Equal(expectedEffectiveDateTime, effectiveDateTime);

        Assert.False(string.IsNullOrWhiteSpace(resource.GetProperty("valueString").GetString()));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
