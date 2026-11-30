# Architecture — Referral Completeness Check

This document describes the runtime architecture, request evaluation pipeline, and the explicit differences between the **local prototype** and the **production target** at Acme Corp. For the core architectural decision and trade-offs, see [ADR-0001](adr/0001-hybrid-fhir-llm-completeness-check.md). Canonical domain terms are defined in [GLOSSARY.md](../GLOSSARY.md).

---

## 1. Hybrid Evaluation Pipeline

`ReferralCheck.Api` exposes `POST /api/referrals/check` as a vertical slice (`src/ReferralCheck.Api/Features/CheckReferral/`) that combines explicit input validation, deterministic EHR lookup, structured-output LLM classification, and non-blocking degradation:

```mermaid
sequenceDiagram
    participant Caller as Caller (demo.http / GP EHR UI)
    participant API as ReferralCheck.Api
    participant Val as CheckReferralValidator (FluentValidation)
    participant FHIR as FHIR R4 Endpoint
    participant LLM as IChatClient (OpenAI-Compatible)

    Caller->>API: POST /api/referrals/check
    API->>Val: Validate patientId & referralText
    alt Invalid request
        Val-->>Caller: HTTP 400 ProblemDetails
    else Valid request
        par Stage 1 — Parallel FHIR (3s attempt, max 1 retry)
            API->>FHIR: GET /fhir/MedicationStatement?patient=...
            API->>FHIR: GET /fhir/Observation?patient=...
        end
        Note over API: Short-circuit active meds and finalized cardiology LOINC observations <= 180 days
        alt Remaining criteria exist
            API->>LLM: Stage 2 — Structured JSON prompt (20s attempt, 40s total, max 2 transient retries)
            alt Valid JSON schema response
                LLM-->>API: Satisfied or Missing per remaining criterion
                API-->>Caller: HTTP 200 Complete / Incomplete (or Degraded if FHIR failed)
            else Timeout, error, or invalid JSON
                API-->>Caller: HTTP 200 Degraded (FHIR findings kept, AI criteria NotEvaluated)
            end
        else All criteria satisfied by FHIR
            API-->>Caller: HTTP 200 Complete
        end
    end
```

### Stage Responsibilities

1. **Request Validation (`CheckReferralValidator`):** Explicitly bound in `CheckReferralEndpoint.Configure()` via `Validator<CheckReferralValidator>()` using FluentValidation (`Validator<CheckReferralRequest>`). Missing or whitespace `patientId` / `referralText` returns HTTP 400 `application/problem+json` (`ProblemDetails`) before any downstream calls.
2. **Stage 1 — Deterministic FHIR Short-Circuit (`FhirCompletenessEvaluator`):**
   - Queries `MedicationStatement` and `Observation` in parallel using `FhirClient`.
   - Marks `CurrentMedications` as `Satisfied` (`EvidenceSource = Fhir`) when at least one `active` medication exists.
   - Marks `RelevantDiagnostics` as `Satisfied` (`EvidenceSource = Fhir`) when at least one `final`/`amended`/`corrected` cardiology-relevant LOINC observation exists within 180 days.
   - Satisfied FHIR criteria are never sent to the LLM, preventing false-positive omissions and reducing token count.
3. **Stage 2 — Structured-Output LLM (`LlmCompletenessEvaluator`):**
   - Consumes `Microsoft.Extensions.AI.IChatClient` backed by `OpenAI.Chat.ChatClient`.
   - Requests strict JSON schema output (`Temperature = 0`) only for criteria not already satisfied by FHIR (`ClinicalQuestion`, `SymptomHistory`, and any remaining FHIR criteria).
4. **Stage 3 — Non-Blocking Fallback & Telemetry (`ReferralCheckTelemetry`):**
   - Any FHIR failure/timeout or LLM timeout/error/malformed JSON returns **HTTP 200** with `CheckStatus = Degraded`, a `DegradedReason`, any valid Stage 1 findings preserved, and unevaluated criteria marked `CriterionStatus = NotEvaluated`.
   - Emits `CompletenessCheck` traces, metrics, and audit log (`EventId = 1001`) while excluding `patientId` and raw `referralText`.

---

## 2. Local Setup vs. Production Target

### Local Prototype Topology

The local setup runs as a single self-contained Aspire application (`src/apphost.cs`) with synthetic patient data and a local quantized model:

```mermaid
flowchart LR
    Caller["demo.http / ReferralCheck.Eval"] -->|"POST /api/referrals/check (HTTP)"| API["ReferralCheck.Api"]
    API -->|"GET MedicationStatement & Observation (Service Discovery)"| MockFHIR["MockFhirApi (6 Seeded Patients)"]
    API -->|"IChatClient OpenAI-Compatible (HTTP)"| DMR["Docker Model Runner (localhost:12434 / ai/qwen2.5:7B-Q4_K_M)"]
    API -->|"OTel Traces, Metrics & Sanitized Logs"| Dash["Aspire Dashboard (Local OTLP)"]
    MockFHIR -->|"OTel Traces & Suppressed Query Logs"| Dash
```

### Production Target Topology

In production at Acme Corp, the exact same `ReferralCheck.Api` evaluation core sits behind clinical authentication and talks to enterprise EHR and AI infrastructure:

```mermaid
flowchart LR
    GP["GP Workstation (EHR UI + SITHS Auth)"] -->|"POST /api/referrals/check (HTTPS + Bearer)"| API["ReferralCheck.Api"]
    API -->|"GET MedicationStatement & Observation (mTLS / OAuth2)"| FHIR["Acme EHR FHIR R4 API"]
    LAB["Lab System (HL7 v2 ORU^R01)"] -->|"HL7 v2 Messages"| NORM["HL7-to-FHIR Lab Normalizer"]
    NORM -->|"Normalized Observation Write"| FHIR
    API -->|"IChatClient OpenAI-Compatible (HTTPS + ApiKey)"| GW["Acme AI Gateway (Swedish Data Centre)"]
    GW -->|"Inference Only (No Training, Logged)"| LLM["Approved Enterprise LLM"]
    API -->|"OTel Spans, Metrics & Sanitized Events"| OTEL["Operational Observability Store (No PDL Data)"]
    API -->|"Legal Access Audit (Who / When / Patient)"| PDL["PDL Patient Access Audit Log"]
```

### Side-by-Side Comparison

| Concern | Local Prototype Setup | Production Target (Acme Corp) |
|---|---|---|
| **Orchestration & Hosting** | Single-file .NET 11 Aspire AppHost ([`src/apphost.cs`](../src/apphost.cs)) running `mockfhirapi`, `referralcheck-api`, and external `llm` service discovery | Managed container/Kubernetes deployment with environment config and secrets injected via platform secret store |
| **LLM Provider & Routing** | Local **Docker Model Runner** at `http://localhost:12434/engines/llama.cpp/v1` serving `ai/qwen2.5:7B-Q4_K_M` (`ApiKey` falls back to `"local"`) | **Acme AI Gateway** in a Swedish data centre (`https://ai-gateway.acme.se/v1`) via config-only override (`Llm:Endpoint`, `Llm:Model`, `Llm:ApiKey`), zero public LLM egress |
| **EHR / FHIR Data Source** | [`MockFhirApi`](../src/MockFhirApi) serving 6 seeded synthetic patients with `TimeProvider`-relative dates | **Acme EHR FHIR R4 API** backed by real clinical records and an **HL7 v2 `ORU^R01` lab normalizer** populating FHIR `Observation` resources |
| **Authentication & Transport** | Local HTTP without auth (`AllowAnonymous()`), synthetic patient IDs only | SITHS e-ID clinician auth on ingress; mTLS / OAuth2 service-to-service to EHR FHIR; HTTPS + API key secret to AI Gateway |
| **PDL Logging & Redaction** | [`ServiceDefaults`](../src/ServiceDefaults) suppresses `System.Net.Http.HttpClient` and hosting `Diagnostics` request-URI logs (`?patient=...`), registers `.NET` `ErasingRedactor` (`PdlRedaction.cs`), and [`ReferralCheckTelemetry`](../src/ReferralCheck.Api/Features/CheckReferral/ReferralCheckTelemetry.cs) omits `patientId` / `referralText` | Operational OTel/app telemetry remains PDL-free; a dedicated **legal PDL patient-access audit log** separately records *who* accessed *which* patient record, *when*, and *why* |
| **Resilience & Timeouts** | FHIR: `3s` attempt timeout, max `1` retry (`8s` total); LLM: `20s` attempt timeout, `40s` total budget, max `2` retries on transient HTTP/connection errors only (`408`/`429`/`5xx`, no retry on timeout, no circuit breaker); prototype local latency `p50 = 3.31 s`, `p95 = 4.08 s` | GPU-backed Gateway targets `< 2.0 s p50`, `< 4.0 s p95`; tighten LLM attempt timeout to `10–15 s` (`20–30 s` total) and add circuit breaking; optionally pre-fetch FHIR when draft opens; non-blocking `Degraded` fallback preserved (`>= 99.9%` API availability) |
| **Quality & Release Gates** | Offline xUnit v3 / MTP suite (`dotnet test`) + 20-case [`ReferralCheck.Eval`](../src/ReferralCheck.Eval) CLI harness | CI deterministic tests + expanded golden eval (`100+` clinician-curated cases) enforcing `FP == 0`, Precision `>= 95%`, Recall `>= 85%`, JSON parse failures `< 0.5%`, and output locale checks |

---

## 3. Configuration Reference (Config-Only AI Gateway Switch)

`ReferralCheck.Api` binds LLM configuration to [`LlmOptions`](../src/ReferralCheck.Api/Features/CheckReferral/LlmOptions.cs) (`Llm` section) and resolves Aspire's `services:llm:default:0` service-discovery URL only when `Llm:Endpoint` is unset:

| Config Key | Environment Variable | Aspire AppHost Parameter | Local Default | Production Value (Acme AI Gateway) |
|---|---|---|---|---|
| `Llm:Endpoint` | `Llm__Endpoint` | `Parameters:llm-endpoint` | `http://localhost:12434/engines/llama.cpp/v1` | `https://ai-gateway.acme.se/v1` |
| `Llm:Model` | `Llm__Model` | `Parameters:llm-model` | `ai/qwen2.5:7B-Q4_K_M` | `<approved-gateway-model-id>` |
| `Llm:ApiKey` | `Llm__ApiKey` | *(secret / env var)* | `"local"` fallback when omitted | Gateway API key from secret store |
| `Llm:TimeoutSeconds` | `Llm__TimeoutSeconds` | — | `20` (per-attempt timeout; no retry on timeout) | `10`–`15` |
| `Llm:TotalTimeoutSeconds` | `Llm__TotalTimeoutSeconds` | — | `40` (total budget across retries) | `20`–`30` |
| `Llm:MaxRetryAttempts` | `Llm__MaxRetryAttempts` | — | `2` (transient `408`/`429`/`5xx`/connection errors) | `2` |
