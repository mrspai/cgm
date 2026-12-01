using System.Net.Http.Json;
using Polly.Timeout;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Outcome of querying a single FHIR R4 endpoint, preserving partial availability.
/// </summary>
public sealed record FhirEndpointOutcome<TResource>(
    bool Succeeded,
    IReadOnlyList<TResource> Resources,
    bool TimedOut);

/// <summary>
/// Combined Stage 1 FHIR R4 medication and observation query outcomes.
/// </summary>
public sealed record FhirPatientEvidence(
    FhirEndpointOutcome<MedicationStatementDto> Medications,
    FhirEndpointOutcome<ObservationDto> Observations);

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
/// Abstraction for querying FHIR R4 MedicationStatement and Observation evidence for a patient.
/// </summary>
public interface IFhirClient
{
    Task<FhirPatientEvidence> GetPatientEvidenceAsync(string patientId, CancellationToken ct);
}

/// <summary>
/// Typed HTTP client for querying FHIR R4 MedicationStatement and Observation bundles in parallel.
/// </summary>
public sealed class FhirClient(HttpClient httpClient) : IFhirClient
{
    public async Task<FhirPatientEvidence> GetPatientEvidenceAsync(string patientId, CancellationToken ct)
    {
        var escapedPatientId = Uri.EscapeDataString(patientId);
        var medsTask = TryGetBundleResourcesAsync<MedicationStatementDto>(
            $"/fhir/MedicationStatement?patient={escapedPatientId}", ct);
        var obsTask = TryGetBundleResourcesAsync<ObservationDto>(
            $"/fhir/Observation?patient={escapedPatientId}", ct);

        await Task.WhenAll(medsTask, obsTask);
        return new FhirPatientEvidence(await medsTask, await obsTask);
    }

    private async Task<FhirEndpointOutcome<TResource>> TryGetBundleResourcesAsync<TResource>(
        string requestUri,
        CancellationToken ct)
    {
        try
        {
            var bundle = await httpClient.GetFromJsonAsync<FhirBundleDto<TResource>>(requestUri, ct);
            if (bundle?.Entry is null || bundle.Entry.Count == 0)
            {
                return new FhirEndpointOutcome<TResource>(Succeeded: true, [], TimedOut: false);
            }

            var resources = bundle.Entry
                .Where(e => e.Resource is not null)
                .Select(e => e.Resource!)
                .ToArray();

            return new FhirEndpointOutcome<TResource>(Succeeded: true, resources, TimedOut: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutRejectedException or OperationCanceledException)
        {
            return new FhirEndpointOutcome<TResource>(Succeeded: false, [], TimedOut: true);
        }
        catch (Exception)
        {
            return new FhirEndpointOutcome<TResource>(Succeeded: false, [], TimedOut: false);
        }
    }
}
