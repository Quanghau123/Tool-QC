# Tool-QC Plugin Rules

Load the relevant skill on demand before running, initializing, or authoring Tool-QC testcases:

- `skills/toolqc-init/SKILL.md` — Initialize a Git-clean external workspace (`~/.toolqc/workspaces/<project>`) or `--shared` `./toolqc/` in a backend repo.
- `skills/toolqc-run/SKILL.md` — Diagnose via `toolqc doctor`, configure via `toolqc config`, run `list`/`preflight`/`run --json-summary`, and verify reruns.
- `skills/toolqc-author/SKILL.md` — Author, migrate, or review adversarial schema-v2 JSON testcases and coverage manifests.
- `skills/toolqc-hunt/SKILL.md` — Hunt business logic flaws, BOLA/IDOR, Mass Assignment, race conditions, and boundary crashes via `toolqc fuzz` & `toolqc audit-security`.
- `skills/toolqc-tools/SKILL.md` — Use `toolqc stub`, `toolqc scan-messages`, `toolqc ui`, `AutoTest.Generator`, and `AutoTest.UnitX`.

## Non-Negotiable Safety & Evidence Guards

1. **Git Hygiene:** Default to `toolqc init` (external workspace under `~/.toolqc/workspaces/`) so the target repository's `git status` stays clean; use `--shared` only when the user wants `./toolqc/` committed.
2. **Secret Hygiene:** Never read, print, copy, summarize, or commit values from `.env` or `~/.toolqc/config.json`. Always resolve credentials via `${env:VARIABLE_NAME}` or `toolqc config`.
3. **Production Lock:** Never set `ALLOW_PRODUCTION=true` on the user's behalf and never target production hosts.
4. **Fixture Preservation & Truthful Evidence:** Preserve created test fixtures after runs (never run cleanup steps); report only observed results from `toolqc` output, HTML/JUnit reports, or DB checks.
