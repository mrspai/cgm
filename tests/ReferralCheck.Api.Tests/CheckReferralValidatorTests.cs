using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class CheckReferralValidatorTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("", "67-year-old man with chest pain on exertion for 3 months.")]
    [InlineData("   ", "67-year-old man with chest pain on exertion for 3 months.")]
    [InlineData(null, "67-year-old man with chest pain on exertion for 3 months.")]
    [InlineData("pat-empty", "")]
    [InlineData("pat-empty", "   ")]
    [InlineData("pat-empty", null)]
    public async Task PostCheckReferral_MissingOrEmptyRequiredFields_ReturnsBadRequestProblemDetails(
        string? patientId,
        string? referralText)
    {
        var ct = TestContext.Current.CancellationToken;
        var response = await _client.PostAsJsonAsync(
            "/api/referrals/check",
            new { patientId, referralText },
            ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.True(root.TryGetProperty("errors", out _));
    }
}
