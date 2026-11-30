# AI Work Log

Notes on what I used AI for, where I pushed back, and roughly how long each part took (target timebox: ~2–3 hours).

| # | Goal | Tool | Input | Output | Kept / changed / dropped | Time |
|---|------|------|-------|--------|--------------------------|------|
| 1 | Turn the case study brief into a PRD | AI chat | IN-01 case study doc | Initial `docs/PRD.md` with scope, 4 cardiology criteria, and non-goals | Kept as a starting point, though several details changed once we walked through edge cases | ~10 min |
| 2 | Set up repo rules and .NET guidance | Coding agent | Stack choices (.NET 11, Aspire, FastEndpoints) and PRD | `AGENTS.md`, `docs/DOTNET_GUIDANCE.md`, and docs under `docs/agents/` | Kept to stop the agent from inventing patterns or forgetting PDL rules | ~10 min |
| 3 | Stress-test the PRD and break it into tickets | Coding agent | `docs/PRD.md` + Q&A on FHIR precedence, fallback, telemetry, and tests | `GLOSSARY.md`, `docs/adr/0001-hybrid-fhir-llm-completeness-check.md`, `spec.md`, and 8 tickets | Dropped the bilingual dataset idea to stay inside the timebox; locked in FHIR-first short-circuiting with a non-blocking `Degraded` fallback | ~35 min |
| 4 | Sanity-check specs and tickets before coding | Coding agent | All design docs and tickets | List of ambiguities (`Degraded` flag vs status, FHIR status/LOINC filters, `HttpClient` URL logging) and extra scope | Cut the Ollama toggle (Docker Model Runner only), added 3-state `CriterionStatus`, merged 8 tickets into 5, and removed `runtime-async=on` from build props | ~15 min |
| 5 | Build AppHost, `MockFhirApi`, `ReferralCheck.Api`, and tests | Coding agent | Tickets 01–03 and `spec.md` | `src/apphost.cs`, `ServiceDefaults`, `MockFhirApi`, `ReferralCheck.Api`, and xUnit tests | Worked around sandbox MSBuild TaskHost IPC errors under `-mt` with `-noautoresponse -m:1`, and suppressed `HttpClient` logs so `?patient={patientId}` wouldn't leak | ~35 min |
| 6 | Build `ReferralCheck.Eval` and run it against a live local model | Coding agent + Docker Model Runner (`ai/qwen2.5:7B-Q4_K_M`) | Ticket 04 + running Aspire stack | `ReferralCheck.Eval`, 20-case synthetic dataset, and `eval-report.md` / `eval-report.json` (`18/20`, `p50` ~3.3 s, 0 JSON failures) | Fixed the eval target URL after hitting Aspire's dynamic port on `ReferralCheck.Api`; kept the 2 real misses (`AD-04`, `AD-05`) and the `HP-02` Chinese text glitch in the report instead of hiding them | ~25 min |
| 7 | Write docs and demo requests | Coding agent | Ticket 05, eval outputs, and codebase | `README.md`, `demo.http`, `docs/overview.md`, `docs/architecture.md`, and this log | Stripped out interview-style framing and unverified counts; checked file paths, config keys, and numbers against the actual code | ~20 min |
| 8 | Add PDL log redaction and review fixes | Coding agent | Code review feedback + PDL privacy rules | `PdlRedaction.cs`, `AddRedaction` / `EnableRedaction()` in `ServiceDefaults`, hosting log suppression, explicit FluentValidation wiring, and redaction tests | Verified with tests that `?patient={patientId}` and PDL-tagged data are erased from logs while operational metrics stay intact | ~15 min |

**Rough total:** ~2h 45min.

---

## Reflection

### What helped
- **Questioning the PRD early:** Walking through the design before coding surfaced real traps up front, like needing `CriterionStatus.NotEvaluated` for `Degraded` responses instead of overloading `Missing`, and pinning exact FHIR LOINC codes and the 180-day window.
- **Test and boilerplate speed:** Having the agent scaffold the FastEndpoints slices, `WebApplicationFactory` tests, and the `ReferralCheck.Eval` runner saved enough time that I could actually run a 20-case eval against a live 7B model within the ~3 hour window.

### Where AI misled or slowed me down
- **Pulling in unasked complexity:** Left to itself, the agent suggested extras that didn't belong in a 3-hour prototype (supporting both Ollama and Docker Model Runner, turning on experimental `runtime-async=on` in `Directory.Build.props`, and splitting the work into 8 tickets with a bilingual dataset). I had to explicitly tell it to cut these back.
- **Wrong assumptions about .NET 11, MSBuild, and Aspire:** The agent misdiagnosed its own sandboxed build error (`MSB4216` / `MSB4028` when `-mt` tried to talk to an out-of-proc MSBuild TaskHost) as a `.NET 11` preview bug, even though this is GA `11.0.100` and `-mt` builds cleanly outside the sandbox. It also got Aspire's dynamic ports wrong on the first eval run (`:5000`) and missed `launchSettings.json` until a review pass.
- **Guessing an outdated Aspire AppHost SDK version:** When scaffolding `src/apphost.cs` and `aspire.config.json`, the agent pinned `Aspire.AppHost.Sdk@13.6.5` and omitted the SDK version from `aspire.config.json` instead of matching the installed `17.0.0` Aspire CLI/SDK, requiring an AppHost upgrade to `17.0.0`.
- **Blind spots on privacy and framework defaults:** Custom telemetry avoided logging `patientId` and `referralText`, so on the surface things looked PDL-safe. In practice, `System.Net.Http.HttpClient` and `Microsoft.AspNetCore.Hosting.Diagnostics` were still logging request URLs containing `?patient={patientId}`, and FluentValidation wasn't wired explicitly on the endpoint until code review caught both.
- **Markdown rules aren't enforcement:** Even with `AGENTS.md` and `docs/DOTNET_GUIDANCE.md` in context, the agent still occasionally drifted from project conventions until tests or a review pass flagged it.
- **Expecting too much from a small local model:** Even with `Temperature = 0` and strict JSON schema output, `qwen2.5:7B` still marked `"Plan for ECG next week"` as a completed diagnostic (`AD-05`), accepted `"occasional chest discomfort"` as full symptom history (`AD-04`), and slipped Chinese characters into `HP-02` `reason` strings.

### What I would do with more time
- **Expand beyond cardiology:** The prototype is hardcoded to cardiology (`ClinicalQuestion`, `SymptomHistory`, `CurrentMedications`, `RelevantDiagnostics`, plus cardiology LOINC codes and prompt rules). With more time, I would support specialty-specific criteria, FHIR observation/diagnostic filters, prompts, and eval cases so other clinics (like neurology, orthopedics, or dermatology) work on the same pipeline.
- **Add real authorization:** Right now every endpoint in `ReferralCheck.Api` and `MockFhirApi` uses `AllowAnonymous()`. Before anything leaves a local prototype, I would wire up proper auth (JWT/OIDC bearer authentication, role/scope policies for GP callers, and authenticated service-to-service calls to the FHIR server).
- **Replace Markdown guardrails with Roslyn analyzers:** Relying on `AGENTS.md` instructions to stop PDL leaks or enforce slice/coding conventions doesn't scale; AI agents (and humans) still miss things. With `TreatWarningsAsErrors=true` already enabled, custom Roslyn analyzers (or banned-API rules) could fail the build at compile time if someone logs unredacted patient/referral fields, adds `AllowAnonymous()`, or bypasses standard endpoint/client wiring.
- **Fix the eval misses and widen the test set:** Tighten the prompt to clearly separate completed diagnostics from planned orders (`AD-05`) and require onset + duration (`AD-04`), add a simple ASCII/language guard on `reason` strings (`HP-02`), and expand `ReferralCheck.Eval` beyond 20 synthetic English cases to cover Swedish/English clinical shorthand, multiple specialties, and a `Degraded` fallback test run.
