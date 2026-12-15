---
name: toolqc-hunt
description: Unified end-to-end API testing & bug-hunting pipeline. In one workflow, initializes/checks the Git-clean workspace, analyzes backend business logic & security traps, authors schema-v2 testcases, executes E2E + Watchdog + zero-token fuzzing + security audit + race barriers via `toolqc hunt`, and triages/reruns until zero bugs remain missed.
---

# Tool-QC Unified E2E & Bug-Hunting Pipeline (`/toolqc-hunt`)

Run the **entire testing & bug-hunting lifecycle as one unified flow** — from workspace setup and threat/business planning to schema-v2 authoring, live execution (`toolqc hunt`), and failure triage. Never split happy-path E2E from bug hunting.

---

## Phase 1: Zero-Effort Auto-Bootstrap (Do NOT Ask User to Edit `.env`)

Never ask the user to manually fill `.env` or manually create test data. The AI Agent must auto-bootstrap everything:

1. **Workspace (1-time only):** Check `toolqc env keys --json`.
   - **If workspace already exists**, skip `toolqc init` completely.
   - **Only if no workspace exists yet**, run `toolqc init --name <project-name> --json`.
2. **Auto-Discover Source & Port:** Inspect `Properties/launchSettings.json`, `appsettings*.json`, `docker-compose.yml`, `.env.example`, or `Program.cs` in the target repo to find the backend run command, port, dev DB connection string, Redis/ES/MQTT endpoints, and login route.
3. **Auto-Clone DB & Maintain `seed/seed.sql`:**
   - If `DB_CONNECTION_STRING` is `[EMPTY]` or points to the dev DB, clone the dev DB into an isolated test DB (`toolqc seed --clone-from "<dev-conn-or-env>" --json`), which automatically saves the cloned `DB_CONNECTION_STRING` into `.env`.
   - Maintain an idempotent `seed/seed.sql` inside the workspace (seeding Actor A, Actor B for IDOR, and domain fixtures with `ON CONFLICT DO NOTHING`) and run `toolqc seed --json` (or `toolqc hunt --seed`) so every future test run reloads clean data automatically.
4. **Auto-Start Source:** Run `toolqc doctor --json`. If the API is not running yet, start the backend server in the background pointing at the discovered/free port and cloned test DB (`ASPNETCORE_URLS`, `ConnectionStrings__*`), then wait until `toolqc doctor --json` reports healthy.
5. **Auto-Login & Populate `.env`:** Call the backend login/seed-user endpoint for Actor A (and Actor B if multi-tenant/IDOR applies), extract JWT tokens, and save all discovered variables via `toolqc env set` (never print secret values):
   ```powershell
   toolqc env set API_BASE_URL http://localhost:<port> --json
   toolqc env set AUTH_TOKEN <token> --json
   toolqc env set ALT_AUTH_TOKEN <actor-b-token> --json
   ```

---

## Phase 2: Deep Threat & Business Logic Plan (Effectiveness First)

Spend the tokens needed to thoroughly inspect the target backend controllers, DTOs, validators, services, state transitions, calculations, and persistence logic. Do **not** cut corners on code reading — catching real bugs is the priority. Check all **6 bug-hunting traps**:

1. **BOLA / IDOR & Cross-Tenant Leaks:** Route/body takes an `id`, query omits `currentUserId` / `tenantId`.
2. **BFLA & Missing Auth:** Inconsistent `[Authorize]` across `GET`/`POST`/`PUT`/`DELETE` or admin routes.
3. **Mass Assignment & Data Exposure:** Direct binding of `role`, `isAdmin`, `isApproved`, `balance`, `status`; or leaked `passwordHash`/`password_hash`/`stackTrace`/unbounded lists.
4. **Numeric & Rounding Abuse:** `-1`, `0`, `0.0001`, `int.MaxValue`, discount stacking.
5. **Workflow Bypass / State Skipping:** Calling `/approve`, `/complete`, `/redeem` out of order.
6. **TOCTOU / Race Condition:** Read-then-write without atomic SQL CAS or distributed lock (double-spend, last stock, quota cap).

Plan **both** happy-path contract/DB/Redis/ES/MQTT assertions **and** adversarial probes for every target endpoint.

---

## Phase 3: Author Schema-v2 Testcases & Preflight

Write/update schema-v2 JSON files in the workspace's `testcases/` directory:
- Follow `AGENTS.md` naming (`Testcase X: N` with alphabetical filenames by `N` without numeric prefixes).
- Cover happy paths, `expect.error` catalogue checks, `save` chaining (`--sequential-chain`), DB/Redis verification steps, and **Race Barrier** steps:
  ```json
  {
    "name": "Concurrent burst on single-use resource",
    "parallelRequests": 10,
    "useBarrier": true,
    "minSuccessCount": 1,
    "maxSuccessCount": 1,
    "request": { "method": "POST", "path": "/api/redeem", "body": { "code": "PROMO1" } }
  }
  ```
- Validate schema-v2 & coverage before execution:
  ```powershell
  toolqc preflight --json
  ```

---

## Phase 4: Unified Execution (`toolqc hunt`)

Run **all 4 verification engines in one command** (`Preflight` $\rightarrow$ `E2E + ResponseHygieneWatchdog + Race Barrier` $\rightarrow$ `Zero-Token Fuzz` $\rightarrow$ `Security Audit`):

```powershell
toolqc hunt --url http://localhost:5000 --alt-token-env ALT_AUTH_TOKEN --max-mutations 40 --json-summary
```

*(For multi-step stateful chains requiring `save` across testcases, add `--sequential-chain`; add `--strict` when enforcing complete coverage manifest.)*

---

## Phase 5: Triage, Fix Test Defects & Re-verify

1. Inspect `e2e.failures`, `fuzz.findings` (`CRASH_5XX`, `HYGIENE_LEAK`), and `securityAudit.findings` (`MISSING_AUTH`, `INVALID_TOKEN_ACCEPTED`, `POTENTIAL_BOLA_IDOR`, `POTENTIAL_MASS_ASSIGNMENT`).
2. Classify each failure:
   - **Testcase / Fixture Defect:** Fix the testcase JSON or seed data, then rerun `toolqc hunt --json-summary`.
   - **Confirmed Backend Bug:** Preserve fixtures (never run cleanup to hide evidence) and report exact reproducible request, expected invariant, actual status/response, and root cause in backend code.

---

## Non-Negotiable Safety Rules

- Never set `ALLOW_PRODUCTION=true` or target production hosts.
- Never print or commit secret values from `.env` or `~/.toolqc/config.json` (use `${env:VAR}`).
- Never weaken assertions or skip guards just to make `toolqc hunt` pass.

## Done when:
- Workspace initialized/healthy, schema-v2 testcases pass `preflight`, and `toolqc hunt` ran end-to-end.
- All testcase defects are fixed and rerun; every confirmed backend bug or security flaw is documented with observed CLI/HTML/JUnit evidence.

## Next step:
- Fix confirmed backend bugs in source code and re-run `toolqc hunt --json-summary` to verify zero regressions.
