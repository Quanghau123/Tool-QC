---
name: toolqc-run
description: Discover, preflight, and execute Tool-QC testcases autonomously via toolqc CLI with structured JSON summaries, inspect failures, classify root causes, repair testcase/fixture defects, and rerun until pass or confirmed blocker.
---

# Tool-QC Execution & Reporting

Run Tool-QC regression suites cleanly from any backend repository using the project-local `./toolqc/` workspace (or `--project-dir <path>`).

## Evidence Integrity

- Use current `toolqc` output, generated HTML/JUnit reports, API responses, and database checks as the only authority for execution claims.
- Never fabricate, simulate, edit, reuse from an older run, or infer an unobserved result.
- Never hide a failed step or relabel a blocker as PASS. Report `PASS`, `FAIL`, `NOT_RUN`, and `BLOCKED` separately.
- Build, JSON parsing, and preflight are verification activities, not testcase PASS results.
- Preserve created fixtures after passing or failing runs: never run cleanup steps or delete test data.

## CLI Quick Reference & Exit Codes

| Command | Purpose |
| --- | --- |
| `toolqc doctor [--url <http://...>] --json` | Diagnose workspace mapping, API reachability, DB/Redis TCP ports, and UI availability |
| `toolqc config <list\|get\|set\|unset>` | Read or update global preferences in `~/.toolqc/config.json` (masks secrets automatically) |
| `toolqc list [--tags <a,b>] --json` | List available case IDs, names, tags, and destructive flags without grepping JSON files |
| `toolqc preflight [--tags <a,b>] --json` | Strict schema-v2, coverage manifest, variable, executor, and `ErrorCatalogue` validation |
| `toolqc run [--url <http://...>] [--tags <a,b>] [--strict] --json-summary` | Execute testcases (quick mode by default, or `--strict` for full coverage enforcement) |

Exit codes: `0` = PASS / Success, `1` = Testcase FAIL, `2` = Workspace/config/argument/path-boundary error, `3` = Preflight failure.

## Autonomous Verification Loop

1. **Discover & Diagnose:**
   ```powershell
   toolqc doctor --json
   toolqc list --tags <tags> --json
   toolqc preflight --tags <tags> --json
   ```
   Fix any schema-v2/catalogue issues (`exit 3`) before executing finalized suites (or omit `--strict` during rapid local drafting).
2. **Announce Run Context:** State project name, target hostname (never credentials), `TEST_ENV`, selected tags/case IDs, and destructive status.
3. **Execute with JSON Summary:**
   ```powershell
   toolqc run --tags <tags> --json-summary
   ```
   Read the returned JSON (`summary`, `failures[].failedSteps`, `reports.html`, `reports.junit`). All secrets are automatically redacted by `SecretRedactor`.
4. **Classify Every Failure:**
   - `TEST_SCRIPT_ERROR`: wrong route, HTTP method, payload, saved JSON path, assertion, stale enum, SQL syntax, or outdated contract. Fix testcase and rerun automatically.
   - `TEST_DATA_ERROR`: incomplete, conflicting, expired, or invalid fixture. Fix fixture and rerun automatically.
   - `ENVIRONMENT_BLOCKER`: API/DB/Redis/broker unreachable, missing safe configuration, or denied host sandbox permission. Diagnose safely and request the exact action. Never classify connection refusal as a backend bug.
   - `BACKEND_BUG`: request and fixture match current source contract and approved business rule, but backend behavior violates the rule or corrupts/leaks data. Stop the affected scenario and report reproducible evidence.
5. **Iterate Autonomously:** Continue fix-and-rerun automatically for `TEST_SCRIPT_ERROR` and `TEST_DATA_ERROR` without asking the user to run intermediate commands. Stop only on a confirmed `BACKEND_BUG` or external `ENVIRONMENT_BLOCKER`.
6. **Regression Sweep:** After fixing shared setup, authentication, mapping, or framework logic, rerun related regression tags.

## Safety Boundaries

- Read configuration through `.env` and OS environment variables via `toolqc`; never duplicate `.env` values into prompts, skills, testcases, or command arguments.
- Never enable `ALLOW_PRODUCTION=true`.
- Destructive cases (`destructive: true`) require `ALLOW_DESTRUCTIVE_TESTS=true` on an isolated local/test environment. If blocked and explicitly approved on a local/test environment, provide only when requested as manual fallback:
  ```powershell
  $env:ALLOW_DESTRUCTIVE_TESTS='true'
  toolqc run --tags <tags> --json-summary
  ```

## Done when:
- Preflight passes (`exit 0`) and targeted testcases finish with truthful execution evidence (`PASS`, `FAIL`, `NOT_RUN`, or `BLOCKED`).
- Final report includes project, command, totals, failure classifications, report paths (`html`/`junit`), and any untested items with reasons.

## Next step:
- If new endpoints or missing adversarial coverage were identified, invoke `toolqc-author` to extend the suite; otherwise deliver the verified results to the user.
