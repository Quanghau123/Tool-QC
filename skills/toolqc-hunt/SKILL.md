---
name: toolqc-hunt
description: Hunt deep business logic flaws, security vulnerabilities (BOLA/IDOR, BFLA, Mass Assignment), race conditions, workflow bypasses, and boundary crashes with minimal token usage by pairing targeted source analysis with Tool-QC automated probes.
---

# Tool-QC Business Logic & Vulnerability Hunting

Find real bugs and security holes instead of confirming happy paths. Let the AI analyze source weak spots with minimal tokens, and let the `toolqc` engine execute high-volume fuzzing, security matrixes, and barrier race bursts at zero token cost.

## The 6 Business Logic & Security Trap Checklist

Inspect the target backend controller, validator, service, and persistence code for these 6 patterns before writing probes:

1. **BOLA / IDOR & Cross-Tenant Leaks (`OWASP API1:2023`):**
   - Route/body accepts an `id` (`orderId`, `userId`, `cartId`), and service queries by `id` without filtering by `currentUserId` or `tenantId` from JWT.
   - *Action:* Run `toolqc audit-security --alt-token-env ALT_AUTH_TOKEN --json` with Actor A's resource ID and Actor B's token.
2. **BFLA & Missing Auth (`OWASP API5:2023`):**
   - Admin/internal endpoints missing `[Authorize(Roles = ...)]`, or `GET`/`PUT`/`DELETE` verbs having inconsistent auth policies.
   - *Action:* `toolqc audit-security --json` automatically probes missing-auth and invalid-token access.
3. **Mass Assignment / Excessive Data Exposure (`OWASP API3:2023`):**
   - Entity or broad DTO bound directly from request body (`role`, `isAdmin`, `balance`, `status`, `isApproved`), or response returning `passwordHash` / `stackTrace` / unbounded lists.
   - *Action:* `toolqc audit-security` probes privileged field injection; `ResponseHygieneWatchdog` runs automatically on every `toolqc run`.
4. **Numeric & Rounding Abuse (`OWASP API6:2023`):**
   - Negative quantities (`-1`), `0`, `0.0001` rounding to `0`, integer overflow (`int.MaxValue`), or stacking discounts causing negative totals.
   - *Action:* Write 1 seed happy-path JSON and let `toolqc fuzz --json` mutate all numeric/string/ID fields automatically.
5. **Workflow Bypass / State Skipping:**
   - Calling downstream endpoints (`/complete`, `/approve`, `/redeem`) directly while skipping payment/validation steps, or tampering with client-supplied state flags.
   - *Action:* Add an out-of-order step case calling the final endpoint on an unready state and assert exact rejection + unchanged DB state.
6. **TOCTOU / Race Condition (`Single-Packet Barrier Burst`):**
   - Read-then-write without atomic SQL CAS / lock (single-use coupon, last stock, wallet debit, quota cap).
   - *Action:* Configure a step with `"parallelRequests": 10, "useBarrier": true, "minSuccessCount": 1, "maxSuccessCount": 1` (plus DB check proving non-negative balance/stock).

## Workflow

1. **Locate Weak Spots (Read-Only):** Inspect the target module's controller, DTOs, validators, and service methods for the 6 traps above.
2. **Seed Minimal Cases:** Ensure at least 1 valid seed testcase exists in the workspace for the target endpoints (using `toolqc-author` schema-v2 rules for finalized suites).
3. **Run Zero-Token Automated Probes:**
   ```powershell
   toolqc fuzz --tags <tag> --json
   toolqc audit-security --tags <tag> --json
   toolqc run --tags <tag> --json-summary
   ```
4. **Verify & Report Real Findings:** Classify every finding (`CRASH_5XX`, `HYGIENE_LEAK`, `MISSING_AUTH`, `POTENTIAL_BOLA_IDOR`, `POTENTIAL_MASS_ASSIGNMENT`, `[Race]` violation, or business invariant failure) with exact reproducible request/response evidence.

## Safety Rules

- Never run `toolqc fuzz` or `toolqc audit-security` against production (`ALLOW_PRODUCTION` must stay `false`).
- Preserve created fixtures for inspection; never fabricate findings or weaken assertions.

## Done when:
- All 6 trap dimensions have been evaluated against the target module's source code.
- `toolqc fuzz`, `toolqc audit-security`, and `toolqc run` (including race barriers where applicable) have been executed with concrete evidence reported.

## Next step:
- Turn any confirmed bug into a permanent regression testcase via `toolqc-author`, or deliver the reproducible defect report to fix the backend.
