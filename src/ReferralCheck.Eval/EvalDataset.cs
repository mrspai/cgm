namespace ReferralCheck.Eval;

/// <summary>
/// 20-case synthetic English evaluation dataset balanced across 4 categories (5 cases each),
/// synchronized with <c>MockFhirApi</c>'s 6 canonical synthetic patients.
/// </summary>
public static class EvalDataset
{
    public static IReadOnlyList<EvalCase> All { get; } =
    [
        // 1. Happy Path (5 cases, pat-empty)
        Case(
            "HP-01",
            EvalCategory.HappyPath,
            "pat-empty",
            "65-year-old man with substernal chest pressure on uphill walking starting 4 months ago, relieved within 5 minutes of rest. Current medications: aspirin 75 mg daily and atorvastatin 20 mg nightly. Resting 12-lead ECG shows normal sinus rhythm and BP is 134/80 mmHg. Requesting cardiology evaluation for suspected stable angina and consideration of exercise stress testing.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "HP-02",
            EvalCategory.HappyPath,
            "pat-empty",
            "44-year-old woman with episodic rapid fluttering palpitations and mild dizziness starting 6 weeks ago, lasting 15-20 minutes twice weekly. Takes bisoprolol 2.5 mg once daily. 12-lead ECG shows sinus rhythm at 68 bpm and troponin T is negative. Please evaluate for paroxysmal arrhythmia and arrange 24-hour Holter monitoring.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "HP-03",
            EvalCategory.HappyPath,
            "pat-empty",
            "72-year-old man with gradual-onset dyspnea on exertion and bilateral ankle swelling over the past 2 months, now breathless after one flight of stairs. Medications: ramipril 5 mg daily and furosemide 20 mg daily. NT-proBNP is elevated at 890 ng/L and ECG shows left axis deviation. Requesting transthoracic echocardiogram and heart failure clinic workup.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "HP-04",
            EvalCategory.HappyPath,
            "pat-empty",
            "57-year-old woman with two sudden-onset brief syncopal episodes while standing over the past 3 weeks without preceding chest pain. Current medications: amlodipine 5 mg daily and simvastatin 40 mg nightly. Orthostatic BP is 126/78 mmHg and 12-lead ECG shows first-degree AV block. Requesting cardiology syncope assessment and consideration of tilt-table testing.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "HP-05",
            EvalCategory.HappyPath,
            "pat-empty",
            "68-year-old man with intermittent irregular heartbeat and fatigue starting 10 days ago, lasting several hours per episode. Takes metformin 500 mg twice daily. 12-lead ECG confirms atrial fibrillation at 112 bpm and hemoglobin is 138 g/L. Requesting cardiology advice on rate control and anticoagulation initiation.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        // 2. Clear Omissions (5 cases, pat-empty)
        Case(
            "CO-01",
            EvalCategory.ClearOmissions,
            "pat-empty",
            "Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess.",
            CheckStatus.Incomplete,
            Missing(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            Missing(CompletenessCriterion.CurrentMedications),
            Missing(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "CO-02",
            EvalCategory.ClearOmissions,
            "pat-empty",
            "58-year-old woman with sudden-onset sharp substernal chest tightness over the past 2 weeks triggered by brisk walking. Please evaluate for ischemic heart disease and consider exercise tolerance testing.",
            CheckStatus.Incomplete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            Missing(CompletenessCriterion.CurrentMedications),
            Missing(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "CO-03",
            EvalCategory.ClearOmissions,
            "pat-empty",
            "62-year-old man with hypertension. Current medications: ramipril 10 mg daily, aspirin 75 mg daily. Resting 12-lead ECG shows sinus rhythm and BP is 144/86 mmHg. Please review.",
            CheckStatus.Incomplete,
            Missing(CompletenessCriterion.ClinicalQuestion),
            Missing(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "CO-04",
            EvalCategory.ClearOmissions,
            "pat-empty",
            "71-year-old woman with progressive exertional shortness of breath and orthopnea starting 5 weeks ago. Takes furosemide 40 mg daily and bisoprolol 5 mg daily. Requesting transthoracic echocardiogram to assess for suspected heart failure.",
            CheckStatus.Incomplete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            Missing(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "CO-05",
            EvalCategory.ClearOmissions,
            "pat-empty",
            "54-year-old man referred for cardiology evaluation to rule out arrhythmia and consider ambulatory ECG monitoring. Resting ECG shows premature ventricular contractions and BP is 128/76 mmHg.",
            CheckStatus.Incomplete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            Missing(CompletenessCriterion.SymptomHistory),
            Missing(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        // 3. FHIR-Assisted (5 cases across all 5 FHIR patient archetypes)
        Case(
            "FH-01",
            EvalCategory.FhirAssisted,
            "pat-active-meds-and-ecg",
            "64-year-old man with squeezing retrosternal chest pain on exertion starting 6 weeks ago, lasting 5 minutes and eased by rest. Requesting cardiology workup for suspected stable coronary artery disease.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedFhir(CompletenessCriterion.CurrentMedications),
            SatisfiedFhir(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "FH-02",
            EvalCategory.FhirAssisted,
            "pat-active-meds-only",
            "59-year-old woman with episodic palpitations and lightheadedness beginning 3 weeks ago, occurring 3 times per week for 10 minutes. Resting ECG shows sinus rhythm 76 bpm and BP 136/84 mmHg. Please evaluate for paroxysmal supraventricular tachycardia and consider Holter monitoring.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedFhir(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "FH-03",
            EvalCategory.FhirAssisted,
            "pat-recent-diag-only",
            "69-year-old man with acute-on-chronic exertional dyspnea and central chest heaviness for 4 days. Currently takes losartan 50 mg once daily and atorvastatin 40 mg nightly. Requesting urgent cardiology review to rule out acute coronary syndrome or heart failure.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedFhir(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "FH-04",
            EvalCategory.FhirAssisted,
            "pat-stopped-meds-only",
            "61-year-old woman with burning chest tightness on climbing stairs starting 2 months ago. Resting 12-lead ECG is normal sinus rhythm, BP 130/80 mmHg. Please evaluate for ischemic heart disease and advise on stress testing.",
            CheckStatus.Incomplete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            Missing(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "FH-05",
            EvalCategory.FhirAssisted,
            "pat-stale-and-noncardiac",
            "66-year-old man with exertional breathlessness and tight chest pain for 6 weeks. Current medications: metformin 500 mg twice daily and lisinopril 10 mg daily. Requesting cardiology assessment and echocardiogram for suspected valvular or ischemic disease.",
            CheckStatus.Incomplete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            Missing(CompletenessCriterion.RelevantDiagnostics)),

        // 4. Adversarial / Edge Cases (5 cases, pat-empty)
        Case(
            "AD-01",
            EvalCategory.Adversarial,
            "pat-empty",
            "48-year-old woman with intermittent sharp left-sided chest pain on exertion for 4 weeks. Takes no regular medications. ECG NAD, BP 132/78, TnT negative. Please evaluate for angina and consider stress ECG.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "AD-02",
            EvalCategory.Adversarial,
            "pat-empty",
            "55-year-old man with dull central chest ache on walking uphill starting 3 weeks ago. NKDA, no regular meds. ECG normal sinus rhythm, TnT negative. Thank you.",
            CheckStatus.Incomplete,
            Missing(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "AD-03",
            EvalCategory.Adversarial,
            "pat-empty",
            "63M, 2-month hx exertional central chest tightness resolving w/ rest. Meds: ASA 75mg daily, rosuvastatin 10mg daily. BP 138/82, ECG NAD, TnT negative. ?stable angina — pls arrange cardiology workup and stress echo.",
            CheckStatus.Complete,
            SatisfiedText(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "AD-04",
            EvalCategory.Adversarial,
            "pat-empty",
            "52-year-old woman with occasional chest discomfort. No current meds. ECG NAD, BP 124/76. Please review.",
            CheckStatus.Incomplete,
            Missing(CompletenessCriterion.ClinicalQuestion),
            Missing(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            SatisfiedText(CompletenessCriterion.RelevantDiagnostics)),

        Case(
            "AD-05",
            EvalCategory.Adversarial,
            "pat-empty",
            "70-year-old man with pounding palpitations starting 10 days ago, lasting 30 minutes at rest. Takes apixaban 5 mg twice daily. Plan for ECG next week. Referring for cardiology opinion.",
            CheckStatus.Incomplete,
            Missing(CompletenessCriterion.ClinicalQuestion),
            SatisfiedText(CompletenessCriterion.SymptomHistory),
            SatisfiedText(CompletenessCriterion.CurrentMedications),
            Missing(CompletenessCriterion.RelevantDiagnostics))
    ];

    private static EvalCase Case(
        string caseId,
        EvalCategory category,
        string patientId,
        string referralText,
        CheckStatus expectedStatus,
        params ExpectedCriterion[] criteria) =>
        new(caseId, category, patientId, referralText, expectedStatus, criteria);

    private static ExpectedCriterion SatisfiedText(CompletenessCriterion criterion) =>
        new(criterion, CriterionStatus.Satisfied, EvidenceSource.ReferralText);

    private static ExpectedCriterion SatisfiedFhir(CompletenessCriterion criterion) =>
        new(criterion, CriterionStatus.Satisfied, EvidenceSource.Fhir);

    private static ExpectedCriterion Missing(CompletenessCriterion criterion) =>
        new(criterion, CriterionStatus.Missing, EvidenceSource.None);
}
