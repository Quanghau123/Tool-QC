---
name: toolqc-init
description: Initialize a project-local ./toolqc workspace in any backend repository with project.json, error-catalogue.json, .env.example, .gitignore, and a schema-v2 smoke testcase that passes preflight immediately.
---

# Tool-QC Workspace Initialization

Set up a Tool-QC workspace for any backend repository without polluting its Git working tree by default.

## Workspace Modes

- **Default (Git-clean, recommended for personal/AI testing):** `toolqc init --name <service-name>` stores the workspace under `~/.toolqc/workspaces/<service-name>/` and maps the current repo path in `~/.toolqc/config.json`. Target repo `git status` stays 100% clean.
- **Shared (`--shared`, for team PRs):** `toolqc init --shared --name <service-name>` creates `./toolqc/` directly inside the repo so testcases evolve alongside backend code.

## Prerequisites

- Confirm the `toolqc` CLI is available (`toolqc --version`). If missing, guide the user to install via `scripts/install-cli.ps1` / `scripts/install-cli.sh`.
- Confirm you are standing at the target backend repository root (or pass the explicit path).

## Workflow

1. Run `toolqc init --name <service-name>` (add `--shared` only if the team commits `./toolqc/` into Git).
   - Creates `project.json`, `error-catalogue.json`, `.env.example`, `.gitignore`, and `testcases/smoke.json` (valid schema-v2 smoke case).
2. Update `project.json` in the initialized workspace directory based on the real backend service:
   - Add actual production domains to `safety.productionHosts`.
   - Configure `authentication` as data (`static-token` or `login`) referencing `${env:...}` only — never inline tokens or passwords.
   - Update `testcases/smoke.json` route and `coverage.sourceVerification.files` to match the real health/readiness endpoint.
3. Verify the workspace and global configuration in 1 command:
   ```powershell
   toolqc preflight --json
   toolqc doctor --url http://localhost:5000 --json
   ```
4. To configure global defaults (`default_env`, `toolqc_home`, `allow_destructive_tests`) centrally without editing files per repo, use:
   ```powershell
   toolqc config set default_env local
   toolqc config list --json
   ```

## Example

```powershell
# Inside a backend repository root (keeps Git clean)
toolqc init --name orders-api
toolqc doctor --url http://localhost:5000
toolqc run --url http://localhost:5000 --json-summary
```

## Done when:
- `./toolqc/` exists with `project.json`, `error-catalogue.json`, `.env.example`, `.gitignore`, and a valid schema-v2 smoke testcase.
- `toolqc preflight --json` exits `0` with `issueCount: 0`.
- Real production hosts are listed in `safety.productionHosts` and no secrets are committed.

## Next step:
- Use `toolqc-author` to design adversarial schema-v2 testcases for endpoints, or `toolqc-run` to execute the smoke suite against a local/test instance.
