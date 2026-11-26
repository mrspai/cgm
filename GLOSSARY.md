# Referral Completeness Check

Administrative pre-send verification of cardiology referrals against required clinical documentation criteria using structured EHR data and unstructured referral text.

## Language

**ReferralDraft**:
A GP's unsent cardiology referral text and patient reference submitted for pre-send verification.
_Avoid_: Referral, note, message

**CompletenessCheck**:
The administrative result of checking a `ReferralDraft` against all required criteria, including overall status and per-criterion outcomes.
_Avoid_: Assessment, evaluation, diagnosis, clinical review

**CompletenessCriterion**:
One of the four required administrative items checked on every cardiology `ReferralDraft`: `ClinicalQuestion`, `SymptomHistory`, `CurrentMedications`, and `RelevantDiagnostics`.
_Avoid_: Rule, field, requirement, check item

**CriterionStatus**:
The outcome for an individual `CompletenessCriterion`: `Satisfied`, `Missing`, or `NotEvaluated` (when a downstream check failed in `Degraded` mode).
_Avoid_: Passed, valid, flag, boolean

**EvidenceSource**:
Where a satisfied `CompletenessCriterion` was found: `Fhir` (structured EHR record), `ReferralText` (unstructured draft text, including explicit negations), or `None` (missing or not evaluated).
_Avoid_: Origin, provider, data source

**CheckStatus**:
The overall outcome of a `CompletenessCheck`: `Complete` (all four criteria satisfied), `Incomplete` (all four evaluated and one or more missing), or `Degraded` (downstream AI or FHIR check unavailable, so the GP is not blocked).
_Avoid_: Verdict, state, health, result code
