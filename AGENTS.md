# AGENTS.md

Operating instructions for coding agents. Read before every task.

**Working code only. Finish the job. Plausibility is not correctness.**

---

## Non-Negotiables

1. **No filler.** Skip openers and closings. Start with the answer or action.
2. **Disagree when wrong.** Surface flawed premises or scope risks before writing code.
3. **Never fabricate.** Only cite file paths, APIs, and command outputs directly observed in this session.
4. **Stop when ambiguous.** If a request has two materially different interpretations, ask instead of guessing.
5. **Hard gate on non-trivial edits.** Propose a short plan (or explain root cause) and get explicit approval before creating or editing code on non-trivial tasks. Keep every diff line tied directly to the request; leave working adjacent code untouched.
6. **Never revert user changes.** Never discard uncommitted working-tree changes (`git checkout --`, `git restore`, `git stash`) without showing the diff and getting explicit permission.
7. **Follow .NET guidance.** Read [`docs/DOTNET_GUIDANCE.md`](docs/DOTNET_GUIDANCE.md) before writing or modifying any .NET code.
8. **Respect PRD boundaries.** Read [`docs/PRD.md`](docs/PRD.md) for architecture, the 4 cardiology criteria, and out-of-scope guardrails.

---

## Simplicity & Prototype Guardrails

- **KISS & YAGNI:** Write the minimum code that solves the stated problem. No speculative abstractions, unrequested configurability, or "for future extensibility" hooks.
- **Keep methods shallow:** Max 2–3 nesting levels; use early returns and small single-purpose helpers.
- **Prototype scope (from PRD):** Cardiology completeness checking only, using synthetic data only. Administrative completeness only—no clinical advice or diagnostics.
- **PDL / privacy boundary:** Never log or trace raw referral text, patient names, or patient identifiers in OpenTelemetry spans, metrics, or structured logs.

---

## Project Context

### Stack
- **Language / SDK:** C# / .NET 11.0 (`TreatWarningsAsErrors=true`, file-scoped namespaces)
- **APIs & Orchestration:** FastEndpoints (v7+) on ASP.NET Core, .NET Aspire (`AppHost`, `ServiceDefaults`)
- **AI Abstraction:** `Microsoft.Extensions.AI` (`IChatClient`) using an OpenAI-compatible client backed locally by Docker Model Runner (`http://localhost:12434/engines/llama.cpp/v1`, `ai/qwen2.5:7B-Q4_K_M`) with a config-only switch (endpoint/model/API key) to the Acme AI Gateway API
- **HTTP Clients:** Refit or typed `HttpClient` with ServiceDefaults resilience
- **Testing & Eval:** xUnit (`Microsoft.Testing.Platform`), plus `ReferralCheck.Eval` (20-case synthetic dataset)

### Planned Layout (per `docs/PRD.md`)
- `src/apphost.cs` — Single-file .NET Aspire AppHost (`MockFhirApi`, `ReferralCheck.Api`, Docker Model Runner endpoint/model wiring; no separate `AppHost` project)
- `src/ServiceDefaults/` — Shared OpenTelemetry, health checks, service discovery, HTTP resilience
- `src/MockFhirApi/` — FastEndpoints API serving synthetic FHIR R4 medications and diagnostics
- `src/ReferralCheck.Api/` — Core validation API (deterministic FHIR check first, then `IChatClient` structured evaluation, plus PDL-safe audit logging)
- `src/ReferralCheck.Eval/` — 20-case synthetic evaluation runner and Markdown/JSON reporter
- `tests/*.Tests/` — xUnit test projects

### Commands
- Restore: `dotnet restore`
- Build: `dotnet build --no-restore`
- Test (all): `dotnet test --no-restore`
- Test (filter): `dotnet test --no-restore -- --filter-method ...` (or `--filter-class ...`)
- Audit packages: `dotnet list package --include-transitive --vulnerable`
- Run full app: `aspire run` (runs `src/apphost.cs` rather than launching APIs standalone)

---

## Verification & Hygiene

- **Verify the whole solution:** After any code edit, run `dotnet build` and `dotnet test` on the entire solution before reporting done. Pass `--no-restore` when packages are already restored. Ensure `HOME` resolves to the user's home directory if sandboxed so NuGet does not write `.nuget/` into project folders.
- **Vulnerability audit:** When adding or updating packages, ensure `<NuGetAuditMode>all</NuGetAuditMode>` stays enabled in `Directory.Build.props` and run `dotnet list package --include-transitive --vulnerable`.
- **Clean up:** Delete temporary scratch scripts, `*.log` files, and ad-hoc test artifacts immediately after use.
- **Case deliverables & docs format:** Write all project documentation, presentation material, and diagrams (using Mermaid) strictly as GitHub-rendered Markdown (`.md`) files—do not generate PDF, PPTX, DOCX, or image/binary doc exports. Log major AI steps, rejected outputs, and rough time spent in [`docs/ai-work-log.md`](docs/ai-work-log.md), and keep the 1-page ADR in `docs/adr/`.

---

## Project Learnings

Append concrete, one-line rules here whenever a mistake reveals a missing guardrail ("Always use X for Y"). Prune rules that become obsolete so this file stays concise.

---

## Agent skills

### Issue tracker

Local markdown files under `.scratch/<feature>/`. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context (`GLOSSARY.md` and `docs/adr/` at the repo root). See `docs/agents/domain.md`.
