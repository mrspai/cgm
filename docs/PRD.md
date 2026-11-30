# PRD: Referral Completeness Check Prototype (IN-01 Case Study)

## Problem Statement
When general practitioners (GPs) send referrals to specialist clinics (e.g., cardiology), roughly 1 in 5 are returned due to missing information—such as current medications, relevant diagnostic results, or a clear clinical question. This delays patient care by weeks and creates rework for both primary care and specialist clinics.

Before investing in a full product build, IN-01 needs a focused, 3-hour prototype and automated evaluation harness to prove whether a hybrid EHR + LLM approach can reliably detect missing referral information without causing alert fatigue or violating healthcare compliance boundaries.

## Solution
Build a .NET Aspire-orchestrated prototype for **Cardiology referrals** that checks a `ReferralDraft` before it is sent. The system enriches the `ReferralDraft` with structured patient data from a mocked FHIR R4 API (`MockFhirApi`) and evaluates the unstructured referral text using a local LLM via Docker Model Runner behind `Microsoft.Extensions.AI` (`IChatClient`).

The prototype returns a structured `CompletenessCheck` containing `CheckStatus` (`Complete`, `Incomplete`, or `Degraded`), per-criterion `CriterionStatus` (`Satisfied`, `Missing`, or `NotEvaluated`), `EvidenceSource` (`Fhir`, `ReferralText`, or `None`), and concise English reasoning. An automated standalone evaluation runner (`ReferralCheck.Eval`) executes a 20-case synthetic English dataset against the live service and reports objective precision, recall, exact-match rate, and latency metrics.

Exact HTTP schemas, FHIR LOINC matching rules, resilience timeouts, seeded patient archetypes, and evaluation scoring rules are maintained in [`.scratch/referral-completeness-check/spec.md`](../.scratch/referral-completeness-check/spec.md).

## User Stories
1. As a GP drafting a cardiology referral, I want the system to check my draft before I send it, so that I catch missing information immediately instead of waiting weeks for a rejection.
2. As a GP, I want the system to automatically check the patient's structured EHR record (medications and recent diagnostics), so that I am not flagged for omitting data that already exists in the EHR.
3. As a GP, I want each missing criterion to include a brief, concrete explanation, so that I know exactly what to add without reading a wall of text.
4. As a GP, I want the referral check to be non-blocking when the AI or EHR service is slow or unavailable, so that my clinical workflow is never halted by an outage.
5. As an IN-01 Lead Developer, I want to run an automated evaluation suite of 20 synthetic referrals against the prototype, so that I can measure precision, recall, and latency objectively instead of relying on a cherry-picked demo.
6. As an IN-01 Lead Developer, I want the evaluation report to highlight specific failure cases, so that I can analyze why the model failed and communicate honest trade-offs to stakeholders.
7. As an IN-01 Lead Developer, I want full OpenTelemetry distributed tracing and structured audit logging visible in the .NET Aspire Dashboard, so that I can verify PDL-aligned traceability without logging raw patient data.
8. As an Acme platform engineer, I want the LLM client to sit behind a standard `IChatClient` abstraction, so that the prototype can run locally on Docker Model Runner while a future production version can swap to the Acme AI Gateway API with only a configuration change.

## Architecture & Scope

### Modules
- **AppHost (`src/apphost.cs`, single-file .NET Aspire AppHost):** Orchestrates `MockFhirApi` and `ReferralCheck.Api` with unified service discovery, OpenTelemetry Dashboard, and Docker Model Runner wiring (`http://localhost:12434/engines/llama.cpp/v1`, `ai/qwen2.5:7B-Q4_K_M` by default, configurable endpoint/model)—no separate `AppHost` `.csproj`.
- **ServiceDefaults (`src/ServiceDefaults`):** Shared OpenTelemetry tracing, metrics, health checks, service discovery, and HTTP resilience.
- **MockFhirApi (`src/MockFhirApi`):** FastEndpoints API serving synthetic FHIR R4 `Bundle` responses for medications and observations.
- **ReferralCheck.Api (`src/ReferralCheck.Api`):** Core orchestration service exposing `POST /api/referrals/check` (deterministic FHIR check first, structured `IChatClient` check second, non-blocking `Degraded` fallback, and PDL-safe audit telemetry).
- **ReferralCheck.Eval (`src/ReferralCheck.Eval`):** Standalone console app (`dotnet run --project src/ReferralCheck.Eval`) that runs 20 synthetic English cases over HTTP and writes Markdown + JSON evaluation reports.

### Riskiest Technical Assumption
Whether combining deterministic FHIR R4 checks with a small structured-output LLM can accurately classify the 4 cardiology criteria on noisy, shorthand, or negated clinical text without false-positive alert fatigue, JSON schema parse failures, or unacceptable latency. The prototype tests this directly via `ReferralCheck.Eval`.

### Core Domain Contract (Cardiology Scope)
Canonical domain terms are defined in [`GLOSSARY.md`](../GLOSSARY.md). Every `ReferralDraft` is evaluated against 4 `CompletenessCriterion` items:
1. `ClinicalQuestion` — Clear clinical question or specific requested action for the specialist (generic sign-offs like *"Please assess"* or *"Please review"* count as missing).
2. `SymptomHistory` — Onset, duration, and character of symptoms.
3. `CurrentMedications` — `active` FHIR `MedicationStatement`, or explicitly stated in text (including explicit negations like *"no regular medications"*).
4. `RelevantDiagnostics` — Finalized cardiology-relevant FHIR `Observation` within 180 days, or explicitly stated in text (including English clinical shorthand like *"ECG NAD"* or *"BP 130/80"*).

### Local vs. Production Integration Boundaries
- **AI Prototype (In Scope):** Docker Model Runner (OpenAI-compatible API) consumed through `Microsoft.Extensions.AI` (`IChatClient`), with a config-only endpoint/model/API-key switch to an external OpenAI-compatible gateway.
- **AI Production (Target Architecture):** Acme AI Gateway (Swedish data centre) accessed via an OpenAI-compatible `IChatClient` configuration without changing domain logic.
- **EHR Production (Target Architecture):** Acme EHR exposes FHIR R4 REST (patients, referrals, observations, notes) and HL7 v2 lab messages; in production, HL7 v2 lab feeds normalize into the FHIR `Observation` / read model used by `RelevantDiagnostics`. In the prototype, `MockFhirApi` serves synthetic FHIR R4 responses directly.

### Case Study Deliverables
- Working prototype + deterministic automated tests (`dotnet test`)
- 20-case synthetic evaluation suite and captured Markdown/JSON reports (`ReferralCheck.Eval`)
- Root `README.md` with run/demo instructions and `.http` request examples
- Architecture Decision Record: [`docs/adr/0001-hybrid-fhir-llm-completeness-check.md`](adr/0001-hybrid-fhir-llm-completeness-check.md)
- Architecture documentation ([`docs/architecture.md`](architecture.md)) and solution overview ([`docs/overview.md`](overview.md)) in GitHub-rendered Markdown with Mermaid diagrams
- AI work log: [`docs/ai-work-log.md`](ai-work-log.md)

## Out of Scope
- Production integration with the Acme AI Gateway API or real EHR FHIR/HL7 v2 endpoints.
- Ollama (local installation or Dockerized Ollama container orchestration inside `AppHost`)—Docker Model Runner's OpenAI-compatible endpoint wired in `AppHost` is used instead.
- Authentication, authorization (SITHS/BankID), and real PDL persistent audit storage.
- Frontend UI (the Aspire Dashboard, `.http` demo requests, and Eval CLI output serve as the demo surface).
- Specialties other than Cardiology, and non-English referral text.
- Clinical decision support or diagnostic advice (strictly administrative completeness checking to stay outside high-risk MDR classes).
- Real patient data of any kind.

## Settled Decisions
- **LLM Provider Strategy:** Docker Model Runner wired in `AppHost` by default (`http://localhost:12434/engines/llama.cpp/v1`, `ai/qwen2.5:7B-Q4_K_M`, configurable) via `Microsoft.Extensions.AI` (`IChatClient` OpenAI-compatible client), allowing a configuration-only switch (endpoint, model, API key) to the Acme AI Gateway API in production with zero domain or provider-code changes.
- **Language:** English-only for all 20 synthetic `ReferralDraft` cases and `CompletenessCheck` explanations.
- **Hybrid Precedence & Fallback:** Per [`ADR-0001`](adr/0001-hybrid-fhir-llm-completeness-check.md)—qualifying FHIR data short-circuits to `EvidenceSource = Fhir`; any AI or FHIR outage returns HTTP 200 with `CheckStatus = Degraded`, `DegradedReason`, and `CriterionStatus = NotEvaluated` for unevaluated criteria.
- **PDL Telemetry Boundary:** Exclude both raw `ReferralDraft` text and `patientId` from all OTel traces, metrics, and structured logs (including HTTP client query logs).
- **Eval Runner Format:** Standalone console app (`ReferralCheck.Eval`), keeping `dotnet test` fast and deterministic.
- **Timebox Guardrail:** Strict 3-hour total budget (including Markdown presentation/architecture docs with Mermaid diagrams, ADR, and AI work log; no PDF/PPTX/binary doc exports)—any feature that risks blowing the ~90-minute coding budget must be cut.
