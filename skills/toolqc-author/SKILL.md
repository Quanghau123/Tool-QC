---
name: toolqc-author
description: Design, migrate, review, and extend adversarial schema-v2 API testcases in ./toolqc/testcases/ with machine-enforced coverage manifests and complete specialist coverage across contract, auth, data integrity, concurrency, query, and lifecycle dimensions.
---

# Tool-QC Adversarial Testcase Authoring

Coordinate testcase authoring from current backend source contracts through a preflight-verified and executed suite. Never stop at a happy path or hand the user an unverified testcase.

## Workflow

1. **Inspect Live Backend Contract:** Read current backend controllers/routes, request/response DTOs, validators, services, persistence/EF mappings, and the closest existing testcase in `./toolqc/testcases/`. Never infer routes or fields from old reports.
2. **Build Coverage Matrix:** For each specialist reference under `references/`, mark it `required` or `notApplicable` with a concrete reason, then read every required reference completely before authoring:
   - [references/contract-validation.md](references/contract-validation.md) — **always required**.
   - [references/auth-scope.md](references/auth-scope.md) — required for authenticated or scoped APIs.
   - [references/data-integrity.md](references/data-integrity.md) — required for mutations, totals, histories, snapshots, reservations, or persistence-dependent reads.
   - [references/concurrency.md](references/concurrency.md) — required for stock, points, quota, confirmation, idempotency, bulk mutation, or contested resources.
   - [references/query.md](references/query.md) — required for list, search, filter, sort, or pagination endpoints.
   - [references/lifecycle.md](references/lifecycle.md) — required when status or time changes permission, availability, or behavior.
3. **Design Isolated Schema-v2 Cases:**
   - Declare `"schemaVersion": 2` at the suite root (schema v1 is legacy-only and forbidden for new work).
   - Name every testcase `Testcase X: N` in clear, natural Vietnamese (calculate `X` per directory without renumbering existing cases; keep files alphabetized by title `N` without numeric filename prefixes).
   - Write every step name (including cleanup) in clear Vietnamese; use `${unique}` and deterministic time variables (`${nowIso}`, `${futureStartIso}`, `${futureEndIso}`, `${futureDay*Iso}`) so cases never collide or depend on cross-case execution order.
   - Whenever creating local test accounts/devices requiring a password fixture, use `Admin@123` (test fixture data only; never use for real credentials or environment secrets).
   - Assert response status AND all material fields; status-only assertions are acceptable only for health endpoints. Use `expect.error` only for entries validated in `error-catalogue.json`.
   - Preserve fixtures after execution: do not expect cleanup steps to run or delete created data.
4. **Complete Machine-Enforced Coverage Manifest:** Every case must declare:
   - `coverage.sourceVerification.files` (actual backend source paths inspected) and valid ISO `verifiedAt` timestamp — never invent paths or timestamps.
   - Explicit status (`covered`, `notApplicable`, or `blocked`) for all 8 areas: `contract`, `validation`, `authentication`, `scope`, `integrity`, `lifecycle`, `concurrency`, and `reporting`.
   - Exact testcase step names in `evidenceSteps` for every `covered` area, or a concrete `reason` otherwise.
   - A rejected mutation must include persistence evidence (e.g., parameterized PostgreSQL step or read-back API) proving no state changed.
5. **Preflight & Execute Loop:** Validate with `toolqc preflight --json` (must exit `0`), then transition directly to `toolqc-run` (`../toolqc-run/SKILL.md`) to execute and verify until pass or confirmed blocker.

## Integrity Rules

- Never alter expectations merely to match unexpected backend output; change expectations only when current source or an approved business rule proves the testcase stale.
- Never modify production backend code as part of testcase authoring unless explicitly asked.
- Never place tokens, passwords, API keys, or connection strings directly in testcase JSON; always reference `${env:VARIABLE_NAME}`.

## Example Schema-v2 Skeleton

```json
{
  "schemaVersion": 2,
  "project": "orders-api",
  "cases": [
    {
      "id": "orders.create-and-read",
      "name": "Testcase 1: Tạo và đọc lại đơn hàng thành công",
      "tags": ["smoke", "orders"],
      "destructive": true,
      "variables": { "orderCode": "AUTO-${unique}" },
      "steps": [
        {
          "name": "Tạo đơn hàng mới với dữ liệu hợp lệ",
          "auth": "admin",
          "request": { "method": "POST", "path": "/api/orders", "body": { "code": "${orderCode}" } },
          "expect": { "status": 201, "json": { "$.data.id": { "exists": true }, "$.data.code": { "equals": "${orderCode}" } } },
          "save": { "orderId": "$.data.id" }
        }
      ],
      "coverage": {
        "sourceVerification": { "files": ["src/Api/Controllers/OrdersController.cs"], "verifiedAt": "2026-01-01T00:00:00Z", "contractVersion": "v1" },
        "contract": { "status": "covered", "evidenceSteps": ["Tạo đơn hàng mới với dữ liệu hợp lệ"] },
        "validation": { "status": "covered", "evidenceSteps": ["Tạo đơn hàng mới với dữ liệu hợp lệ"] },
        "authentication": { "status": "covered", "evidenceSteps": ["Tạo đơn hàng mới với dữ liệu hợp lệ"] },
        "scope": { "status": "notApplicable", "reason": "Single-tenant orders endpoint." },
        "integrity": { "status": "covered", "evidenceSteps": ["Tạo đơn hàng mới với dữ liệu hợp lệ"] },
        "lifecycle": { "status": "notApplicable", "reason": "Initial create state only." },
        "concurrency": { "status": "notApplicable", "reason": "Covered in dedicated concurrency suite." },
        "reporting": { "status": "covered", "evidenceSteps": ["Tạo đơn hàng mới với dữ liệu hợp lệ"] }
      }
    }
  ]
}
```

## Done when:
- All applicable specialist dimensions from `references/` are covered or explicitly justified.
- `toolqc preflight --json` exits `0` with complete schema-v2 coverage manifest.
- Target suite has been executed and verified through `toolqc-run`.

## Next step:
- Hand off execution, failure classification, automatic repair loop, and final reporting to `toolqc-run` (`../toolqc-run/SKILL.md`).
