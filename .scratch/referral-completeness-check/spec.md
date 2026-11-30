# Referral Completeness Check Prototype — Implementation Spec

Status: done

Canonical context and business rationale live in [`docs/PRD.md`](../../docs/PRD.md), [`GLOSSARY.md`](../../GLOSSARY.md), and [`docs/adr/0001-hybrid-fhir-llm-completeness-check.md`](../../docs/adr/0001-hybrid-fhir-llm-completeness-check.md). This document is the single source of truth for exact API schemas, FHIR matching rules, resilience settings, telemetry boundaries, evaluation scoring, and automated test seams.

---

## 1. Solution Modules & Orchestration

All application code lives under `src/` and test projects under `tests/`:

- **`src/apphost.cs` (single-file .NET Aspire AppHost):**
  - Single-file .NET 11 Aspire AppHost in `src/` root (no separate `AppHost` `.csproj`).
  - Orchestrates `src/MockFhirApi` and `src/ReferralCheck.Api` with Aspire service discovery and the OpenTelemetry Dashboard.
  - Wires Docker Model Runner's OpenAI-compatible endpoint into `ReferralCheck.Api` via Aspire external service / resource & parameter configuration (`Endpoint = http://localhost:12434/engines/llama.cpp/v1`, `Model = ai/qwen2.5:7B-Q4_K_M`, configurable via Aspire parameters / configuration).
- **`src/ServiceDefaults`:**
  - Shared OpenTelemetry tracing, metrics, health checks, service discovery, and HTTP resilience (`AddServiceDefaults()`, `MapDefaultEndpoints()`).
- **`src/MockFhirApi`:**
  - FastEndpoints (v7+) vertical-slice API serving synthetic FHIR R4 `Bundle` endpoints keyed by synthetic `patientId`.
  - Seeded observation timestamps are computed relative to `TimeProvider.GetUtcNow()` so synthetic data never rots over time.
- **`src/ReferralCheck.Api`:**
  - FastEndpoints (v7+) vertical-slice API exposing `POST /api/referrals/check`.
  - Registers an OpenAI-compatible `IChatClient` (`Microsoft.Extensions.AI.OpenAI`) configured via `Llm` options (`Endpoint`, `Model`, optional `ApiKey`), targeting local Docker Model Runner by default and supporting the Acme AI Gateway with zero code changes.
- **`src/ReferralCheck.Eval`:**
  - Standalone console application (excluded from `dotnet test`) that executes the 20-case synthetic English dataset against a running `ReferralCheck.Api` over HTTP and writes Markdown and JSON reports.

---

## 2. API Contracts

All API JSON responses serialize enums as strings using `JsonStringEnumConverter` (`CheckStatus`, `CompletenessCriterion`, `CriterionStatus`, `EvidenceSource`).

### `MockFhirApi`
- `GET /fhir/MedicationStatement?patient={patientId}`
  - Returns HTTP 200 with a minimal FHIR R4 `Bundle` (`resourceType: "Bundle"`, `type: "searchset"`, `entry: [...]`) of `MedicationStatement` resources (`resourceType`, `id`, `status`, `medicationCodeableConcept.text`).
  - Unknown `patientId` returns HTTP 200 with an empty `entry: []`.
- `GET /fhir/Observation?patient={patientId}`
  - Returns HTTP 200 with a minimal FHIR R4 `Bundle` (`resourceType: "Bundle"`, `type: "searchset"`, `entry: [...]`) of `Observation` resources (`resourceType`, `id`, `status`, `code.coding[0].system`, `code.coding[0].code`, `code.coding[0].display`, `effectiveDateTime`, `valueString`).
  - Unknown `patientId` returns HTTP 200 with an empty `entry: []`.

### `ReferralCheck.Api`
- `POST /api/referrals/check`
- **Request:**
  - `patientId` (required, non-empty string)
  - `referralText` (required, non-empty string)
  - `correlationId` (optional string; generated as a GUID string when omitted or whitespace)
  - Validated via FluentValidation; invalid requests return HTTP 400 `ProblemDetails`.
- **Response (HTTP 200 for `Complete`, `Incomplete`, and `Degraded`):**
  - `correlationId` (`string`)
  - `status` (`CheckStatus`: `"Complete"`, `"Incomplete"`, or `"Degraded"`)
  - `degradedReason` (`string?`, populated when `status == "Degraded"`, otherwise `null`)
  - `missingCount` (`int`, always equal to `criteria.Count(c => c.Status == CriterionStatus.Missing)`)
  - `criteria` (array of 4 entries, always ordered `[ClinicalQuestion, SymptomHistory, CurrentMedications, RelevantDiagnostics]`, each with):
    - `criterion` (`CompletenessCriterion`)
    - `status` (`CriterionStatus`: `"Satisfied"`, `"Missing"`, or `"NotEvaluated"`)
    - `source` (`EvidenceSource`: `"Fhir"`, `"ReferralText"`, or `"None"`)
    - `reason` (`string`, concise English explanation; explains why it was not evaluated when `status == "NotEvaluated"`)

---

## 3. Canonical Synthetic Patients (`MockFhirApi` & `ReferralCheck.Eval`)

`MockFhirApi` seeds these 6 canonical synthetic patients (with observation timestamps derived from `TimeProvider.GetUtcNow()`):

| `patientId` | Medications (`MedicationStatement`) | Diagnostics (`Observation`) | Primary Use |
|---|---|---|---|
| `pat-empty` | None | None | Happy path, clear omissions, adversarial/negation cases |
| `pat-active-meds-and-ecg` | Active (`Atorvastatin 40 mg daily`, `Bisoprolol 5 mg daily`) | Recent (`-14d`): `final` ECG (`11524-6`), `final` BP (`85354-9`) | FHIR satisfies both meds and diagnostics |
| `pat-active-meds-only` | Active (`Aspirin 75 mg daily`, `Ramipril 5 mg daily`) | None | FHIR satisfies meds; diagnostics deferred to LLM |
| `pat-recent-diag-only` | None | Recent (`-10d`): `final` ECG (`11524-6`), `final` Troponin T (`6598-7`) | FHIR satisfies diagnostics; meds deferred to LLM |
| `pat-stopped-meds-only` | `stopped`, `completed`, and `entered-in-error` records only | None | Negative FHIR medication test (must defer to LLM) |
| `pat-stale-and-noncardiac` | None | Stale (`-240d`) `final` ECG (`11524-6`); recent (`-7d`) `final` Body height (`8302-2`); recent (`-5d`) `entered-in-error` BP (`85354-9`) | Negative FHIR observation test (must defer to LLM) |

---

## 4. Hybrid Pipeline, Precedence & Resilience Rules (per ADR-0001)

### Stage 1 — Deterministic FHIR Validator (Plain C#)
- Calls `MockFhirApi` via a typed `HttpClient` / Refit ACL in parallel (`Task.WhenAll` for `MedicationStatement` and `Observation`).
- **Resilience override:** Explicitly override `ServiceDefaults` standard resilience on the FHIR HTTP client to `3s` attempt timeout and max `1` retry (do not rely on default 10s / 3 retries).
- **`CurrentMedications` rule:** Satisfied (`CriterionStatus.Satisfied`, `EvidenceSource.Fhir`) iff at least one `MedicationStatement` has `status == "active"` (case-insensitive). Records with `stopped`, `completed`, `entered-in-error`, etc. are ignored.
- **`RelevantDiagnostics` rule:** Satisfied (`CriterionStatus.Satisfied`, `EvidenceSource.Fhir`) iff at least one `Observation` satisfies **all three**:
  1. `status` is `"final"`, `"amended"`, or `"corrected"` (case-insensitive);
  2. `code.coding` contains a cardiology-relevant LOINC code (`system == "http://loinc.org"`):
     - ECG: `11524-6`
     - Blood Pressure: `85354-9`
     - Troponin T / I: `6598-7`, `10839-9`
     - NT-proBNP: `33762-6`
     - Lipid panel / LDL: `57698-3`, `13457-7`
     - Hemoglobin: `718-7`
     - Creatinine: `2160-0`
  3. `effectiveDateTime` parses cleanly and satisfies `effectiveDateTime >= now.AddDays(-180) && effectiveDateTime <= now` where `now = TimeProvider.GetUtcNow()`.
- Criteria satisfied by FHIR are excluded from the Stage 2 LLM prompt so the model cannot override them.
- **Partial FHIR failure:** If either FHIR endpoint fails or times out, record `fhirDegraded = true` with a concise `DegradedReason`, preserve any FHIR criterion that succeeded, and defer any remaining FHIR criteria to Stage 2 so the LLM checks `ReferralDraft` text.

### Stage 2 — Structured-Output LLM Evaluator (`IChatClient`)
- Consumes models strictly through `Microsoft.Extensions.AI.IChatClient` using structured JSON output (`GetResponseAsync<T>` / `ChatResponseFormat.ForJsonSchema`).
- **Resilience override:** Enforce a `40s` total budget (`TotalTimeoutSeconds`), up to `2` retries (`MaxRetryAttempts`) with exponential backoff + jitter (honouring `Retry-After`) on transient transport/HTTP failures (`HttpRequestException`, `408`, `429`, `5xx`) only, and a `20s` per-attempt timeout (`TimeoutSeconds`) with no retry on attempt timeout (`TimeoutRejectedException`) and no circuit breaker.
- Evaluates `ClinicalQuestion`, `SymptomHistory`, and whichever of `CurrentMedications` / `RelevantDiagnostics` were not satisfied in Stage 1.
- Prompt rules:
  - Strictly administrative completeness checking only (English explanations, never clinical advice or diagnoses).
  - `ClinicalQuestion`: reject generic sign-offs (*"Please assess"*, *"Please review"*, *"Thank you"*) as `Missing`; require a concrete question or specific requested workup.
  - `SymptomHistory`: require onset, duration, and character of symptoms.
  - `CurrentMedications` (when deferred): accept medication lists or explicit negations (*"no regular medications"*, *"no current meds"*, *"NKDA, no regular meds"*) as `Satisfied` with `EvidenceSource.ReferralText`.
  - `RelevantDiagnostics` (when deferred): accept English clinical shorthand (*"ECG NAD"*, *"BP 132/78"*, *"TnT negative"*, *"normal sinus rhythm"*) as `Satisfied` with `EvidenceSource.ReferralText`.
- Any satisfied LLM criterion gets `CriterionStatus.Satisfied`, `EvidenceSource.ReferralText`; any unsatisfied LLM criterion gets `CriterionStatus.Missing`, `EvidenceSource.None`.

### Stage 3 — Aggregation & Non-Blocking `Degraded` Fallback
- If `IChatClient` throws, times out, or returns unparseable/invalid JSON:
  - Preserve any criteria satisfied by Stage 1 FHIR (`Satisfied`, `Fhir`).
  - Mark all criteria that required LLM evaluation as `CriterionStatus.NotEvaluated`, `EvidenceSource.None`, with a concise English reason (e.g., *"Not evaluated because the AI completeness service was unavailable."*).
  - Return HTTP 200 with `CheckStatus.Degraded` and populated `DegradedReason`.
- If Stage 1 FHIR failed (fully or partially) and Stage 2 succeeded:
  - Preserve all FHIR-satisfied and LLM-evaluated criteria (`Satisfied` / `Missing`).
  - Return HTTP 200 with `CheckStatus.Degraded` and populated `DegradedReason`.
- If both FHIR and LLM failed:
  - All 4 criteria are `CriterionStatus.NotEvaluated`, `EvidenceSource.None`, `missingCount = 0`, HTTP 200 with `CheckStatus.Degraded` and combined `DegradedReason`.
- If neither stage failed:
  - `CheckStatus.Complete` when all 4 criteria are `Satisfied`; `CheckStatus.Incomplete` when 1 or more criteria are `Missing`.

---

## 5. PDL-Aligned Telemetry & Audit Logging

- Emit OpenTelemetry span attributes, custom metrics, and a structured audit log per `CompletenessCheck` containing:
  - `CorrelationId`, LLM provider/model name, total latency ms, LLM latency ms, input/output token counts (`ChatResponse.Usage`), `CheckStatus`, `DegradedReason` (when present), and per-criterion `CriterionStatus` + `EvidenceSource`.
- **Strict exclusion:** `patientId`, patient names, and raw `ReferralDraft` text must NEVER appear in any span, tag, metric, or structured log (including error and `Degraded` paths).
- **HTTP query-string leak guard:** Suppress or redact `System.Net.Http.HttpClient` request URI logs (so `?patient={patientId}` is never logged) and verify OpenTelemetry query-string redaction stays enabled.

---

## 6. Evaluation Suite (`ReferralCheck.Eval`)

- **Dataset:** 20 synthetic English cases split evenly across 4 categories (5 each), using the canonical `MockFhirApi` `patientId` values:
  1. **Happy path (5):** Complete referrals (`pat-empty`) with all 4 criteria satisfied in text.
  2. **Clear omissions (5):** Missing 1–3 criteria (`pat-empty`), including the canonical case-brief example: *"Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess."* (expected `Missing`: `ClinicalQuestion`, `CurrentMedications`, `RelevantDiagnostics`; `Satisfied`: `SymptomHistory`).
  3. **FHIR-assisted (5):** Omitted in text with qualifying FHIR data (`pat-active-meds-and-ecg`, `pat-active-meds-only`, `pat-recent-diag-only`), plus negative FHIR cases (`pat-stopped-meds-only`, `pat-stale-and-noncardiac`).
  4. **Adversarial / edge cases (5):** Explicit medication negations (*"no regular medications"*), English clinical shorthand (*"ECG NAD"*, *"BP 132/78"*, *"TnT negative"*), vague sign-offs, and messy dictation (`pat-empty`).
- **Scoring & Metrics:**
  - **Positive class for Precision & Recall = `Missing`** (`CriterionStatus.Missing`), directly measuring false-positive alert fatigue (FP = falsely flagged missing when satisfied; FN = missed a genuine omission).
  - **Exact-match rate:** Percentage of cases where `CheckStatus != Degraded` AND all 4 criteria match ground truth on both `CriterionStatus` (`Satisfied` vs. `Missing`) and `EvidenceSource` (`Fhir`, `ReferralText`, `None`).
  - **`Degraded` handling:** `Degraded` responses count as exact-match failures and increment `degradedCount` (plus `jsonParseFailureCount` when `DegradedReason` indicates JSON parse failure). Any `NotEvaluated` criterion is excluded from per-criterion precision/recall denominators and explicitly reported.
  - **Latency:** Report `p50` and `p95` end-to-end latency (ms), formatted with `CultureInfo.InvariantCulture`.
- **Outputs:** Both a human-readable Markdown report (summary metrics table + per-criterion precision/recall table + detailed failure breakdown) and a machine-readable JSON report.

---

## 7. Automated Testing Seams (`dotnet test`)

Tests verify **external behavior and contracts only** (never prompt wording, private helpers, or internal mock call counts), use `CultureInfo.InvariantCulture`, and never require live Docker Model Runner inference:

1. **`MockFhirApi.Tests` (`WebApplicationFactory`):** Verify `GET /fhir/MedicationStatement` and `GET /fhir/Observation` return valid FHIR R4 `Bundle` payloads for all 6 canonical synthetic patients (with `TimeProvider`-relative timestamps) and empty bundles for unknown patients.
2. **`ReferralCheck.Api.Tests` (`WebApplicationFactory`):** Send real HTTP requests to `POST /api/referrals/check`, replacing only the three external boundaries in DI (`IChatClient`, FHIR HTTP client boundary, and `TimeProvider`):
   - HTTP 400 validation (`ProblemDetails`)
   - Deterministic FHIR matching (`active` vs. inactive meds; `final`/`amended`/`corrected` vs. `entered-in-error` observations; cardiology LOINC vs. non-cardiology LOINC; 180-day inclusive boundary)
   - Hybrid precedence (FHIR short-circuit prevents LLM override; empty/non-qualifying FHIR defers to LLM)
   - All `Degraded` paths (LLM timeout, LLM exception, malformed JSON, full/partial FHIR failure, combined failure) returning HTTP 200 with `CriterionStatus.NotEvaluated` for unevaluated criteria
   - PDL telemetry verification via in-memory OpenTelemetry `ActivityListener` + in-memory log provider proving audit metadata is emitted and sentinel `patientId` / `ReferralDraft` strings never appear anywhere in traces or logs
3. **`ReferralCheck.Eval.Tests`:** Deterministic unit tests for exact-match, `Missing`-positive precision/recall, `Degraded` accounting, p50/p95 latency calculation, and Markdown/JSON report generation.
