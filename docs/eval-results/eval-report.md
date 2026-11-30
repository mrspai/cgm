# Referral Completeness Evaluation Report

- **Generated (UTC):** 2026-11-30T09:00:15.5589930+00:00
- **Target Base URL:** `http://127.0.0.1:5102`

## Summary Metrics

| Metric | Value |
|---|---|
| Total Cases | 20 |
| Exact Matches | 18/20 (90.0%) |
| Degraded Responses | 0 |
| JSON Parse Failures | 0 |
| NotEvaluated Criteria | 0 |
| Latency p50 (ms) | 3313.6 |
| Latency p95 (ms) | 4077.8 |
| Latency Mean (ms) | 3886.6 |

### By Category

| Category | Exact Matches | Total |
|---|---|---|
| HappyPath | 5 | 5 |
| ClearOmissions | 5 | 5 |
| FhirAssisted | 5 | 5 |
| Adversarial | 3 | 5 |

## Per-Criterion Precision & Recall (Positive = Missing)

| Criterion | Evaluated | NotEvaluated | TP | FP | FN | TN | Precision | Recall |
|---|---|---|---|---|---|---|---|---|
| ClinicalQuestion | 20 | 0 | 5 | 0 | 0 | 15 | 100.0% | 100.0% |
| SymptomHistory | 20 | 0 | 2 | 0 | 1 | 17 | 100.0% | 66.7% |
| CurrentMedications | 20 | 0 | 4 | 0 | 0 | 16 | 100.0% | 100.0% |
| RelevantDiagnostics | 20 | 0 | 4 | 0 | 1 | 15 | 100.0% | 80.0% |

## Detailed Failure Breakdown

### AD-04 (Adversarial, `pat-empty`)

- **Status:** expected `Incomplete`, actual `Incomplete` (3183.3 ms)

| Criterion | Expected | Actual | Match | Actual Reason |
|---|---|---|---|---|
| ClinicalQuestion | `Missing` (`None`) | `Missing` (`None`) | Yes | The referral does not specify a concrete clinical question or requested workup/action. |
| SymptomHistory | `Missing` (`None`) | `Satisfied` (`ReferralText`) | No | The onset, duration, and character of the symptoms are provided. |
| CurrentMedications | `Satisfied` (`ReferralText`) | `Satisfied` (`ReferralText`) | Yes | The referral explicitly states 'No current meds'. |
| RelevantDiagnostics | `Satisfied` (`ReferralText`) | `Satisfied` (`ReferralText`) | Yes | The referral includes 'ECG NAD' and 'BP 124/76'. |

### AD-05 (Adversarial, `pat-empty`)

- **Status:** expected `Incomplete`, actual `Incomplete` (2726.7 ms)

| Criterion | Expected | Actual | Match | Actual Reason |
|---|---|---|---|---|
| ClinicalQuestion | `Missing` (`None`) | `Missing` (`None`) | Yes | The referral does not specify a concrete clinical question or requested workup/action. |
| SymptomHistory | `Satisfied` (`ReferralText`) | `Satisfied` (`ReferralText`) | Yes | Includes onset, duration, and character of the symptoms. |
| CurrentMedications | `Satisfied` (`ReferralText`) | `Satisfied` (`ReferralText`) | Yes | Lists a current medication. |
| RelevantDiagnostics | `Missing` (`None`) | `Satisfied` (`ReferralText`) | No | Includes a planned ECG. |

