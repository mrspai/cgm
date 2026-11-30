# ADR-0001: Hybrid Deterministic FHIR + Structured-Output LLM for Referral Completeness Checks

**Date:** 2026-11-26  
**Status:** Accepted

## Context

Roughly 1 in 5 cardiology referrals from primary care are returned due to missing administrative information (`ClinicalQuestion`, `SymptomHistory`, `CurrentMedications`, `RelevantDiagnostics`). To avoid alert fatigue, the pre-send `CompletenessCheck` must account for structured data already present in the EHR (FHIR R4) while also understanding unstructured `ReferralDraft` prose (including explicit negations such as *"no regular medications"*). At the same time, the prototype must stay strictly administrative (outside high-risk MDR clinical decision support), never block the GP during an AI or EHR outage, keep patient identifiers and raw referral text out of telemetry/logs (PDL), and transition cleanly from local Docker Model Runner to the Acme AI Gateway in production.

## Options Considered

1. **Pure LLM (pass FHIR JSON + referral text into one prompt):** Simplest orchestration, but increases token cost and latency, risks LLM hallucination/false-positive missing flags on structured EHR data, and sends more patient context to the model than necessary.
2. **Pure deterministic rules / regex:** Zero AI latency and fully predictable, but brittle on free-text clinical shorthand, negation phrasing, and distinguishing vague sign-offs (*"Please assess"*) from concrete clinical questions.
3. **Hybrid deterministic FHIR short-circuit + structured-output LLM behind `IChatClient`:** Evaluate structured FHIR data first in C#, short-circuit satisfied criteria, and invoke the LLM only for remaining unstructured criteria with a non-blocking `Degraded` fallback.

## Decision

Adopt **Option 3 (Hybrid Deterministic FHIR + Structured-Output LLM)**:

- **FHIR short-circuit first:** In plain C#, evaluate `active` FHIR `MedicationStatement` records for `CurrentMedications` and finalized cardiology-relevant FHIR `Observation` records within the last 180 days for `RelevantDiagnostics`. When satisfied, record `CriterionStatus = Satisfied` with `EvidenceSource = Fhir` and exclude those criteria from LLM evaluation. When empty or non-qualifying, defer to the LLM to check `ReferralDraft` text (including explicit negations).
- **Structured LLM via `IChatClient`:** Use `Microsoft.Extensions.AI` (`IChatClient` OpenAI-compatible client) with strict JSON structured output for `ClinicalQuestion`, `SymptomHistory`, and any FHIR-unsatisfied criteria. Local development defaults to Docker Model Runner wired in `src/apphost.cs` (`http://localhost:12434/engines/llama.cpp/v1`, `ai/qwen2.5:7B-Q4_K_M`, configurable endpoint and model), with a configuration-only switch (endpoint, model, API key) to the Acme AI Gateway LLM API in production.
- **Non-blocking degradation:** Enforce a `20s` per-attempt timeout, `40s` total budget, and up to `2` transient-only retries (`HttpRequestException`, `408`, `429` with `Retry-After`, `5xx`; no retry on attempt timeout, no circuit breaker) on `IChatClient` (all configurable via `LlmOptions`), and a `3s` timeout on `MockFhirApi` (max `1` retry). Any downstream AI or FHIR failure returns HTTP 200 with `CheckStatus = Degraded`, a `DegradedReason`, partial `Satisfied`/`Missing` results preserved, and unevaluated criteria marked `CriterionStatus = NotEvaluated`—never blocking the GP.
- **PDL privacy boundary:** Omit `patientId` and raw `ReferralDraft` text from all OpenTelemetry traces, metrics, and structured logs (including HTTP client query-string logs); log only `CorrelationId`, model name, latency, token counts, `CheckStatus`, and per-criterion `CriterionStatus` + `EvidenceSource`.

## Consequences

- **Positive:** Eliminates false-positive missing flags when EHR data is present; minimizes data sent to the LLM; keeps GP workflow resilient to AI/EHR outages; isolates provider lock-in to DI configuration.
- **Negative / Risks:** Two-stage evaluation requires careful precedence testing and an automated evaluation suite (`ReferralCheck.Eval`) to catch LLM drift on edge cases; stale or miscoded FHIR records could still require future clinical tuning of the 180-day window and cardiology LOINC code list.
