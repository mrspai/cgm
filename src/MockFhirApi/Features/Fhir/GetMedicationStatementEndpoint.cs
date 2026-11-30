using FastEndpoints;

namespace MockFhirApi.Features.Fhir;

/// <summary>
/// Serves synthetic FHIR R4 MedicationStatement bundles for a given patient.
/// </summary>
public sealed class GetMedicationStatementEndpoint
    : EndpointWithoutRequest<FhirBundle<MedicationStatementResource>>
{
    public override void Configure()
    {
        Get("/fhir/MedicationStatement");
        AllowAnonymous();
        Summary(s =>
        {
            s.Summary = "Get FHIR R4 MedicationStatement bundle for a synthetic patient.";
            s.Description = "Returns a minimal FHIR R4 searchset Bundle; unknown patients receive an empty entry array.";
        });
    }

    public override Task HandleAsync(CancellationToken ct)
    {
        var patientId = Query<string>("patient", isRequired: false);
        var bundle = FhirSeedData.GetMedicationBundle(patientId);

        return Send.OkAsync(bundle, cancellation: ct);
    }
}
