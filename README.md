# Referral Completeness Check (Cardiology Prototype)

Administrative pre-send verification for cardiology [`ReferralDraft`](GLOSSARY.md) submissions, built with .NET 11, Aspire, FastEndpoints, and `Microsoft.Extensions.AI`.

The service combines:
1. **Explicit Request Validation:** `CheckReferralValidator` (FluentValidation) rejects empty `patientId` or `referralText` with HTTP 400 `ProblemDetails`.
2. **Stage 1 — Deterministic FHIR R4 Check (`MockFhirApi`):** Evaluates `active` `MedicationStatement` records and finalized cardiology-relevant `Observation` records within 180 days, short-circuiting satisfied criteria (`EvidenceSource = Fhir`) so the LLM cannot override structured EHR facts.
3. **Stage 2 — Structured-Output LLM (`IChatClient`):** Uses `Microsoft.Extensions.AI` (`IChatClient`) with strict JSON schema output against local Docker Model Runner (`ai/qwen2.5:7B-Q4_K_M` by default) to check remaining criteria.
4. **Stage 3 — Non-Blocking Fallback & PDL Telemetry:** Returns HTTP 200 `Degraded` (`NotEvaluated` for unevaluated criteria) on any FHIR or AI outage so GPs are never blocked, while excluding `patientId` and raw `ReferralDraft` text from all OpenTelemetry traces, metrics, and structured logs.

## Documentation

| Document | Purpose |
|---|---|
| [docs/overview.md](docs/overview.md) | Problem framing, demo walkthrough, live eval summary, and engineering takeaways |
| [docs/architecture.md](docs/architecture.md) | Hybrid pipeline, Mermaid diagrams, and **local vs. production** setup comparison |
| [docs/adr/0001-hybrid-fhir-llm-completeness-check.md](docs/adr/0001-hybrid-fhir-llm-completeness-check.md) | Architecture Decision Record (`ADR-0001`) |
| [docs/eval-results/eval-report.md](docs/eval-results/eval-report.md) | Full 20-case live evaluation report ([JSON](docs/eval-results/eval-report.json)) |
| [docs/PRD.md](docs/PRD.md) | Product Requirements Document and scope boundaries |
| [GLOSSARY.md](GLOSSARY.md) | Ubiquitous domain language |
| [docs/DOTNET_GUIDANCE.md](docs/DOTNET_GUIDANCE.md) | .NET 11, Aspire, FastEndpoints, and testing conventions |
| [docs/ai-work-log.md](docs/ai-work-log.md) | AI usage log and reflection |
| [demo.http](demo.http) | Runnable HTTP requests covering complete, incomplete, FHIR-assisted, and invalid payloads |

## Prerequisites

1. **.NET 11 SDK** (`11.0.100`, pinned in `global.json`).
2. **Docker Desktop with Docker Model Runner** enabled on host TCP port `12434`:
   ```bash
   docker desktop enable model-runner --tcp=12434
   docker model pull ai/qwen2.5:7B-Q4_K_M
   curl http://localhost:12434/engines/llama.cpp/v1/models
   ```
3. **Aspire CLI** (`aspire run`) — optional; `dotnet run src/apphost.cs` launches the same single-file .NET Aspire AppHost directly.

## Running Locally

Start `MockFhirApi`, `ReferralCheck.Api`, Docker Model Runner wiring, and the OpenTelemetry Aspire Dashboard together:

```bash
aspire run
```

Or without the `aspire` CLI:

```bash
dotnet run src/apphost.cs
```

Once running:
1. Open the **Aspire Dashboard** URL printed in the console.
2. Note the dynamic HTTP endpoint assigned to `referralcheck-api` (for example `http://127.0.0.1:5102`).
3. Update `@baseUrl` at the top of [demo.http](demo.http) and execute the four sample requests, then inspect the `CompletenessCheck` span and structured audit log in the Aspire Dashboard (confirming `patientId` and raw `referralText` never appear).

To point at the Acme AI Gateway instead of local Docker Model Runner, override `Llm:Endpoint`, `Llm:Model`, and `Llm:ApiKey` via configuration or environment variables (`Llm__Endpoint`, `Llm__Model`, `Llm__ApiKey`)—see [docs/architecture.md](docs/architecture.md#3-configuration-reference-config-only-ai-gateway-switch) for full details.

## Running Automated Tests

All automated tests run deterministically offline across `MockFhirApi.Tests`, `ReferralCheck.Api.Tests`, and `ReferralCheck.Eval.Tests` using xUnit v3 on `Microsoft.Testing.Platform` (configured in `global.json`):

```bash
dotnet restore ReferralCheck.slnx
dotnet test ReferralCheck.slnx --no-restore
```

If MSBuild multi-threaded (`-mt` in `Directory.Build.rsp`) hits a `.NET 11` TaskHost quirk in your environment, build with `-noautoresponse -m:1` first:

```bash
dotnet build ReferralCheck.slnx --no-restore -noautoresponse -m:1
dotnet test ReferralCheck.slnx --no-build
```

Filter to a single test class or method using MTP arguments:

```bash
dotnet test ReferralCheck.slnx --no-restore -- --filter-class ReferralCheck.Api.Tests.CheckReferralEndpointTests
```

## Running the 20-Case Evaluation (`ReferralCheck.Eval`)

`ReferralCheck.Eval` is excluded from `dotnet test` and runs the 20 synthetic English cases against a live `ReferralCheck.Api` instance over HTTP:

```bash
dotnet run --project src/ReferralCheck.Eval -- --base-url http://127.0.0.1:5102 --output-dir docs/eval-results
```

Options resolve in precedence order: CLI flags (`--base-url`, `--output-dir`) > environment variables (`REFERRALCHECK_BASE_URL`, `REFERRALCHECK_OUTPUT_DIR`) > `src/ReferralCheck.Eval/appsettings.json` > built-in defaults (`http://localhost:5102`, `docs/eval-results`).

Latest live run (`2026-11-30`, `ai/qwen2.5:7B-Q4_K_M` via Docker Model Runner): **18/20 exact matches (90.0%)**, `0` degraded responses, `0` JSON parse failures, `p50 = 3313.6 ms`, `p95 = 4077.8 ms`. Full metrics and failure analysis are in [docs/eval-results/eval-report.md](docs/eval-results/eval-report.md).

## Repository Layout

| Path | Purpose |
|---|---|
| `src/apphost.cs` | Single-file .NET 11 Aspire AppHost (`MockFhirApi`, `ReferralCheck.Api`, Docker Model Runner wiring) |
| `src/ServiceDefaults/` | Shared OpenTelemetry, health checks (`/health`, `/alive`), service discovery, HTTP resilience, and PDL log redaction / URL log suppression |
| `src/MockFhirApi/` | FastEndpoints FHIR R4 stub (`GET /fhir/MedicationStatement`, `GET /fhir/Observation`) with 6 seeded synthetic patients |
| `src/ReferralCheck.Api/` | Core `POST /api/referrals/check` vertical slice (FluentValidation request validator, FHIR evaluator, `IChatClient` evaluator, `Degraded` fallback, PDL telemetry) |
| `src/ReferralCheck.Eval/` | Standalone 20-case synthetic dataset runner and Markdown/JSON report generator |
| `tests/*.Tests/` | Deterministic xUnit v3 / MTP test suites (`MockFhirApi.Tests`, `ReferralCheck.Api.Tests`, `ReferralCheck.Eval.Tests`) |
