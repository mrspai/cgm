# AI Work Log

Log major steps, rejected outputs, and rough time spent (target total timebox: ~2–3 hours).

| # | What I was trying to do | Tool | What I asked / gave it | What I got | What I kept, changed or rejected – and why | Time |
|---|-------------------------|------|------------------------|------------|--------------------------------------------|------|
| 1 | Create initial PRD from the original case study document | AI tool | Original IN-01 case study document | Draft `docs/PRD.md` with prototype architecture, 4 cardiology criteria, and out-of-scope guardrails | Kept as baseline PRD; refined later during grilling to resolve open design details | _TBD_ |
| 2 | Set up agent rules, project context, and .NET guidance | Coding agent | Repo conventions, PRD, and .NET 11 / Aspire / FastEndpoints stack requirements | `AGENTS.md`, `docs/DOTNET_GUIDANCE.md`, and agent workflow docs under `docs/agents/` | Kept to enforce build hygiene, PDL privacy boundaries, KISS/YAGNI guardrails, and domain/issue-tracker conventions | _TBD_ |
| 3 | Grill PRD, establish domain glossary & ADR, and create spec and tickets | Coding agent (`/grill-with-docs`, `/to-spec`, `/to-tickets`) | `docs/PRD.md` + interactive Q&A to resolve architecture, FHIR precedence, fallback, telemetry, and testing seams | `GLOSSARY.md`, `docs/adr/0001-hybrid-fhir-llm-completeness-check.md`, synced `docs/PRD.md`, `.scratch/referral-completeness-check/spec.md`, and 8 vertical-slice tickets | Rejected bilingual dataset (kept English-only); settled on hybrid FHIR short-circuit + `IChatClient` with non-blocking `Degraded` fallback | _TBD_ |
| 4 | Review all docs, specs, and tickets for gaps, ambiguities, and YAGNI bloat before coding | Coding agent | Full audit of PRD, ADR, glossary, guidance, spec, tickets, and original case brief | Concrete list of contract gaps (`Degraded` boolean ambiguity, FHIR `Observation` status/LOINC codes, Aspire resilience & `HttpClient` PDL log leak traps, precision/recall positive class) and scope cuts | Cut Dockerized Ollama toggle (YAGNI for 3h laptop prototype); introduced 3-state `CriterionStatus` (`Satisfied`/`Missing`/`NotEvaluated`); pinned LOINC codes and canonical patient IDs; consolidated 8 tickets into 5 vertical slices including presentation/README deliverables; removed experimental `runtime-async=on` and stray `./Library/` folder | _TBD_ |
| 5 | | | | | | |
| 6 | | | | | | |

**Total rough time spent:** _TBD_

## Reflection

- **Where did AI help most?** _TBD_
- **Where did it mislead you?** _TBD_
- **What would you do differently with another 3 hours?** _TBD_
