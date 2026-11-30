# Referral Completeness Check — Solution Overview & Evaluation

Administrative pre-send verification for cardiology [`ReferralDraft`](../GLOSSARY.md) submissions, built as a .NET 11 / Aspire prototype (`IN-01`, `CA-01`).

For detailed system topology and local-vs-production configuration differences, see [docs/architecture.md](architecture.md).

---

## 1. Problem & Technical Framing

### Why Pre-Send Cardiology Referral Completeness?
- **Clear bottleneck:** Roughly **1 in 5** GP referrals to specialist clinics are returned for missing basics (current medications, recent diagnostics, or a clear clinical question), delaying care by weeks and creating rework on both sides.
- **Tight prototype scope:** Scoped to **Cardiology** referrals and strictly **administrative completeness** (`ClinicalQuestion`, `SymptomHistory`, `CurrentMedications`, `RelevantDiagnostics`)—never clinical diagnosis or triage advice, keeping the feature outside high-risk EU MDR Class IIa+ clinical decision support.
- **Non-blocking workflow:** Checks a `ReferralDraft` pre-send without blocking submission during downstream outages.

### Core Technical Problem
GP referrals are a **mixed structured + unstructured problem**:
1. Medications and diagnostics may already sit in the EHR (`FHIR R4`)—flagging them as missing causes **false-positive alert fatigue**.
2. Free-text prose uses clinical shorthand (`ECG NAD`, `BP 132/78`, `TnT negative`), explicit negations (`"no regular medications"`, `"NKDA, no regular meds"`), and vague sign-offs (`"Please assess"`, `"Please review"`) that brittle regex rules misclassify.

### Riskiest Technical Assumption & Validation Strategy
- **Assumption:** Combining a deterministic FHIR R4 short-circuit in plain C# with a small, local structured-output LLM (`ai/qwen2.5:7B-Q4_K_M`) can classify all 4 cardiology criteria accurately on noisy, shorthand, and negated referrals without false-positive alert fatigue, JSON schema parse failures, or unacceptable latency.
- **Validation:** A 20-case synthetic English evaluation suite (`ReferralCheck.Eval`) across 4 balanced categories (`HappyPath`, `ClearOmissions`, `FhirAssisted`, `Adversarial`) executed against the live Aspire-orchestrated stack (`MockFhirApi` + `ReferralCheck.Api` + Docker Model Runner).

---

## 2. Prototype Walkthrough (`aspire run` + `demo.http`)

The runnable scenarios in [`demo.http`](../demo.http) exercise the core behaviors end to end:
1. **Complete draft** (`pat-empty`) -> `Complete` (`missingCount: 0`, all 4 criteria `ReferralText`).
2. **Incomplete draft** (`"Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess."`) -> `Incomplete` (`missingCount: 3`: `ClinicalQuestion`, `CurrentMedications`, `RelevantDiagnostics` missing; `SymptomHistory` satisfied).
3. **FHIR-assisted draft** (`pat-active-meds-and-ecg`, medications and ECG omitted from text) -> `Complete`, with `CurrentMedications` and `RelevantDiagnostics` satisfied via `EvidenceSource = Fhir` (excluded from the LLM prompt).
4. **Invalid payload** -> FluentValidation (`CheckReferralValidator`) rejects with HTTP 400 `ProblemDetails`.
5. **Aspire Dashboard** -> `CompletenessCheck` span, token/latency metrics, and structured audit log (`EventId = 1001`) verify `patientId` and raw `ReferralDraft` text are absent from all telemetry.

---

## 3. Live `ReferralCheck.Eval` Results

Captured against `http://127.0.0.1:5102` with `ai/qwen2.5:7B-Q4_K_M` via Docker Model Runner ([eval-report.md](eval-results/eval-report.md) | [eval-report.json](eval-results/eval-report.json)):

| Metric | Result | Notes |
|---|---:|---|
| Exact-match rate | **18 / 20 (90.0%)** | Both `CriterionStatus` and `EvidenceSource` must match across all 4 criteria |
| `HappyPath` / `ClearOmissions` / `FhirAssisted` | **5 / 5** each | 100% across all 15 non-adversarial cases (including negative FHIR cases `FH-04`, `FH-05`) |
| `Adversarial` | **3 / 5** | Handled negations & shorthand (`AD-01`–`AD-03`); missed `AD-04` and `AD-05` |
| `Degraded` responses / JSON parse failures | **0 / 0** | Structured JSON schema output succeeded on all 20 calls |
| Latency (`p50` / `p95` / `mean`) | **3313.6 ms / 4077.8 ms / 3886.6 ms** | `HP-01` cold-load spike (`14702.3 ms`) pulled mean above `p95` |

### Per-Criterion Precision & Recall (`Missing` = positive class)

| Criterion | TP | FP | FN | TN | Precision | Recall |
|---|---:|---:|---:|---:|---:|---:|
| `ClinicalQuestion` | 5 | 0 | 0 | 15 | 100.0% | 100.0% |
| `SymptomHistory` | 2 | 0 | 1 | 17 | 100.0% | 66.7% |
| `CurrentMedications` | 4 | 0 | 0 | 16 | 100.0% | 100.0% |
| `RelevantDiagnostics` | 4 | 0 | 1 | 15 | 100.0% | 80.0% |

**Observed strengths:** `FP = 0` across all 80 criterion evaluations (zero false-positive alert fatigue), 100% accuracy on FHIR short-circuiting and negative FHIR filtering (`stopped`/`completed`/`entered-in-error` meds, `>180d` stale ECG, non-cardiology height observation), and reliable rejection of generic sign-offs (`"Please assess"`, `"Thank you"`, `"Please review"`).

### Failure Analysis (`AD-04`, `AD-05`, and Language Drift)
- **`AD-04` (`SymptomHistory` false negative, 3183.3 ms):** Input *"52-year-old woman with occasional chest discomfort. No current meds. ECG NAD, BP 124/76. Please review."* The model flagged `"Please review"` as missing `ClinicalQuestion` and accepted `"No current meds"` + `"ECG NAD, BP 124/76"`, **but marked `SymptomHistory` as `Satisfied`** even though onset and duration are missing. *Root cause:* the 7B model treated vague frequency (*"occasional"*) as satisfying onset + duration + character.
- **`AD-05` (`RelevantDiagnostics` false negative, 2726.7 ms):** Input *"70-year-old man with pounding palpitations starting 10 days ago, lasting 30 minutes at rest. Takes apixaban 5 mg twice daily. Plan for ECG next week. Referring for cardiology opinion."* The model marked `RelevantDiagnostics` as `Satisfied` with reason `"Includes a planned ECG."` *Root cause:* the model failed to distinguish a **planned future order** from a **completed diagnostic finding**.
- **Side observation (`HP-02`):** `HP-02` matched ground truth (`Complete`), but the 7B model emitted Chinese characters inside the `reason` strings (e.g., `"安排24小时Holter监测"`). Production deployment requires output language validation or a stronger enterprise model so clinician-facing text stays strictly in the target locale.

---

## 4. Engineering Takeaways & Next Steps

- **Keep domain invariants deterministic:** EHR matching (active medications, cardiology LOINC codes, 180-day window) belongs in plain C# rather than LLM prompts—this eliminated false positives and cut prompt tokens.
- **Explicit 3-state modeling avoids ambiguity:** Using `CriterionStatus` (`Satisfied`, `Missing`, `NotEvaluated`) cleanly separates missing clinical information from downstream outage fallbacks (`CheckStatus = Degraded`).
- **Protect PDL boundaries at the HTTP client layer:** Suppressing `System.Net.Http.HttpClient` and `Microsoft.AspNetCore.Hosting.Diagnostics` request-URI logs prevents `?patient={patientId}` from leaking outside `ReferralCheckTelemetry`.
- **Harden edge cases before production rollout:**
  1. Tighten prompt rules for *completed* vs. *planned/ordered* diagnostics (`AD-05`) and strict onset + duration + character (`AD-04`).
  2. Add output-language validation on `reason` strings (`HP-02`).
  3. Expand `ReferralCheck.Eval` to 100+ clinician-curated cases (including Swedish/English mixed shorthand) against the Acme AI Gateway model.
