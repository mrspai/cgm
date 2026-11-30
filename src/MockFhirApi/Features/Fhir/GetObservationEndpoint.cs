using FastEndpoints;

namespace MockFhirApi.Features.Fhir;

/// <summary>
/// Serves synthetic FHIR R4 Observation bundles for a given patient.
/// </summary>
public sealed class GetObservationEndpoint(TimeProvider timeProvider)
    : EndpointWithoutRequest<FhirBundle<ObservationResource>>
{
    public override void Configure()
    {
        Get("/fhir/Observation");
        AllowAnonymous();
        Summary(s =>
        {
            s.Summary = "Get FHIR R4 Observation bundle for a synthetic patient.";
            s.Description = "Returns a minimal FHIR R4 searchset Bundle with TimeProvider-relative timestamps; unknown patients receive an empty entry array.";
        });
    }

    public override Task HandleAsync(CancellationToken ct)
    {
        var patientId = Query<string>("patient", isRequired: false);
        var bundle = FhirSeedData.GetObservationBundle(patientId, timeProvider.GetUtcNow());

        return Send.OkAsync(bundle, cancellation: ct);
    }
}
