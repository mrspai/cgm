using Microsoft.Extensions.Compliance.Classification;

namespace ServiceDefaults;

/// <summary>
/// Data classifications for Swedish Patient Data Act (PDL) protected fields.
/// </summary>
public static class PdlDataClassifications
{
    public const string TaxonomyName = "ReferralCheck.PDL";

    public static DataClassification PatientIdentifier { get; } = new(TaxonomyName, nameof(PatientIdentifier));

    public static DataClassification ClinicalFreeText { get; } = new(TaxonomyName, nameof(ClinicalFreeText));
}

/// <summary>
/// Marks a patient identifier so structured logging redacts it before telemetry export.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.Field)]
public sealed class PdlPatientIdAttribute()
    : DataClassificationAttribute(PdlDataClassifications.PatientIdentifier);

/// <summary>
/// Marks free-text clinical referral prose so structured logging redacts it before telemetry export.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.Field)]
public sealed class PdlClinicalTextAttribute()
    : DataClassificationAttribute(PdlDataClassifications.ClinicalFreeText);
