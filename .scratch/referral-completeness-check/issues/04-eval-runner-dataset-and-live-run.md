# 04: ReferralCheck.Eval Runner, 20-Case Dataset & Live Eval Run

**What to build:** Deliver the standalone `ReferralCheck.Eval` console app (excluded from `dotnet test`), author the 20-case synthetic English dataset synced with `MockFhirApi`'s 6 canonical patients, verify metric/report logic with deterministic unit tests, and run `ReferralCheck.Eval` against the live Aspire + Docker Model Runner stack to capture objective Markdown and JSON reports.

**Blocked by:** 03: Non-Blocking Degraded Fallback & PDL-Safe Telemetry

**Status:** done

- [x] `ReferralCheck.Eval` runs as a standalone console app against a configurable `ReferralCheck.Api` base URL and is excluded from `dotnet test`
- [x] Metrics match `spec.md`: exact-match rate (all 4 criteria matching both `CriterionStatus` and `EvidenceSource` on non-degraded responses), per-criterion precision and recall with **Positive = `Missing`**, `degradedCount`, `jsonParseFailureCount`, and `p50`/`p95` latency (ms) formatted with `CultureInfo.InvariantCulture`
- [x] Generates both a Markdown report (summary metrics table, per-criterion precision/recall table, detailed failure breakdown) and a JSON report
- [x] `ReferralCheck.Eval.Tests` deterministically verifies metric math (including `Missing`-positive precision/recall, `Degraded` / `NotEvaluated` handling, p50/p95 percentiles) and Markdown/JSON report output
- [x] 20 synthetic English cases are authored across 4 categories (5 each): happy path, clear omissions (including the canonical case-brief example), FHIR-assisted (positive + stopped/stale/non-cardiology negative cases using `MockFhirApi`'s canonical `patientId`s), and adversarial/shorthand/negation edge cases
- [x] Live `ReferralCheck.Eval` run executes against the running Aspire + Docker Model Runner stack and saves the captured Markdown and JSON evaluation reports in the repo
- [x] Full solution passes `dotnet build`, `dotnet test`, and `dotnet list package --include-transitive --vulnerable`

## Comments

- Implemented on `ticket/04-eval-runner-dataset-and-live-run` (`a2216a4`), merged to `feat/referral-completeness-check` (`49a9962`), with `EvalOptionsTests` extracted cleanly in `fix/code-review-issues` (`6ca192e`, merged `dd27ef0`). Live eval captured in `docs/eval-results/eval-report.md` and `docs/eval-results/eval-report.json` (`18/20` / `90.0%` exact matches, `0` degraded, `p50 = 3313.6 ms`, `p95 = 4077.8 ms`).
