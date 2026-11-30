# 01: Foundation, Aspire AppHost & MockFhirApi

**What to build:** Bootstrap the .NET 11 solution under `src/` (`src/apphost.cs` single-file Aspire AppHost with no separate `AppHost` project, `src/ServiceDefaults`, `src/MockFhirApi`, and empty/stub `src/ReferralCheck.Api` reference wiring) and deliver the complete `MockFhirApi` service serving synthetic FHIR R4 `Bundle` responses for the 6 canonical synthetic patients defined in `spec.md`.

**Blocked by:** None (can start immediately)

**Status:** ready-for-agent

- [ ] Solution builds cleanly under .NET 11 with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<NuGetAuditMode>all</NuGetAuditMode>`, and zero vulnerable packages (`dotnet list package --include-transitive --vulnerable`)
- [ ] Single-file `src/apphost.cs` orchestrates `src/MockFhirApi` and `src/ReferralCheck.Api` with Aspire service discovery, OpenTelemetry Dashboard wiring, and Docker Model Runner OpenAI-compatible endpoint/model wiring (`http://localhost:12434/engines/llama.cpp/v1`, `ai/qwen2.5:7B-Q4_K_M` default, configurable via Aspire parameters)
- [ ] `GET /fhir/MedicationStatement?patient={patientId}` returns HTTP 200 with a valid FHIR R4 `Bundle` for seeded patients and an empty `Bundle` (`entry: []`) for unknown patients
- [ ] `GET /fhir/Observation?patient={patientId}` returns HTTP 200 with a valid FHIR R4 `Bundle` (including `status`, LOINC `code.coding`, `effectiveDateTime` computed relative to `TimeProvider.GetUtcNow()`, and `valueString`) for seeded patients and an empty `Bundle` (`entry: []`) for unknown patients
- [ ] All 6 canonical synthetic patients from `spec.md` (`pat-empty`, `pat-active-meds-and-ecg`, `pat-active-meds-only`, `pat-recent-diag-only`, `pat-stopped-meds-only`, `pat-stale-and-noncardiac`) are seeded
- [ ] `tests/MockFhirApi.Tests` (`WebApplicationFactory`, xUnit on `Microsoft.Testing.Platform`) verifies both endpoints for all seeded archetypes and unknown patients under `dotnet test`
