using System.Collections.Frozen;
using System.Globalization;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Evaluates Stage 1 deterministic FHIR R4 rules for CurrentMedications and RelevantDiagnostics.
/// </summary>
public sealed class FhirCompletenessEvaluator(FhirClient fhirClient, TimeProvider timeProvider)
{
    private const string LoincSystem = "http://loinc.org";
    private const int ObservationWindowDays = 180;

    private static readonly FrozenSet<string> QualifyingObservationStatuses =
        new[] { "final", "amended", "corrected" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> CardiologyLoincCodes =
        new[]
        {
            "11524-6", // ECG
            "85354-9", // Blood Pressure
            "6598-7",  // Troponin T
            "10839-9", // Troponin I
            "33762-6", // NT-proBNP
            "57698-3", // Lipid panel
            "13457-7", // LDL
            "718-7",   // Hemoglobin
            "2160-0"   // Creatinine
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyDictionary<CompletenessCriterion, CriterionResult>> EvaluateAsync(
        string patientId,
        CancellationToken ct)
    {
        var (medications, observations) = await fhirClient.GetPatientEvidenceAsync(patientId, ct);
        var now = timeProvider.GetUtcNow();

        var satisfied = new Dictionary<CompletenessCriterion, CriterionResult>(2);

        if (medications.Any(IsQualifyingMedication))
        {
            satisfied[CompletenessCriterion.CurrentMedications] = new CriterionResult(
                CompletenessCriterion.CurrentMedications,
                CriterionStatus.Satisfied,
                EvidenceSource.Fhir,
                "Active medication record found in FHIR EHR.");
        }

        if (observations.Any(obs => IsQualifyingObservation(obs, now)))
        {
            satisfied[CompletenessCriterion.RelevantDiagnostics] = new CriterionResult(
                CompletenessCriterion.RelevantDiagnostics,
                CriterionStatus.Satisfied,
                EvidenceSource.Fhir,
                "Recent finalized cardiology observation found in FHIR EHR.");
        }

        return satisfied;
    }

    private static bool IsQualifyingMedication(MedicationStatementDto medication) =>
        string.Equals(medication.Status, "active", StringComparison.OrdinalIgnoreCase);

    private static bool IsQualifyingObservation(ObservationDto observation, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(observation.Status) ||
            !QualifyingObservationStatuses.Contains(observation.Status))
        {
            return false;
        }

        if (!HasCardiologyLoincCode(observation.Code))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(
                observation.EffectiveDateTime,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var effectiveAt))
        {
            return false;
        }

        var windowStart = now.AddDays(-ObservationWindowDays);
        return effectiveAt >= windowStart && effectiveAt <= now;
    }

    private static bool HasCardiologyLoincCode(ObservationCodeDto? code)
    {
        if (code?.Coding is null)
        {
            return false;
        }

        return code.Coding.Any(c =>
            string.Equals(c.System, LoincSystem, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.Code) &&
            CardiologyLoincCodes.Contains(c.Code));
    }
}
