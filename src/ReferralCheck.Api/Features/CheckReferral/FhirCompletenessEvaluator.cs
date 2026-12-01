using System.Collections.Frozen;
using System.Globalization;

namespace ReferralCheck.Api.Features.CheckReferral;

/// <summary>
/// Stage 1 deterministic FHIR evaluation outcome including partial degradation state.
/// </summary>
public sealed record FhirEvaluationResult(
    IReadOnlyDictionary<CompletenessCriterion, CriterionResult> SatisfiedCriteria,
    bool IsDegraded,
    string? DegradedReason);

/// <summary>
/// Evaluates Stage 1 deterministic FHIR R4 rules for CurrentMedications and RelevantDiagnostics.
/// </summary>
public sealed class FhirCompletenessEvaluator(IFhirClient fhirClient, TimeProvider timeProvider)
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

    public async Task<FhirEvaluationResult> EvaluateAsync(
        string patientId,
        CancellationToken ct)
    {
        var evidence = await fhirClient.GetPatientEvidenceAsync(patientId, ct);
        var now = timeProvider.GetUtcNow();

        var satisfied = new Dictionary<CompletenessCriterion, CriterionResult>(2);

        if (evidence.Medications.Succeeded && evidence.Medications.Resources.Any(IsQualifyingMedication))
        {
            satisfied[CompletenessCriterion.CurrentMedications] = new CriterionResult(
                CompletenessCriterion.CurrentMedications,
                CriterionStatus.Satisfied,
                EvidenceSource.Fhir,
                "Active medication record found in FHIR EHR.");
        }

        if (evidence.Observations.Succeeded && evidence.Observations.Resources.Any(obs => IsQualifyingObservation(obs, now)))
        {
            satisfied[CompletenessCriterion.RelevantDiagnostics] = new CriterionResult(
                CompletenessCriterion.RelevantDiagnostics,
                CriterionStatus.Satisfied,
                EvidenceSource.Fhir,
                "Recent finalized cardiology observation found in FHIR EHR.");
        }

        var degradedReason = BuildDegradedReason(evidence);
        return new FhirEvaluationResult(satisfied, degradedReason is not null, degradedReason);
    }

    private static string? BuildDegradedReason(FhirPatientEvidence evidence)
    {
        var medsFailed = !evidence.Medications.Succeeded;
        var obsFailed = !evidence.Observations.Succeeded;

        if (!medsFailed && !obsFailed)
        {
            return null;
        }

        if (medsFailed && obsFailed)
        {
            return evidence.Medications.TimedOut && evidence.Observations.TimedOut
                ? "FHIR EHR medication and observation checks timed out."
                : "FHIR EHR medication and observation checks were unavailable.";
        }

        if (medsFailed)
        {
            return evidence.Medications.TimedOut
                ? "FHIR EHR medication check timed out."
                : "FHIR EHR medication check was unavailable.";
        }

        return evidence.Observations.TimedOut
            ? "FHIR EHR observation check timed out."
            : "FHIR EHR observation check was unavailable.";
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
