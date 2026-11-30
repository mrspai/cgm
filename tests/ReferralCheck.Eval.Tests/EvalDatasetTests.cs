using ReferralCheck.Eval;
using Xunit;

namespace ReferralCheck.Eval.Tests;

public sealed class EvalDatasetTests
{
    private static readonly string[] CanonicalPatientIds =
    [
        "pat-empty",
        "pat-active-meds-and-ecg",
        "pat-active-meds-only",
        "pat-recent-diag-only",
        "pat-stopped-meds-only",
        "pat-stale-and-noncardiac"
    ];

    [Fact]
    public void All_ContainsExactlyTwentyCasesBalancedAcrossFourCategories()
    {
        var cases = EvalDataset.All;

        Assert.Equal(20, cases.Count);
        Assert.Equal(20, cases.Select(c => c.CaseId).Distinct(StringComparer.Ordinal).Count());

        Assert.Equal(5, cases.Count(c => c.Category == EvalCategory.HappyPath));
        Assert.Equal(5, cases.Count(c => c.Category == EvalCategory.ClearOmissions));
        Assert.Equal(5, cases.Count(c => c.Category == EvalCategory.FhirAssisted));
        Assert.Equal(5, cases.Count(c => c.Category == EvalCategory.Adversarial));
    }

    [Fact]
    public void All_UsesAllCanonicalMockFhirPatientIdsAndValidGroundTruth()
    {
        var cases = EvalDataset.All;
        var usedPatients = cases.Select(c => c.PatientId).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);

        foreach (var patientId in CanonicalPatientIds)
        {
            Assert.Contains(patientId, usedPatients);
        }

        Assert.Subset(CanonicalPatientIds.ToHashSet(StringComparer.Ordinal), usedPatients);

        foreach (var evalCase in cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(evalCase.ReferralText));
            Assert.Equal(4, evalCase.ExpectedCriteria.Count);
            Assert.Equal(4, evalCase.ExpectedCriteria.Select(c => c.Criterion).Distinct().Count());

            var missingCount = evalCase.ExpectedCriteria.Count(c => c.Status == CriterionStatus.Missing);
            var expectedStatus = missingCount == 0 ? CheckStatus.Complete : CheckStatus.Incomplete;
            Assert.Equal(expectedStatus, evalCase.ExpectedStatus);
        }
    }

    [Fact]
    public void All_IncludesCanonicalCaseBriefExampleWithExpectedOmissions()
    {
        const string canonicalText =
            "Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess.";

        var match = Assert.Single(
            EvalDataset.All,
            c => string.Equals(c.ReferralText, canonicalText, StringComparison.Ordinal));

        Assert.Equal(EvalCategory.ClearOmissions, match.Category);
        Assert.Equal("pat-empty", match.PatientId);
        Assert.Equal(CheckStatus.Incomplete, match.ExpectedStatus);

        var byCriterion = match.ExpectedCriteria.ToDictionary(c => c.Criterion);
        Assert.Equal((CriterionStatus.Missing, EvidenceSource.None), (byCriterion[CompletenessCriterion.ClinicalQuestion].Status, byCriterion[CompletenessCriterion.ClinicalQuestion].Source));
        Assert.Equal((CriterionStatus.Satisfied, EvidenceSource.ReferralText), (byCriterion[CompletenessCriterion.SymptomHistory].Status, byCriterion[CompletenessCriterion.SymptomHistory].Source));
        Assert.Equal((CriterionStatus.Missing, EvidenceSource.None), (byCriterion[CompletenessCriterion.CurrentMedications].Status, byCriterion[CompletenessCriterion.CurrentMedications].Source));
        Assert.Equal((CriterionStatus.Missing, EvidenceSource.None), (byCriterion[CompletenessCriterion.RelevantDiagnostics].Status, byCriterion[CompletenessCriterion.RelevantDiagnostics].Source));
    }
}
