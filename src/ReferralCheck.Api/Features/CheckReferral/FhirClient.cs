using System.Net.Http.Json;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Minimal FHIR R4 searchset Bundle DTO for ACL deserialization.
/// </summary>
public sealed record FhirBundleDto<TResource>(
    string? ResourceType,
    string? Type,
    IReadOnlyList<FhirBundleEntryDto<TResource>>? Entry);

/// <summary>
/// Single FHIR R4 Bundle entry DTO.
/// </summary>
public sealed record FhirBundleEntryDto<TResource>(TResource? Resource);

/// <summary>
/// Minimal FHIR R4 MedicationStatement DTO.
/// </summary>
public sealed record MedicationStatementDto(
    string? Id,
    string? Status);

/// <summary>
/// Minimal FHIR R4 Observation DTO.
/// </summary>
public sealed record ObservationDto(
    string? Id,
    string? Status,
    ObservationCodeDto? Code,
    string? EffectiveDateTime);

/// <summary>
/// Minimal FHIR R4 CodeableConcept coding container.
/// </summary>
public sealed record ObservationCodeDto(IReadOnlyList<CodingDto>? Coding);

/// <summary>
/// Minimal FHIR R4 Coding entry.
/// </summary>
public sealed record CodingDto(string? System, string? Code);

/// <summary>
/// Typed HTTP client for querying FHIR R4 MedicationStatement and Observation bundles in parallel.
/// </summary>
public sealed class FhirClient(HttpClient httpClient)
{
    public async Task<(IReadOnlyList<MedicationStatementDto> Medications, IReadOnlyList<ObservationDto> Observations)>
        GetPatientEvidenceAsync(string patientId, CancellationToken ct)
    {
        var escapedPatientId = Uri.EscapeDataString(patientId);
        var medsTask = GetBundleResourcesAsync<MedicationStatementDto>(
            $"/fhir/MedicationStatement?patient={escapedPatientId}", ct);
        var obsTask = GetBundleResourcesAsync<ObservationDto>(
            $"/fhir/Observation?patient={escapedPatientId}", ct);

        await Task.WhenAll(medsTask, obsTask);
        return (await medsTask, await obsTask);
    }

    private async Task<IReadOnlyList<TResource>> GetBundleResourcesAsync<TResource>(
        string requestUri,
        CancellationToken ct)
    {
        var bundle = await httpClient.GetFromJsonAsync<FhirBundleDto<TResource>>(requestUri, ct);
        if (bundle?.Entry is null || bundle.Entry.Count == 0)
        {
            return [];
        }

        return bundle.Entry
            .Where(e => e.Resource is not null)
            .Select(e => e.Resource!)
            .ToArray();
    }
}
