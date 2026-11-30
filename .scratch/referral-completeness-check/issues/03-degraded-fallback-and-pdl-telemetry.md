# 03: Non-Blocking Degraded Fallback & PDL-Safe Telemetry

**What to build:** Harden `POST /api/referrals/check` so downstream AI or EHR failures never block a GP (HTTP 200 `CheckStatus.Degraded` with `CriterionStatus.NotEvaluated` for unevaluated criteria) and add PDL-compliant OpenTelemetry tracing, metrics, and structured audit logging with verified redaction of `patientId` and `ReferralDraft` text (including HTTP client query-string logs).

**Blocked by:** 02: ReferralCheck.Api Hybrid Pipeline (Validation, FHIR & Structured LLM)

**Status:** done

- [x] When `IChatClient` throws, times out, or returns malformed/unparseable JSON, `POST /api/referrals/check` returns HTTP 200 with `status = Degraded`, populated `degradedReason`, Stage 1 FHIR findings preserved (`Satisfied`, `Fhir`), and unevaluated criteria marked `status = NotEvaluated`, `source = None`
- [x] When `MockFhirApi` fails or times out (fully or partially), `POST /api/referrals/check` returns HTTP 200 with `status = Degraded`, populated `degradedReason`, any succeeded FHIR finding preserved, and remaining criteria evaluated by Stage 2 LLM from `ReferralDraft` text
- [x] When both `MockFhirApi` and `IChatClient` fail, `POST /api/referrals/check` returns HTTP 200 with `status = Degraded`, `missingCount = 0`, all 4 criteria `NotEvaluated`, and combined `degradedReason`
- [x] Every `CompletenessCheck` emits OTel span attributes, custom metrics, and a structured audit log containing `CorrelationId`, provider/model name, total and LLM latency, input/output token counts (`ChatResponse.Usage`), `CheckStatus`, `DegradedReason` (if any), and per-criterion `CriterionStatus` + `EvidenceSource`
- [x] `patientId`, patient names, and raw `ReferralDraft` text never appear in any OTel span, tag, metric, or structured log—including `System.Net.Http.HttpClient` request logs (`?patient=...`) and error/degraded paths
- [x] `ReferralCheck.Api.Tests` verifies every `Degraded` failure path and uses an in-memory OpenTelemetry `ActivityListener` + log capture to prove audit metadata is emitted and sentinel `patientId` / `ReferralDraft` values never leak

## Comments

- Implemented on `ticket/03-degraded-fallback-and-pdl-telemetry` (`43710be`), merged to `feat/referral-completeness-check` (`deca308`), and strengthened in `fix/code-review-issues` (`6ca192e`, merged `dd27ef0`) to degrade on partial/empty/duplicate LLM `criteria` JSON arrays (`LlmCompletenessEvaluatorTests`).
