# PRD: Referral Completeness Check Prototype (IN-01 Case Study)

## Problem Statement
When general practitioners (GPs) send referrals to specialist clinics (e.g., cardiology), roughly 1 in 5 are returned due to missing information—such as current medications, relevant diagnostic results, or a clear clinical question. This delays patient care by weeks and creates rework for both primary care and specialist clinics.

Before investing in a full product build, IN-01 needs a focused, 3-hour prototype and automated evaluation harness to prove whether a hybrid EHR + LLM approach can reliably detect missing referral information without causing alert fatigue or violating healthcare compliance boundaries.

## Solution
Build a .NET Aspire-orchestrated prototype for **Cardiology referrals** that checks a draft referral before it is sent. The system enriches the referral with structured patient data from a mocked FHIR R4 API (medications and recent diagnostics) and evaluates the unstructured referral text using a local LLM via Ollama.

The prototype returns a structured completeness assessment listing missing required criteria, reasoning, and whether each item was satisfied by structured FHIR data or free text. An automated evaluation runner executes a 20-case synthetic dataset (including tricky edge cases) against the service and reports objective precision, recall, exact-match rate, and latency metrics.

## User Stories
1. As a GP drafting a cardiology referral, I want the system to check my draft before I send it, so that I catch missing information immediately instead of waiting weeks for a rejection.
2. As a GP, I want the system to automatically check the patient's structured EHR record (medications and recent diagnostics), so that I am not flagged for omitting data that already exists in the EHR.
3. As a GP, I want each missing item to include a brief, concrete explanation, so that I know exactly what to add without reading a wall of text.
4. As a GP, I want the referral check to be non-blocking when the AI service is slow or unavailable, so that my clinical workflow is never halted by an AI outage.
5. As an IN-01 Lead Developer, I want to run an automated evaluation suite of 20 synthetic referrals against the prototype, so that I can measure precision, recall, and latency objectively instead of relying on a cherry-picked demo.
6. As an IN-01 Lead Developer, I want the evaluation report to highlight specific failure cases, so that I can analyze why the model failed and communicate honest trade-offs to stakeholders.
7. As an IN-01 Lead Developer, I want full OpenTelemetry distributed tracing and structured audit logging visible in the .NET Aspire Dashboard, so that I can demonstrate PDL-aligned traceability (without logging raw patient data) during the interview.
8. As an Acme platform engineer, I want the LLM client to sit behind a standard `IChatClient` abstraction, so that the prototype can run locally on Ollama while a future production version can swap to the Acme AI Gateway API with only a DI configuration change.

## Implementation Decisions

### Architecture & Modules
- **AppHost (.NET Aspire):** Orchestrates the local Ollama container/model resource (`CommunityToolkit.Aspire.Hosting.Ollama`), the Mock FHIR API, and the Referral Check API, providing unified service discovery and the OpenTelemetry Dashboard.
- **ServiceDefaults:** Shared OpenTelemetry tracing, metrics, health checks, and standard HTTP resilience (timeouts/retries) across services.
- **MockFhirApi:** FastEndpoints API serving synthetic FHIR R4-shaped patient context (current medications and recent observations/diagnostics such as ECG, blood pressure, and labs) keyed by synthetic `patientId`.
- **ReferralCheck.Api:** Core orchestration service exposing a single HTTP endpoint to validate a referral.
  - **Deterministic FHIR Validator:** Evaluates structured FHIR data in plain C# first to determine whether `CurrentMedications` and `RelevantDiagnostics` are already satisfied before invoking the LLM.
  - **LLM Completeness Evaluator:** Uses `Microsoft.Extensions.AI` (`IChatClient` backed locally by `CommunityToolkit.Aspire.OllamaSharp`) with strict JSON schema / structured output to evaluate unstructured referral text for remaining criteria (`ClinicalQuestion`, `SymptomHistory`, and any medication/diagnostic info mentioned in prose when absent from FHIR).
  - **Audit Logging:** Emits structured OTel events/metrics containing correlation ID, model name, latency, input/output token counts (for cost-per-call visibility), and completeness result—explicitly excluding raw referral text and patient identifiers.
- **ReferralCheck.Eval:** Standalone console runner (or test harness) that loads 20 synthetic test cases, calls `ReferralCheck.Api`, compares structured responses against ground-truth labels, and outputs a Markdown/JSON evaluation report.

### Riskiest Technical Assumption
Whether combining deterministic FHIR R4 checks with a small structured-output LLM can accurately classify the 4 cardiology criteria on noisy, shorthand, or negated clinical text without false-positive alert fatigue, JSON schema parse failures, or unacceptable latency. The prototype tests this directly via `ReferralCheck.Eval`.

### Core Domain Contract (Cardiology Scope)
Every referral is evaluated against 4 binary criteria:
1. `ClinicalQuestion` — Clear reason or question for the specialist.
2. `SymptomHistory` — Onset, duration, and character of symptoms.
3. `CurrentMedications` — Present in FHIR or explicitly stated in text (including explicit negations like "no medications").
4. `RelevantDiagnostics` — Relevant ECG, BP, or lab values present in FHIR or explicitly stated in text.

### Local vs. Production Integration Boundaries
- **AI Prototype (In Scope):** Local Ollama model managed via .NET Aspire, consumed through `Microsoft.Extensions.AI` (`IChatClient`).
- **AI Production (Target Architecture):** Acme AI Gateway (Swedish data centre) accessed via an OpenAI-compatible or custom `IChatClient` implementation, swapped via configuration/DI without changing domain logic.
- **EHR Production (Target Architecture):** Acme EHR exposes FHIR R4 REST (patients, referrals, observations, notes) and HL7 v2 lab messages; in production, HL7 v2 lab feeds normalize into the FHIR Observation / read model used by `RelevantDiagnostics`. In the prototype, `MockFhirApi` serves synthetic FHIR R4 responses directly.

## Testing Decisions
- **Unit / Integration Tests:** Test external behavior only—specifically the deterministic FHIR validation logic (ensuring FHIR data prevents false-positive missing flags) and the graceful degradation path when the AI client times out or fails. Do not write tests that assert on internal prompt strings or mock internals.
- **AI Evaluation Suite (`ReferralCheck.Eval`):** The primary quality gate for non-deterministic behavior. Runs 20 synthetic cases split across 4 categories:
  1. Happy path (complete referrals)
  2. Clear omissions (missing 1–2 criteria, including the case brief's canonical example: *"Referral to cardiology. 67-year-old man with chest pain on exertion for 3 months. Please assess."*)
  3. FHIR-assisted (omitted in text, present in `MockFhirApi`)
  4. Adversarial / edge cases (negations like "inga läkemedel", Swedish clinical shorthand like "EKG u.a.", vague questions, messy dictation)
- **Reported Metrics:** Exact-match rate, per-criterion precision and recall, p50/p95 latency, and JSON schema parse failure count.

## Out of Scope
- Production integration with the Acme AI Gateway API or real EHR FHIR/HL7 v2 endpoints.
- Authentication, authorization (SITHS/BankID), and real PDL persistent audit storage.
- Frontend UI (the Aspire Dashboard and Eval CLI output serve as the demo surface).
- Specialties other than Cardiology.
- Clinical decision support or diagnostic advice (strictly limited to administrative completeness checking to stay outside high-risk MDR classes).
- Real patient data of any kind.

## Further Notes & Open Decisions (For Grilling)
- **Local Ollama Model Selection:** Which model balances Swedish/English clinical comprehension, reliable structured JSON output, and fast local inference on this machine (e.g., `qwen2.5:7b`, `llama3.1:8b`, `mistral`, or `gemma2`)?
- **Language of Synthetic Data:** Should all 20 synthetic referrals be in Swedish (matching CGM/PDL context), English, or a deliberate mix?
- **Deterministic vs. LLM Precedence:** If FHIR returns an empty medication list, should the deterministic rule immediately mark `CurrentMedications` as missing, or always defer to the LLM to check for prose negations ("inga stående läkemedel")?
- **Timeout & Fallback Contract:** What exact HTTP response shape should `ReferralCheck.Api` return when Ollama times out—HTTP 200 with a `CheckSkipped` / `Degraded` status flag, or HTTP 503?
- **Eval Runner Format:** Standalone console app (`dotnet run`) vs. xUnit test project for running the 20-case eval suite?
- **Timebox Guardrail:** Strict 3-hour total budget (including Markdown presentation/architecture docs with Mermaid diagrams, ADR, and AI work log; no PDF/PPTX/binary doc exports)—any feature that risks blowing the ~90-minute coding budget must be cut.