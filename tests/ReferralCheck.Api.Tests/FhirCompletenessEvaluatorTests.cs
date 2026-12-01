using NSubstitute;
using ReferralCheck.Api.Features.CheckReferral;
using Xunit;

namespace ReferralCheck.Api.Tests;

public sealed class FhirCompletenessEvaluatorTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EvaluateAsync_ActiveMedication_SatisfiesCurrentMedicationsFromFhir()
    {
        var evidence = Evidence(
            medications: [new MedicationStatementDto("med-1", "Active")]);

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-active-meds-only", TestContext.Current.CancellationToken);

        Assert.False(result.IsDegraded);
        Assert.Null(result.DegradedReason);
        Assert.Single(result.SatisfiedCriteria);

        var meds = result.SatisfiedCriteria[CompletenessCriterion.CurrentMedications];
        Assert.Equal(CompletenessCriterion.CurrentMedications, meds.Criterion);
        Assert.Equal(CriterionStatus.Satisfied, meds.Status);
        Assert.Equal(EvidenceSource.Fhir, meds.Source);
        Assert.False(result.SatisfiedCriteria.ContainsKey(CompletenessCriterion.RelevantDiagnostics));
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("completed")]
    [InlineData("entered-in-error")]
    [InlineData("")]
    [InlineData(null)]
    public async Task EvaluateAsync_NonActiveMedication_DoesNotSatisfyCurrentMedications(string? status)
    {
        var evidence = Evidence(
            medications: [new MedicationStatementDto("med-1", status)]);

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-stopped-meds-only", TestContext.Current.CancellationToken);

        Assert.False(result.IsDegraded);
        Assert.Empty(result.SatisfiedCriteria);
    }

    [Theory]
    [InlineData("final", "http://loinc.org", "11524-6", 0, true)]
    [InlineData("amended", "http://loinc.org", "85354-9", -180, true)]
    [InlineData("Corrected", "http://loinc.org", "6598-7", -14, true)]
    [InlineData("final", "http://loinc.org", "10839-9", -1, true)]
    [InlineData("final", "http://loinc.org", "33762-6", -1, true)]
    [InlineData("final", "http://loinc.org", "57698-3", -1, true)]
    [InlineData("final", "http://loinc.org", "13457-7", -1, true)]
    [InlineData("final", "http://loinc.org", "718-7", -1, true)]
    [InlineData("final", "http://loinc.org", "2160-0", -1, true)]
    [InlineData("entered-in-error", "http://loinc.org", "11524-6", -5, false)]
    [InlineData("preliminary", "http://loinc.org", "11524-6", -5, false)]
    [InlineData("final", "http://loinc.org", "8302-2", -7, false)]
    [InlineData("final", "http://snomed.info/sct", "11524-6", -7, false)]
    [InlineData("final", "http://loinc.org", "11524-6", -181, false)]
    [InlineData("final", "http://loinc.org", "11524-6", 1, false)]
    public async Task EvaluateAsync_ObservationStatusLoincAndWindow_EvaluatesQualifyingRules(
        string status,
        string system,
        string loincCode,
        int offsetDays,
        bool expectedSatisfied)
    {
        var effective = FixedUtcNow.AddDays(offsetDays).ToString("O");
        var evidence = Evidence(
            observations: [Observation("obs-1", status, system, loincCode, effective)]);

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-obs-test", TestContext.Current.CancellationToken);

        Assert.False(result.IsDegraded);
        Assert.Equal(
            expectedSatisfied,
            result.SatisfiedCriteria.TryGetValue(CompletenessCriterion.RelevantDiagnostics, out var diag));

        if (expectedSatisfied)
        {
            Assert.NotNull(diag);
            Assert.Equal(CriterionStatus.Satisfied, diag.Status);
            Assert.Equal(EvidenceSource.Fhir, diag.Source);
        }
    }

    [Fact]
    public async Task EvaluateAsync_UnparseableObservationEffectiveDateTime_DoesNotSatisfyDiagnostics()
    {
        var evidence = Evidence(
            observations: [Observation("obs-bad-date", "final", "http://loinc.org", "11524-6", "not-a-date")]);

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-bad-date", TestContext.Current.CancellationToken);

        Assert.False(result.IsDegraded);
        Assert.Empty(result.SatisfiedCriteria);
    }

    [Fact]
    public async Task EvaluateAsync_BothQualifyingMedicationAndObservation_SatisfiesBothFromFhir()
    {
        var evidence = Evidence(
            medications: [new MedicationStatementDto("med-1", "active")],
            observations: [Observation("obs-1", "final", "http://loinc.org", "11524-6", FixedUtcNow.AddDays(-14).ToString("O"))]);

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-active-meds-and-ecg", TestContext.Current.CancellationToken);

        Assert.False(result.IsDegraded);
        Assert.Null(result.DegradedReason);
        Assert.Equal(2, result.SatisfiedCriteria.Count);
        Assert.Equal(EvidenceSource.Fhir, result.SatisfiedCriteria[CompletenessCriterion.CurrentMedications].Source);
        Assert.Equal(EvidenceSource.Fhir, result.SatisfiedCriteria[CompletenessCriterion.RelevantDiagnostics].Source);
    }

    [Fact]
    public async Task EvaluateAsync_ObservationUnavailableWhileMedicationActive_PreservesMedicationAndDegrades()
    {
        var evidence = new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(
                Succeeded: true,
                [new MedicationStatementDto("med-1", "active")],
                TimedOut: false),
            Observations: new FhirEndpointOutcome<ObservationDto>(
                Succeeded: false,
                [],
                TimedOut: false));

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-partial-obs-fail", TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("observation", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unavailable", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Single(result.SatisfiedCriteria);
        Assert.Equal(EvidenceSource.Fhir, result.SatisfiedCriteria[CompletenessCriterion.CurrentMedications].Source);
    }

    [Fact]
    public async Task EvaluateAsync_MedicationTimedOutWhileObservationValid_PreservesObservationAndDegrades()
    {
        var evidence = new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(
                Succeeded: false,
                [],
                TimedOut: true),
            Observations: new FhirEndpointOutcome<ObservationDto>(
                Succeeded: true,
                [Observation("obs-1", "final", "http://loinc.org", "11524-6", FixedUtcNow.AddDays(-10).ToString("O"))],
                TimedOut: false));

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-partial-med-timeout", TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Contains("medication", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("timed out", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Single(result.SatisfiedCriteria);
        Assert.Equal(EvidenceSource.Fhir, result.SatisfiedCriteria[CompletenessCriterion.RelevantDiagnostics].Source);
    }

    [Theory]
    [InlineData(false, false, "unavailable")]
    [InlineData(true, true, "timed out")]
    [InlineData(true, false, "unavailable")]
    public async Task EvaluateAsync_BothEndpointsFail_ReturnsDegradedWithCombinedReason(
        bool medsTimedOut,
        bool obsTimedOut,
        string expectedReasonFragment)
    {
        var evidence = new FhirPatientEvidence(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(false, [], medsTimedOut),
            Observations: new FhirEndpointOutcome<ObservationDto>(false, [], obsTimedOut));

        var evaluator = CreateEvaluator(evidence);
        var result = await evaluator.EvaluateAsync("pat-full-fail", TestContext.Current.CancellationToken);

        Assert.True(result.IsDegraded);
        Assert.Empty(result.SatisfiedCriteria);
        Assert.Contains("medication and observation", result.DegradedReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedReasonFragment, result.DegradedReason, StringComparison.OrdinalIgnoreCase);
    }

    private static FhirCompletenessEvaluator CreateEvaluator(FhirPatientEvidence evidence)
    {
        var fhirClient = Substitute.For<IFhirClient>();
        fhirClient.GetPatientEvidenceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(evidence);

        var timeProvider = Substitute.For<TimeProvider>();
        timeProvider.GetUtcNow().Returns(FixedUtcNow);

        return new FhirCompletenessEvaluator(fhirClient, timeProvider);
    }

    private static FhirPatientEvidence Evidence(
        IReadOnlyList<MedicationStatementDto>? medications = null,
        IReadOnlyList<ObservationDto>? observations = null) =>
        new(
            Medications: new FhirEndpointOutcome<MedicationStatementDto>(true, medications ?? [], false),
            Observations: new FhirEndpointOutcome<ObservationDto>(true, observations ?? [], false));

    private static ObservationDto Observation(
        string id,
        string status,
        string system,
        string code,
        string effectiveDateTime) =>
        new(
            id,
            status,
            new ObservationCodeDto([new CodingDto(system, code)]),
            effectiveDateTime);
}
