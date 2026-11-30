# 02: ReferralCheck.Api Hybrid Pipeline (Validation, FHIR & Structured LLM)

**What to build:** Implement `POST /api/referrals/check` in `ReferralCheck.Api` using FastEndpoints (v7+) and vertical-slice structure: FluentValidation input checks, Stage 1 parallel deterministic FHIR evaluation, Stage 2 structured-output `IChatClient` evaluation, and OpenAI-compatible DI wiring (Docker Model Runner default via `AppHost`, config-only endpoint/model/API key switch for Acme AI Gateway).

**Blocked by:** 01: Foundation, Aspire AppHost & MockFhirApi

**Status:** done

- [x] `POST /api/referrals/check` accepts `patientId`, `referralText`, and optional `correlationId` (auto-generated GUID when omitted), returns HTTP 400 `ProblemDetails` on empty/missing required fields, and serializes all enums as strings (`JsonStringEnumConverter`)
- [x] Stage 1 calls `MockFhirApi` (`MedicationStatement` and `Observation`) in parallel with an explicit resilience override (`3s` attempt timeout, max `1` retry)
- [x] Deterministic FHIR rules match `spec.md`: `CurrentMedications` requires `status == "active"`; `RelevantDiagnostics` requires `status` in `final|amended|corrected`, a cardiology LOINC code from `spec.md`, and `effectiveDateTime` inclusively within 180 days of `TimeProvider.GetUtcNow()`
- [x] Stage 2 consumes models strictly via `Microsoft.Extensions.AI.IChatClient` (`Microsoft.Extensions.AI.OpenAI`) with strict JSON structured output (`GetResponseAsync<T>` / `ChatResponseFormat.ForJsonSchema`), `0` retries, and configurable single-attempt timeout (`30s` default); DI configures `Endpoint`, `Model`, and optional `ApiKey` so local Docker Model Runner and Acme AI Gateway share the same OpenAI-compatible client path via config only
- [x] Criteria satisfied by Stage 1 FHIR (`CriterionStatus.Satisfied`, `EvidenceSource.Fhir`) are excluded from the LLM prompt and cannot be overridden; remaining criteria evaluate strictly for administrative completeness (rejecting vague sign-offs like *"Please assess"*, accepting explicit medication negations and English clinical shorthand)
- [x] Response returns HTTP 200 with `correlationId`, `status` (`Complete` or `Incomplete`), `missingCount`, and all 4 ordered `criteria` entries (`criterion`, `status`, `source`, `reason`)
- [x] `ReferralCheck.Api.Tests` (`WebApplicationFactory` stubbing `IChatClient`, FHIR HTTP boundary, and `TimeProvider`) verifies HTTP 400 validation, FHIR active/inactive meds, FHIR observation status/LOINC/180-day boundaries, FHIR short-circuit precedence, and LLM deferral

## Comments

- Implemented on `ticket/02-referral-check-api-hybrid-pipeline` (`6aa1476`), merged to `feat/referral-completeness-check` (`1c3cb15`), and refined in `fix/code-review-issues` (`6ca192e`, merged `dd27ef0`).
