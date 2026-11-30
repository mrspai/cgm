using FastEndpoints;
using FluentValidation;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Validates incoming referral completeness check requests.
/// </summary>
public sealed class CheckReferralValidator : Validator<CheckReferralRequest>
{
    public CheckReferralValidator()
    {
        RuleFor(x => x.PatientId)
            .NotEmpty()
            .WithMessage("patientId is required.");

        RuleFor(x => x.ReferralText)
            .NotEmpty()
            .WithMessage("referralText is required.");
    }
}
