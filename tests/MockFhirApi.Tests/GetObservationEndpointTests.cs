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

    [Fact]
    public async Task GetObservations_KnownPatient_ReturnsSerializedFhirBundleUsingTimeProvider()
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/fhir/Observation?patient=pat-active-meds-and-ecg", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var entries = doc.RootElement.GetProperty("entry").EnumerateArray().ToList();

        Assert.Equal(2, entries.Count);
        var ecg = entries[0].GetProperty("resource");
        Assert.Equal("Observation", ecg.GetProperty("resourceType").GetString());
        Assert.Equal("final", ecg.GetProperty("status").GetString());
        Assert.Equal("11524-6", ecg.GetProperty("code").GetProperty("coding")[0].GetProperty("code").GetString());
        Assert.Equal(
            new DateTimeOffset(2026, 11, 16, 10, 0, 0, TimeSpan.Zero),
            DateTimeOffset.Parse(ecg.GetProperty("effectiveDateTime").GetString()!, CultureInfo.InvariantCulture));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
