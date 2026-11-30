# 05: Presentation, README, Demo Requests & Finalized Work Log

**What to build:** Deliver the non-code case study artifacts required by the IN-01 brief strictly in GitHub-rendered Markdown (with Mermaid diagrams; no PDF/PPTX/DOCX exports): a concise root `README.md`, a demo `.http` file for the live walkthrough, the 5-part presentation/architecture deck covering Parts 1, 3, and 5 (including target EHR/FHIR/HL7 + Acme AI Gateway architecture, NFRs, non-deterministic AI release/monitoring, and IN-01 engineering guardrails for Anna, Jesper, Fatima, Oskar, and Li), and the finalized `docs/ai-work-log.md`.

**Blocked by:** 04: ReferralCheck.Eval Runner, 20-Case Dataset & Live Eval Run

**Status:** done

- [x] Root `README.md` documents prerequisites (including enabling Docker Model Runner TCP port `12434` and pulling `ai/qwen2.5:7B-Q4_K_M`), how to start the stack via `aspire run`, how to switch `Llm` endpoint/model/API key config to the Acme AI Gateway, how to run `dotnet test` and `ReferralCheck.Eval`, and links to the ADR, presentation, eval reports, and AI work log
- [x] A runnable `.http` file provides ready-to-fire demo requests (complete, canonical missing example, FHIR-assisted, and invalid 400 payload) for the live interview walkthrough
- [x] Presentation Markdown (e.g., `docs/presentation.md`) covers all 5 parts of the IN-01 case brief concisely, including Mermaid target-architecture & data-flow diagrams (FHIR R4 + HL7 v2 + Acme AI Gateway), key NFRs (security, PDL logging, latency, availability, cost per call, AI outage fallback), non-deterministic AI testing/release/monitoring, real results + at least one failure from `ReferralCheck.Eval`, and concrete IN-01 engineering guardrails addressing Anna, Jesper, Fatima, Oskar, and Li with measurable health metrics
- [x] `docs/ai-work-log.md` is finalized with all implementation/eval steps, rejected outputs, rough total time spent, and reflection answers

## Comments

- Implemented on `ticket/05-presentation-readme-and-work-log` (`3883576`), merged to `feat/referral-completeness-check` (`395b48c`), and finalized per-row time estimates in `docs/ai-work-log.md` in `fix/code-review-issues` (`6ca192e`, merged `dd27ef0`).
