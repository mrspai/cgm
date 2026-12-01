using ReferralCheck.Api.Features.CheckReferral;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class CheckReferralValidatorTests
{
    private readonly CheckReferralValidator _validator = new();

    [Fact]
    public async Task ValidateAsync_ValidRequest_Succeeds()
    {
        var request = new CheckReferralRequest(
            "pat-empty",
            "67-year-old man with chest pain on exertion for 3 months.",
            "corr-1");

        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "67-year-old man with chest pain on exertion for 3 months.", nameof(CheckReferralRequest.PatientId))]
    [InlineData("   ", "67-year-old man with chest pain on exertion for 3 months.", nameof(CheckReferralRequest.PatientId))]
    [InlineData(null, "67-year-old man with chest pain on exertion for 3 months.", nameof(CheckReferralRequest.PatientId))]
    [InlineData("pat-empty", "", nameof(CheckReferralRequest.ReferralText))]
    [InlineData("pat-empty", "   ", nameof(CheckReferralRequest.ReferralText))]
    [InlineData("pat-empty", null, nameof(CheckReferralRequest.ReferralText))]
    public async Task ValidateAsync_MissingOrWhitespaceRequiredField_FailsOnExpectedProperty(
        string? patientId,
        string? referralText,
        string expectedProperty)
    {
        var request = new CheckReferralRequest(patientId, referralText, null);

        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == expectedProperty);
    }
}
