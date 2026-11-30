namespace MockFhirApi.Features.Fhir;

/// <summary>
/// Minimal FHIR R4 searchset Bundle response.
/// </summary>
public sealed record FhirBundle<TResource>(
    string ResourceType,
    string Type,
    IReadOnlyList<FhirBundleEntry<TResource>> Entry);

/// <summary>
/// Single FHIR R4 Bundle entry wrapping a resource.
/// </summary>
public sealed record FhirBundleEntry<TResource>(TResource Resource);

/// <summary>
/// Minimal FHIR R4 MedicationStatement resource.
/// </summary>
public sealed record MedicationStatementResource(
    string ResourceType,
    string Id,
    string Status,
    CodeableConcept MedicationCodeableConcept);

/// <summary>
/// Minimal FHIR R4 CodeableConcept with display text.
/// </summary>
public sealed record CodeableConcept(string Text);

/// <summary>
/// Minimal FHIR R4 Observation resource.
/// </summary>
public sealed record ObservationResource(
    string ResourceType,
    string Id,
    string Status,
    ObservationCode Code,
    DateTimeOffset EffectiveDateTime,
    string ValueString);

/// <summary>
/// Minimal FHIR R4 CodeableConcept with coding entries.
/// </summary>
public sealed record ObservationCode(IReadOnlyList<Coding> Coding);

/// <summary>
/// Minimal FHIR R4 Coding element.
/// </summary>
public sealed record Coding(
    string System,
    string Code,
    string Display);
