namespace MockFhirApi.Features.Fhir;

/// <summary>
/// Canonical synthetic FHIR R4 records for the 6 evaluation and test patient archetypes.
/// </summary>
public static class FhirSeedData
{
    private const string LoincSystem = "http://loinc.org";

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<MedicationStatementResource>> MedicationsByPatient =
        new Dictionary<string, IReadOnlyList<MedicationStatementResource>>(StringComparer.Ordinal)
        {
            ["pat-active-meds-and-ecg"] =
            [
                Medication("med-101", "active", "Atorvastatin 40 mg daily"),
                Medication("med-102", "active", "Bisoprolol 5 mg daily")
            ],
            ["pat-active-meds-only"] =
            [
                Medication("med-201", "active", "Aspirin 75 mg daily"),
                Medication("med-202", "active", "Ramipril 5 mg daily")
            ],
            ["pat-stopped-meds-only"] =
            [
                Medication("med-301", "stopped", "Amlodipine 5 mg daily"),
                Medication("med-302", "completed", "Clopidogrel 75 mg daily"),
                Medication("med-303", "entered-in-error", "Warfarin 3 mg daily")
            ]
        };

    private static readonly IReadOnlyDictionary<string, Func<DateTimeOffset, IReadOnlyList<ObservationResource>>> ObservationsByPatient =
        new Dictionary<string, Func<DateTimeOffset, IReadOnlyList<ObservationResource>>>(StringComparer.Ordinal)
        {
            ["pat-active-meds-and-ecg"] = now =>
            [
                Observation(
                    "obs-101",
                    "final",
                    "11524-6",
                    "12-lead ECG",
                    now.AddDays(-14),
                    "Normal sinus rhythm, no acute ischemic changes"),
                Observation(
                    "obs-102",
                    "final",
                    "85354-9",
                    "Blood pressure panel",
                    now.AddDays(-14),
                    "134/82 mmHg")
            ],
            ["pat-recent-diag-only"] = now =>
            [
                Observation(
                    "obs-201",
                    "final",
                    "11524-6",
                    "12-lead ECG",
                    now.AddDays(-10),
                    "Sinus tachycardia 104 bpm, nonspecific T-wave flattening"),
                Observation(
                    "obs-202",
                    "final",
                    "6598-7",
                    "Troponin T.cardiac",
                    now.AddDays(-10),
                    "< 14 ng/L (negative)")
            ],
            ["pat-stale-and-noncardiac"] = now =>
            [
                Observation(
                    "obs-301",
                    "final",
                    "11524-6",
                    "12-lead ECG",
                    now.AddDays(-240),
                    "Normal sinus rhythm"),
                Observation(
                    "obs-302",
                    "final",
                    "8302-2",
                    "Body height",
                    now.AddDays(-7),
                    "178 cm"),
                Observation(
                    "obs-303",
                    "entered-in-error",
                    "85354-9",
                    "Blood pressure panel",
                    now.AddDays(-5),
                    "142/88 mmHg")
            ]
        };

    public static FhirBundle<MedicationStatementResource> GetMedicationBundle(string? patientId)
    {
        if (string.IsNullOrWhiteSpace(patientId)
            || !MedicationsByPatient.TryGetValue(patientId, out var medications))
        {
            return new FhirBundle<MedicationStatementResource>("Bundle", "searchset", []);
        }

        var entries = medications
            .Select(m => new FhirBundleEntry<MedicationStatementResource>(m))
            .ToArray();

        return new FhirBundle<MedicationStatementResource>("Bundle", "searchset", entries);
    }

    public static FhirBundle<ObservationResource> GetObservationBundle(string? patientId, DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(patientId)
            || !ObservationsByPatient.TryGetValue(patientId, out var factory))
        {
            return new FhirBundle<ObservationResource>("Bundle", "searchset", []);
        }

        var entries = factory(utcNow)
            .Select(o => new FhirBundleEntry<ObservationResource>(o))
            .ToArray();

        return new FhirBundle<ObservationResource>("Bundle", "searchset", entries);
    }

    private static MedicationStatementResource Medication(string id, string status, string text) =>
        new("MedicationStatement", id, status, new CodeableConcept(text));

    private static ObservationResource Observation(
        string id,
        string status,
        string loincCode,
        string display,
        DateTimeOffset effectiveDateTime,
        string valueString) =>
        new(
            "Observation",
            id,
            status,
            new ObservationCode([new Coding(LoincSystem, loincCode, display)]),
            effectiveDateTime,
            valueString);
}
