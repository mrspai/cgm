# .NET 11 & Aspire API Guidance

Read before writing or modifying any .NET code.

## Core Principles

- **KISS & YAGNI:** Prefer plain, readable C# over clever abstractions. Justify every type and layer against `docs/PRD.md`.
- **Clean & Linear Code:** Keep methods shallow (<= 2–3 nesting levels) with early returns. Extract pure projections (mapping) and isolated I/O or validation steps into private helpers so the primary flow reads top-to-bottom.

---

## C# 15 / .NET 11 Standards

- File-scoped namespaces are mandatory (enforced as an error in `.editorconfig`).
- Use implicit usings, primary constructors, collection expressions (`[1, 2, 3]`), and pattern matching where they improve clarity.
- Keep `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` green—fix warnings at the source rather than suppressing them.

---

## Aspire & ServiceDefaults

- Call `builder.AddServiceDefaults()` early in every service's `Program.cs`, and map default health endpoints (`app.MapDefaultEndpoints()`).
- Wire service-to-service URLs and resources in `AppHost` (`WithReference(...)`) using Aspire service discovery. Never hardcode ports, URLs, or connection strings.
- Keep ServiceDefaults OpenTelemetry tracing, metrics, health checks, and HTTP resilience enabled.
- Exception for long-running LLM calls: if standard HTTP resilience timeouts are too short for local Ollama inference, configure an explicit timeout/resilience pipeline on that client rather than disabling resilience globally.
- Never commit secrets; use Aspire parameters or user secrets.

---

## API & Vertical Slice Architecture

- **Vertical slices over horizontal layers:** Group code by feature/use case (e.g., `Features/CheckReferral/`) rather than global `Services/`, `Models/`, or `DTOs/` folders. Co-locate each endpoint with its request, response, validator, and handler logic.
- **FastEndpoints (v7+):**
  - Use `Send.OkAsync()`, `Send.NotFoundAsync()`, `Send.ErrorsAsync()`, etc. (the `Send.*` property accessors) rather than legacy `SendOkAsync()` or `SendAsync()` instance methods.
  - Use FluentValidation validators (`Validator<TRequest>`) and FastEndpoints `ProblemDetails` / `UseFastEndpoints()` conventions, with summary/OpenAPI metadata on endpoints.
  - Use `[FromHeader]` for header binding when needed.
- **Pragmatic DDD:** Encapsulate state transitions and invariants via `private set` and domain/factory methods where behavior warrants it. Only introduce Value Objects when they carry real validation or domain logic—keep simple IDs and strings as primitives.
- **Anti-Corruption Layer (ACL):**
  - **External HTTP (e.g., FHIR):** Use Refit (`AddRefitClient<T>()`) or typed `HttpClient` configured via ServiceDefaults so external schemas translate cleanly at the boundary.
  - **LLM Boundary:** Consume models strictly through `Microsoft.Extensions.AI.IChatClient`. Keep prompt construction, structured JSON output schema, and fallback logic isolated inside the evaluator slice so swapping local Ollama for Acme AI Gateway is a DI change only.

---

## PDL-Aligned Observability & Safety

- Emit structured OpenTelemetry events/metrics for correlation ID, model name, latency, input/output token counts (`ChatResponse.Usage`), criteria outcomes, and degraded/fallback status.
- Exclude raw referral prose, patient names, and patient identifiers from logs, traces, and metrics.
- Use synthetic patient IDs and synthetic clinical text only.

---

## Testing & Evaluation

- **Framework:** xUnit on `Microsoft.Testing.Platform`.
- **File layout:** Give every handler, endpoint, or validator its own dedicated test file named `{UnitUnderTest}Tests.cs`. Do not bundle unrelated units into one test file.
- **Spec-first external tests:** Derive test expectations from `docs/PRD.md` behavior and domain contracts—never by mirroring the implementation. Verify deterministic FHIR rules, HTTP response contracts, and graceful degradation when `IChatClient` fails or times out; never assert on internal prompt wording or mock internals.
- **Locale safety:** Keep test assertions independent of machine culture (`CultureInfo.InvariantCulture` or matching `CurrentCulture`).
- **AI quality gate:** Run `ReferralCheck.Eval` against the 20-case synthetic suite to measure exact-match rate, per-criterion precision/recall, p50/p95 latency, and JSON parse failures.
